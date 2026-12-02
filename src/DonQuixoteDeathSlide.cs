using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace DonQuixote;

/// <summary>
/// 老堂的死亡表现：不播原版的 Dead，改成播受击动作，然后向左平移出画面。
///
/// 拆成两处：
/// 1. <see cref="DonQuixoteAnimationTriggerPatch"/> 把 "Dead" 这个 trigger 换成 "Hit"；
/// 2. <see cref="NCreature.StartDeathAnim"/> 的 Postfix 起一个左移动画。
/// 复活时把位移还原，避免复活后人物留在画面外。
/// </summary>
internal static class DonQuixoteDeathSlide
{
    private const float DonQuixote_SlideDelay = 0.15f;

    private const float DonQuixote_SlideDuration = 0.6f;

    /// <summary>
    /// 左移的目标点：视口左侧再出去一点，保证整个人物（含披风）完全离开画面。
    /// </summary>
    private const float DonQuixote_OffscreenMargin = 0.35f;

    private sealed class DonQuixote_Rest
    {
        public float DonQuixote_X;

        public bool DonQuixote_HasValue;
    }

    private static readonly ConditionalWeakTable<NCreatureVisuals, DonQuixote_Rest> DonQuixote_RestPositions =
        new ConditionalWeakTable<NCreatureVisuals, DonQuixote_Rest>();

    /// <summary>
    /// 只把「正在开始死亡动画」那一刻的 Dead trigger 换成 Hit；
    /// 创建已死角色的节点时（_Ready 里的 Dead）保持原样。
    /// </summary>
    public static bool DonQuixote_StartingDeathAnim;

    public static bool DonQuixote_IsDonQuixotePlayer(NCreature DonQuixote_Node)
    {
        return DonQuixote_Node?.Entity?.Player?.Character is DonQuixoteCharacter;
    }

    public static void DonQuixote_PlaySlide(NCreature DonQuixote_Node)
    {
        NCreatureVisuals DonQuixote_Visuals = DonQuixote_Node?.Visuals;
        if (DonQuixote_Visuals == null || !GodotObject.IsInstanceValid(DonQuixote_Visuals))
        {
            return;
        }

        DonQuixote_Rest DonQuixote_Rest = DonQuixote_RestPositions.GetOrCreateValue(DonQuixote_Visuals);
        if (!DonQuixote_Rest.DonQuixote_HasValue)
        {
            DonQuixote_Rest.DonQuixote_X = DonQuixote_Visuals.Position.X;
            DonQuixote_Rest.DonQuixote_HasValue = true;
        }

        float DonQuixote_viewportWidth = DonQuixote_Visuals.GetViewportRect().Size.X;
        if (DonQuixote_viewportWidth <= 0f)
        {
            DonQuixote_viewportWidth = 1920f;
        }

        // 目标屏幕坐标 = 左边界再往左一点；换算成 Visuals 自己的局部位移。
        float DonQuixote_targetGlobalX = -DonQuixote_viewportWidth * DonQuixote_OffscreenMargin;
        float DonQuixote_distance = DonQuixote_Visuals.GlobalPosition.X - DonQuixote_targetGlobalX;
        if (DonQuixote_distance <= 0f)
        {
            DonQuixote_distance = DonQuixote_viewportWidth;
        }

        Tween DonQuixote_Tween = DonQuixote_Visuals.CreateTween();
        DonQuixote_Tween
            .TweenProperty(
                DonQuixote_Visuals,
                "position:x",
                DonQuixote_Rest.DonQuixote_X - DonQuixote_distance,
                DonQuixote_SlideDuration)
            .SetDelay(DonQuixote_SlideDelay)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.In);

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] death slide: distance=" + DonQuixote_distance.ToString("0"),
            0);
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
/// 死亡动画开始后，让老堂向左平移出画面。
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

    private static void Postfix(NCreature __instance)
    {
        if (!DonQuixoteDeathSlide.DonQuixote_IsDonQuixotePlayer(__instance))
        {
            return;
        }

        DonQuixoteDeathSlide.DonQuixote_PlaySlide(__instance);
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
