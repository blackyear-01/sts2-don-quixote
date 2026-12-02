using System;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;

namespace DonQuixote;

/// <summary>
/// 老堂的死亡表现（照着 Valencina 的死亡做法）：
///
/// 1. 不播原版的 Dead，改播骨架里的闪避姿势（evade，原画水平反转，见 make_spine.py 的 mirrored_poses）；
/// 2. 先定格 0.35s 让闪避姿势看得清，再按两段三次方曲线往左甩：0.42s 冲到 -440，0.63s 冲到 -2100；
/// 3. 把 StartDeathAnim 的返回值抬到整段动作的长度，让后续流程等这段演示播完。
///
/// **不能用 Tween**（踩过两次）：
/// 死亡后结算画面 NGameOverScreen.MoveCreaturesToDifferentLayerAndDisableUi 会
/// <c>Reparent</c> 把 Visuals 挪进它的 _creatureContainer，而 Godot 的 Tween 绑定在节点上，
/// 节点一离开场景树（remove_child）就被自动 stop —— 连定格都还没走完，整段位移就作废，
/// 看起来就是「人直接消失」。这里改成一个挂在 SceneTree.Root 下的自驱动 Node，
/// 每帧自己写 global_position.x：它不跟着 Visuals 重挂，也不吃任何 Tween 的生命周期。
///
/// **位移一律走 global_position**：重挂会换掉局部坐标基准（同一个人、同一块屏幕，
/// 局部 X 会从 7 跳到 487），全局坐标不受父节点影响，重挂前后连续。
///
/// 复活时把位移还原，避免复活后人物留在画面外。
/// </summary>
internal static class DonQuixoteDeathSlide
{
    /// <summary>开始甩出去之前的定格时间（秒）：闪避姿势本身要看得清，不能一晃而过。</summary>
    private const float DonQuixote_HoldSeconds = 0.35f;

    /// <summary>第一段：小幅后撤，给「被打退」一个起势。</summary>
    private const float DonQuixote_StageOneOffset = -440f;

    private const float DonQuixote_StageOneSeconds = 0.42f;

    /// <summary>第二段：直接甩出屏幕。</summary>
    private const float DonQuixote_StageTwoOffset = -2100f;

    private const float DonQuixote_StageTwoSeconds = 0.63f;

    /// <summary>整段动作时长，与 make_spine.py 的 DonQuixote_evade_end 对齐。</summary>
    public const float DonQuixote_TotalSeconds =
        DonQuixote_HoldSeconds + DonQuixote_StageOneSeconds + DonQuixote_StageTwoSeconds;

    /// <summary>
    /// 结算画面里人物所在的层级。只求压过天幕背景与渐黑遮罩，不追求盖住结算 UI，
    /// 所以取一个不大不小的值。
    /// </summary>
    private const int DonQuixote_GameOverZIndex = 512;

    private sealed class DonQuixote_Rest
    {
        /// <summary>死亡发生那一刻的全局 X（整段位移的起点，重挂不会改变它）。</summary>
        public float DonQuixote_GlobalX;

        public bool DonQuixote_HasValue;

        public DonQuixote_SlideDriver? DonQuixote_Driver;
    }

    private static readonly ConditionalWeakTable<NCreatureVisuals, DonQuixote_Rest> DonQuixote_RestPositions =
        new ConditionalWeakTable<NCreatureVisuals, DonQuixote_Rest>();

    /// <summary>
    /// 只把「正在开始死亡动画」那一刻的 Dead trigger 换成 Evade；
    /// 创建已死角色的节点时（_Ready 里的 Dead）保持原样。
    /// </summary>
    public static bool DonQuixote_StartingDeathAnim;

    /// <summary>
    /// 死亡位移的驱动器：挂在 SceneTree.Root 下，自己数时间、自己写坐标，
    /// 不依赖 Tween（结算画面 Reparent 会 stop 掉绑定节点的 Tween）。
    /// </summary>
    private sealed class DonQuixote_SlideDriver : Node
    {
        public NCreatureVisuals? DonQuixote_Target;

