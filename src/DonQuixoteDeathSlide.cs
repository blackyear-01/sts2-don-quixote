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
/// 2. 然后按两段三次方曲线把人往左甩出画面：0.18s 静止 → 0.30s 冲到 -440 → 0.47s 冲到 -2100；
/// 3. 把 StartDeathAnim 的返回值抬到整段动作的长度，让后续流程等这段演示播完。
///
/// 复活时把位移还原，避免复活后人物留在画面外。
/// </summary>
internal static class DonQuixoteDeathSlide
{
    /// <summary>开始甩出去之前的静止时间（秒）。</summary>
    private const float DonQuixote_HoldSeconds = 0.18f;

    /// <summary>第一段：小幅后撤，给「被打退」一个起势。</summary>
    private const float DonQuixote_StageOneOffset = -440f;

    private const float DonQuixote_StageOneSeconds = 0.30f;

    /// <summary>第二段：直接甩出屏幕。</summary>
    private const float DonQuixote_StageTwoOffset = -2100f;

    private const float DonQuixote_StageTwoSeconds = 0.47f;

    /// <summary>整段动作时长，与 make_spine.py 的 DonQuixote_evade_end 对齐。</summary>
    public const float DonQuixote_TotalSeconds =
        DonQuixote_HoldSeconds + DonQuixote_StageOneSeconds + DonQuixote_StageTwoSeconds;

    private sealed class DonQuixote_Rest
    {
        public float DonQuixote_X;

        public bool DonQuixote_HasValue;

        public Tween? DonQuixote_Tween;
    }

    private static readonly ConditionalWeakTable<NCreatureVisuals, DonQuixote_Rest> DonQuixote_RestPositions =
        new ConditionalWeakTable<NCreatureVisuals, DonQuixote_Rest>();

    /// <summary>
    /// 只把「正在开始死亡动画」那一刻的 Dead trigger 换成 Evade；
    /// 创建已死角色的节点时（_Ready 里的 Dead）保持原样。
    /// </summary>
    public static bool DonQuixote_StartingDeathAnim;

    public static bool DonQuixote_IsDonQuixotePlayer(NCreature DonQuixote_Node)
    {
        return DonQuixote_Node?.Entity?.Player?.Character is DonQuixoteCharacter;
    }

    public static void DonQuixote_PlaySlide(NCreature DonQuixote_Node, bool DonQuixote_restart = false)
    {
        NCreatureVisuals DonQuixote_Visuals = DonQuixote_Node?.Visuals;
        if (DonQuixote_Visuals == null || !GodotObject.IsInstanceValid(DonQuixote_Visuals))
        {
            return;
        }

        DonQuixote_Rest DonQuixote_Rest = DonQuixote_RestPositions.GetOrCreateValue(DonQuixote_Visuals);
        // 结算画面会把 Visuals 挂到自己的容器下（局部坐标变了），所以那里要按新坐标重新起一段。
        if (DonQuixote_restart || !DonQuixote_Rest.DonQuixote_HasValue)
        {
            DonQuixote_Rest.DonQuixote_X = DonQuixote_Visuals.Position.X;
            DonQuixote_Rest.DonQuixote_HasValue = true;
        }

        if (DonQuixote_Rest.DonQuixote_Tween != null
            && GodotObject.IsInstanceValid(DonQuixote_Rest.DonQuixote_Tween)
            && DonQuixote_Rest.DonQuixote_Tween.IsRunning())
        {
            DonQuixote_Rest.DonQuixote_Tween.Kill();
        }

        float DonQuixote_StartX = DonQuixote_Rest.DonQuixote_X;

        Tween DonQuixote_Tween = DonQuixote_Visuals.CreateTween();

        // 结算结束/游戏结束画面有可能把场景树暂停，Tween 默认跟着节点的处理模式走，这里让它照常推进。
        DonQuixote_Tween.SetPauseMode(Tween.TweenPauseMode.Process);

        DonQuixote_Tween.TweenInterval(DonQuixote_HoldSeconds);

        // 两段都是三次方加速：先是慢慢被打退，然后越飞越快直到出画。
        DonQuixote_Tween
            .TweenProperty(
                DonQuixote_Visuals,
                "position:x",
                DonQuixote_StartX + DonQuixote_StageOneOffset,
                DonQuixote_StageOneSeconds)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.In);

        DonQuixote_Tween
            .TweenProperty(
                DonQuixote_Visuals,
                "position:x",
                DonQuixote_StartX + DonQuixote_StageTwoOffset,
                DonQuixote_StageTwoSeconds)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.In);

        DonQuixote_Rest.DonQuixote_Tween = DonQuixote_Tween;

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] death slide: x " + DonQuixote_StartX.ToString("0")
            + " -> " + (DonQuixote_StartX + DonQuixote_StageOneOffset).ToString("0")
            + " -> " + (DonQuixote_StartX + DonQuixote_StageTwoOffset).ToString("0")
            + (DonQuixote_restart ? " (after reparent)" : string.Empty),
            0);
    }

    /// <summary>
    /// 结算画面会把玩家（已经死掉）的 Visuals 重新挂到自己的容器下并改局部坐标，
    /// 那时候在战斗房间里起的位移就作废了，这里按新坐标重起一段。
    /// </summary>
    public static void DonQuixote_RestartSlideOnGameOver()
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

            DonQuixote_PlaySlide(DonQuixote_Node, true);
        }
    }

    public static void DonQuixote_RestorePosition(NCreature DonQuixote_Node)
    {
        NCreatureVisuals DonQuixote_Visuals = DonQuixote_Node?.Visuals;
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

        DonQuixote_Visuals.Position = new Vector2(DonQuixote_Rest.DonQuixote_X, DonQuixote_Visuals.Position.Y);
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

        DonQuixoteDeathSlide.DonQuixote_PlaySlide(__instance);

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
/// 结算画面出场时会把战场上所有 NCreature 的 Visuals 挂到它自己的容器里（局部坐标随之改变），
/// 所以在这之后按新坐标重起一段左移；否则之前那一段会被重挂打断，看起来就是「直接消失」。
/// </summary>
[HarmonyPatch(typeof(NGameOverScreen), nameof(NGameOverScreen._Ready))]
internal static class DonQuixoteDeathSlideGameOverPatch
{
    private static void Postfix()
    {
        DonQuixoteDeathSlide.DonQuixote_RestartSlideOnGameOver();
    }
}