        public float DonQuixote_StartX;

        public float DonQuixote_Elapsed;

        private float DonQuixote_NextLogAt;

        public override void _Process(double DonQuixote_Delta)
        {
            NCreatureVisuals? DonQuixote_Visuals = DonQuixote_Target;
            if (DonQuixote_Visuals == null || !GodotObject.IsInstanceValid(DonQuixote_Visuals))
            {
                QueueFree();
                return;
            }

            DonQuixote_Elapsed += (float)DonQuixote_Delta;

            float DonQuixote_X = DonQuixote_ComputeX(DonQuixote_Elapsed);

            Vector2 DonQuixote_Position = DonQuixote_Visuals.GlobalPosition;
            DonQuixote_Visuals.GlobalPosition = new Vector2(DonQuixote_X, DonQuixote_Position.Y);

            // 结算画面切进来时可能在降 alpha / 压层级，这里每帧顶回去：
            // 人必须一直可见、一直在天幕与渐黑遮罩之上，否则整段演出都白做。
            if (DonQuixote_Visuals.ZIndex != DonQuixote_GameOverZIndex)
            {
                DonQuixote_Visuals.ZIndex = DonQuixote_GameOverZIndex;
            }

            if (!DonQuixote_Visuals.Visible)
            {
                DonQuixote_Visuals.Visible = true;
            }

            Color DonQuixote_Color = DonQuixote_Visuals.Modulate;
            if (DonQuixote_Color.A < 1f)
            {
                DonQuixote_Color.A = 1f;
                DonQuixote_Visuals.Modulate = DonQuixote_Color;
            }

            // 每秒打一条位置，方便在日志里确认动画到底有没有推进。
            if (DonQuixote_Elapsed >= DonQuixote_NextLogAt)
            {
                DonQuixote_NextLogAt = DonQuixote_Elapsed + 1f;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] death slide: t=" + DonQuixote_Elapsed.ToString("0.00")
                    + " x=" + DonQuixote_Visuals.GlobalPosition.X.ToString("0")
                    + " parent=" + (DonQuixote_Visuals.GetParent()?.Name.ToString() ?? "null"),
                    0);
            }

            if (DonQuixote_Elapsed >= DonQuixote_TotalSeconds)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] death slide: done x=" + DonQuixote_Visuals.GlobalPosition.X.ToString("0"),
                    0);
                QueueFree();
            }
        }

        private float DonQuixote_ComputeX(float DonQuixote_Time)
        {
            float DonQuixote_Start = DonQuixote_StartX;

            if (DonQuixote_Time <= DonQuixote_HoldSeconds)
            {
                return DonQuixote_Start;
            }

            float DonQuixote_T = DonQuixote_Time - DonQuixote_HoldSeconds;

            if (DonQuixote_T <= DonQuixote_StageOneSeconds)
            {
                float DonQuixote_K = DonQuixote_T / DonQuixote_StageOneSeconds;
                return DonQuixote_Start + DonQuixote_StageOneOffset * DonQuixote_K * DonQuixote_K * DonQuixote_K;
            }

            if (DonQuixote_T <= DonQuixote_StageOneSeconds + DonQuixote_StageTwoSeconds)
            {
                float DonQuixote_K =
                    (DonQuixote_T - DonQuixote_StageOneSeconds) / DonQuixote_StageTwoSeconds;
                return DonQuixote_Start
                    + DonQuixote_StageOneOffset
                    + (DonQuixote_StageTwoOffset - DonQuixote_StageOneOffset)
                        * DonQuixote_K * DonQuixote_K * DonQuixote_K;
            }

            return DonQuixote_Start + DonQuixote_StageTwoOffset;
        }
    }

    public static bool DonQuixote_IsDonQuixotePlayer(NCreature DonQuixote_Node)
    {
        return DonQuixote_Node?.Entity?.Player?.Character is DonQuixoteCharacter;
    }

    /// <summary>
    /// 开始（或重播）死亡位移。
    /// </summary>
    /// <param name="DonQuixote_reset">
    /// 为 true 时把当前全局 X 记为新的起点。只在 StartDeathAnim 里传 true。
    /// </param>
    public static void DonQuixote_PlaySlide(NCreature DonQuixote_Node, bool DonQuixote_reset = false)
    {
        NCreatureVisuals? DonQuixote_Visuals = DonQuixote_Node?.Visuals;
        if (DonQuixote_Visuals == null || !GodotObject.IsInstanceValid(DonQuixote_Visuals))
        {
            return;
        }

        DonQuixote_Rest DonQuixote_Rest = DonQuixote_RestPositions.GetOrCreateValue(DonQuixote_Visuals);
        if (DonQuixote_reset || !DonQuixote_Rest.DonQuixote_HasValue)
        {
            DonQuixote_Rest.DonQuixote_GlobalX = DonQuixote_Visuals.GlobalPosition.X;
            DonQuixote_Rest.DonQuixote_HasValue = true;
        }

        if (DonQuixote_Rest.DonQuixote_Driver != null
            && GodotObject.IsInstanceValid(DonQuixote_Rest.DonQuixote_Driver))
        {
            DonQuixote_Rest.DonQuixote_Driver.QueueFree();
        }

        SceneTree? DonQuixote_Tree = DonQuixote_Visuals.GetTree();
        if (DonQuixote_Tree?.Root == null)
        {
            return;
        }

        DonQuixote_SlideDriver DonQuixote_Driver = new DonQuixote_SlideDriver
        {
            Name = "DonQuixoteDeathSlideDriver",
            DonQuixote_Target = DonQuixote_Visuals,
            DonQuixote_StartX = DonQuixote_Rest.DonQuixote_GlobalX,
            ProcessMode = Node.ProcessModeEnum.Always,
        };

        DonQuixote_Tree.Root.AddChild(DonQuixote_Driver);
        DonQuixote_Rest.DonQuixote_Driver = DonQuixote_Driver;

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] death slide: global x " + DonQuixote_Rest.DonQuixote_GlobalX.ToString("0")
            + " -> " + (DonQuixote_Rest.DonQuixote_GlobalX + DonQuixote_StageOneOffset).ToString("0")
            + " -> " + (DonQuixote_Rest.DonQuixote_GlobalX + DonQuixote_StageTwoOffset).ToString("0")
            + " (driver)",
            0);
    }

    /// <summary>
    /// 结算画面重挂完角色之后调用：把人提到背景/黑幕之上并保证不透明。
    /// 位移由 driver 自己继续推进（它挂在 root 上，重挂影响不到它），只需要报一下当时的坐标。
    /// </summary>
    public static void DonQuixote_RaiseGameOverLayer()
    {
        NCombatRoom? DonQuixote_Room = NCombatRoom.Instance;
        if (DonQuixote_Room == null)
        {
            return;
        }

        foreach (NCreature DonQuixote_Node in DonQuixote_Room.CreatureNodes)
        {
            if (DonQuixote_Node?.Entity?.IsDead != true)
            {
                continue;
            }

            if (!DonQuixote_IsDonQuixotePlayer(DonQuixote_Node))
            {
                continue;
            }

            NCreatureVisuals? DonQuixote_Visuals = DonQuixote_Node.Visuals;
            if (DonQuixote_Visuals == null || !GodotObject.IsInstanceValid(DonQuixote_Visuals))
            {
                continue;
            }

            // 巴里战有一整张天幕背景，普通战斗没有；不抬层的话甩出这段会被背景／渐黑遮掉。
            DonQuixote_Visuals.ZIndex = DonQuixote_GameOverZIndex;
            DonQuixote_Visuals.Visible = true;

            // AnimateIn 的某些分支会把 _creatureContainer 子节点的 alpha 抹成 0。
            Color DonQuixote_Color = DonQuixote_Visuals.Modulate;
            if (DonQuixote_Color.A < 1f)
            {
                DonQuixote_Color.A = 1f;
                DonQuixote_Visuals.Modulate = DonQuixote_Color;
            }

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] death slide: raised over game over layer, global x "
                + DonQuixote_Visuals.GlobalPosition.X.ToString("0")
                + " parent=" + (DonQuixote_Visuals.GetParent()?.Name.ToString() ?? "null")
                + " z=" + DonQuixote_Visuals.ZIndex,
                0);
        }
    }

    public static void DonQuixote_RestorePosition(NCreature DonQuixote_Node)
    {
        NCreatureVisuals? DonQuixote_Visuals = DonQuixote_Node?.Visuals;
        if (DonQuixote_Visuals == null || !GodotObject.IsInstanceValid(DonQuixote_Visuals))
        {
            return;
        }

        if (!DonQuixote_RestPositions.TryGetValue(DonQuixote_Visuals, out DonQuixote_Rest DonQuixote_Rest)
            || DonQuixote_Rest == null
            || !DonQuixote_Rest.DonQuixote_HasValue)
        {
            return;
        }

        if (DonQuixote_Rest.DonQuixote_Driver != null
            && GodotObject.IsInstanceValid(DonQuixote_Rest.DonQuixote_Driver))
        {
            DonQuixote_Rest.DonQuixote_Driver.QueueFree();
            DonQuixote_Rest.DonQuixote_Driver = null;
        }

        Vector2 DonQuixote_Position = DonQuixote_Visuals.GlobalPosition;
        DonQuixote_Visuals.GlobalPosition =
            new Vector2(DonQuixote_Rest.DonQuixote_GlobalX, DonQuixote_Position.Y);
    }
}

/// <summary>
/// 死亡动画开始后，让老堂向左甩出画面，并把动画时长报给游戏（后续流程会等这段演示）。
/// </summary>
[HarmonyPatch(typeof(NCreature), nameof(NCreature.StartDeathAnim))]
internal static class DonQuixoteDeathSlidePatch
{
    private static void Prefix(NCreature __instance)
    {
        if (!DonQuixoteDeathSlide.DonQuixote_IsDonQuixotePlayer(__instance))
        {
            return;
        }

        DonQuixoteDeathSlide.DonQuixote_StartingDeathAnim = true;
    }

    private static void Postfix(NCreature __instance, ref float __result)
    {
        if (!DonQuixoteDeathSlide.DonQuixote_IsDonQuixotePlayer(__instance))
        {
            return;
        }

        DonQuixoteDeathSlide.DonQuixote_PlaySlide(__instance, true);

        // 原版返回 spine 当前动画的剩余时长；这里抬到整段死亡演示的长度，别让流程提前跳到结算。
        __result = Math.Max(__result, DonQuixoteDeathSlide.DonQuixote_TotalSeconds);
    }

    private static void Finalizer()
    {
        DonQuixoteDeathSlide.DonQuixote_StartingDeathAnim = false;
    }
}

/// <summary>
/// 复活时把人物挪回原位（否则会留在画面外）。
/// </summary>
[HarmonyPatch(typeof(NCreature), nameof(NCreature.StartReviveAnim))]
internal static class DonQuixoteDeathSlideRevivePatch
{
    private static void Postfix(NCreature __instance)
    {
        if (!DonQuixoteDeathSlide.DonQuixote_IsDonQuixotePlayer(__instance))
        {
            return;
        }

        DonQuixoteDeathSlide.DonQuixote_RestorePosition(__instance);
    }
}

/// <summary>
/// 结算画面出场时会把战场上所有 NCreature 的 Visuals 挂到它自己的容器里。
/// 位移由挂在 root 下的 driver 继续推进，重挂影响不到它；这里只需要在重挂之后
/// 把人物提到背景之上，所以钩 <c>AfterOverlayOpened</c>（真正调用 MoveCreaturesToDifferentLayerAndDisableUi 的地方）。
/// </summary>
[HarmonyPatch(typeof(NGameOverScreen), nameof(NGameOverScreen.AfterOverlayOpened))]
internal static class DonQuixoteDeathSlideGameOverPatch
{
    private static void Postfix()
    {
        DonQuixoteDeathSlide.DonQuixote_RaiseGameOverLayer();
    }
}
