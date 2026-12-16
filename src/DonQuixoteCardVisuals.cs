using System.Collections.Generic;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace DonQuixote;

/// <summary>
/// 卡框 / 能量图标替换：- 本模组的普通卡统一使用「卡框 1」。
/// </summary>
internal static class DonQuixoteCardVisuals
{
    public const string DonQuixote_FramePath = "res://DonQuixote/images/cards/frame1.png";

    public const string DonQuixote_CorruptedFramePath = "res://DonQuixote/images/cards/frame2.png";

    public const string DonQuixote_EnergyIconPath = "res://DonQuixote/images/ui/energy_icon.png";

    private static readonly Dictionary<string, Texture2D> DonQuixote_Cache = new Dictionary<string, Texture2D>();

    private static Texture2D DonQuixote_Load(string DonQuixote_path)
    {
        Texture2D DonQuixote_texture;
        if (DonQuixote_Cache.TryGetValue(DonQuixote_path, out DonQuixote_texture) && GodotObject.IsInstanceValid(DonQuixote_texture))
        {
            return DonQuixote_texture;
        }

        DonQuixote_texture = ResourceLoader.Load<Texture2D>(DonQuixote_path, null, ResourceLoader.CacheMode.Reuse);
        if (DonQuixote_texture != null)
        {
            DonQuixote_Cache[DonQuixote_path] = DonQuixote_texture;
        }

        return DonQuixote_texture;
    }

    /// <summary>
    /// 是否为本模组的卡（含堕落版本）。
    /// </summary>
    public static bool DonQuixote_IsOurCard(CardModel DonQuixote_card)
    {
        return DonQuixote_card != null && DonQuixote_card.GetType().Namespace == "DonQuixote.Cards";
    }

    /// <summary>
    /// 是否为堕落版本的卡。
    /// </summary>
    public static bool DonQuixote_IsCorrupted(CardModel DonQuixote_card)
    {
        return DonQuixote_card is IDonQuixoteCorruptedCard;
    }

    public static Texture2D DonQuixote_EnergyIcon()
    {
        return DonQuixote_Load(DonQuixote_EnergyIconPath);
    }

    public static Texture2D DonQuixote_FrameFor(CardModel DonQuixote_card)
    {
        if (!DonQuixote_IsOurCard(DonQuixote_card))
        {
            return null;
        }

        return DonQuixote_Load(
            DonQuixote_IsCorrupted(DonQuixote_card) ? DonQuixote_CorruptedFramePath : DonQuixote_FramePath);
    }

    /// <summary>
    /// 本模组卡面插画的下移量（卡面局部坐标，卡牌 300x422）。
    /// 原版卡名区 TitleLabel 是 y -204..-150，插画 Portrait 从 -168 开始，卡名下面 18px
    /// 一直压在插画上；把插画整体下移 18，卡名就落在卡框本体上。
    /// 卡框贴图里的插画窗口必须同步下移（tools/gen_card_frames.py 的 CARD_FRAME_WINDOW）。
    /// </summary>
    public const float DonQuixote_PortraitShiftY = 18f;

    private const float DonQuixote_PortraitTop = -168f;

    private const float DonQuixote_PortraitBottom = 22f;

    // 插画外面那圈灰框是原版的 PortraitBorder 节点（不是卡框贴图的一部分），
    // 场景里固定 -164..46，比插画上沿还高 4px，所以它才是真正压住卡名的那圈框。
    private const float DonQuixote_PortraitBorderTop = -164f;

    private const float DonQuixote_PortraitBorderBottom = 46f;

    /// <summary>
    /// 卡名横幅（%TitleBanner + %TitleLabel）的下移量 —— 普通卡（卡面 1）。
    ///
    /// 卡框贴图顶部那条「LA MANCHALAND」装饰带在贴图 y 0..70（卡面局部 -211..-176），
    /// 带上的金色字在贴图 y 13..51（局部 -204..-185）。原版卡名横幅从 -207 开始，会整条压住装饰带。
    /// 横幅贴图顶部有约 10px 透明留白，所以「看得见的上沿」= -207 + 10 + 下移量；
    /// 取 12 → 约 -185，正好贴住装饰带金色字的底边（横幅像从带子底下伸出来）。
    /// 卡名与横幅一起移，名字仍在绶带正中间。
    ///
    /// 只移横幅不动插画：插画+外框已经到底了（PortraitBorder 下沿 64 紧贴描述首行 ~+70），
    /// 再往下就会压到描述文字。
    /// </summary>
    public const float DonQuixote_TitlePlateShiftY = 12f;

    /// <summary>
    /// 卡名横幅的下移量 —— 堕落卡（卡面 2）。
    /// 卡面 2 的装饰带更高（贴图亮色到 y≈95、字到 y≈89 → 局部约 -166），
    /// 24 的位置在实机上「刚刚正好」，所以两张卡框各用各的值，别统一。
    /// </summary>
    public const float DonQuixote_TitlePlateShiftCorruptedY = 24f;

    /// <summary>
    /// 卡牌描述（%DescriptionLabel）的下移量。
    ///
    /// 原版描述框 = 卡面局部 y 37..173、`vertical_alignment = 1`（垂直居中）。
    /// 插画外框（%PortraitBorder）跟着插画下移 18 后，下沿从 46 变成 64，
    /// 而描述框上沿还是 37 —— 描线有多长就压多少：三行文字从 72 开始没事，
    /// **四行从 61、五行从 50 开始**，首行就被外框底边切掉一截，看着像「描述被挡住了一点」。
    /// 描述框上下沿跟着外框一起下移同样 18（37..173 → 55..191），
    /// 描述与外框的相对间距就和原版完全一致，不论几行都不会再被压。
    /// 卡面底部到 211 还剩 20，不会顶到卡边。
    /// </summary>
    public const float DonQuixote_DescriptionShiftY = 18f;

    private const float DonQuixote_DescriptionTop = 37f;

    private const float DonQuixote_DescriptionBottom = 173f;

    private const float DonQuixote_TitleBannerTop = -207f;

    private const float DonQuixote_TitleBannerBottom = -124f;

    private const float DonQuixote_TitleLabelTop = -204f;

    private const float DonQuixote_TitleLabelBottom = -150f;

    /// <summary>
    /// 按卡的归属调整插画、插画外框、卡名横幅的位置：本模组的卡下移，其它卡还原（卡牌对象池会复用节点）。
    /// </summary>
    public static void DonQuixote_ApplyPortraitShift(NCard DonQuixote_Card)
    {
        if (DonQuixote_Card == null || !GodotObject.IsInstanceValid(DonQuixote_Card))
        {
            return;
        }

        bool DonQuixote_Ours = DonQuixote_IsOurCard(DonQuixote_Card.Model);
        float DonQuixote_Shift = DonQuixote_Ours ? DonQuixote_PortraitShiftY : 0f;

        bool DonQuixote_Changed = DonQuixote_ChangeNode(
            DonQuixote_Card, "%Portrait", DonQuixote_PortraitTop, DonQuixote_PortraitBottom, DonQuixote_Shift);

        // 外框跟着一起移，否则插画往下走了、框还在原位，看着就像卡图冲出边框。
        DonQuixote_ChangeNode(
            DonQuixote_Card, "%PortraitBorder", DonQuixote_PortraitBorderTop, DonQuixote_PortraitBorderBottom,
            DonQuixote_Shift);

        // 卡名横幅与卡名文字：一起下移，把顶部装饰带的字让出来。
        // 两张卡框的装饰带高度不同，所以位移分开取（堕落卡 = 24，普通卡 = 12）。
        float DonQuixote_PlateShift = 0f;
        if (DonQuixote_Ours)
        {
            DonQuixote_PlateShift = DonQuixote_IsCorrupted(DonQuixote_Card.Model)
                ? DonQuixote_TitlePlateShiftCorruptedY
                : DonQuixote_TitlePlateShiftY;
        }

        DonQuixote_ChangeNode(
            DonQuixote_Card, "%TitleBanner", DonQuixote_TitleBannerTop, DonQuixote_TitleBannerBottom,
            DonQuixote_PlateShift);
        DonQuixote_ChangeNode(
            DonQuixote_Card, "%TitleLabel", DonQuixote_TitleLabelTop, DonQuixote_TitleLabelBottom,
            DonQuixote_PlateShift);

        // 描述整体下移一点，让开插画外框的下沿（外框跟着插画下移后压在描述框上沿上）。
        DonQuixote_ChangeNode(
            DonQuixote_Card, "%DescriptionLabel", DonQuixote_DescriptionTop, DonQuixote_DescriptionBottom,
            DonQuixote_Ours ? DonQuixote_DescriptionShiftY : 0f);

        if (DonQuixote_Changed && DonQuixote_Ours && !DonQuixote_PortraitShiftLogged)
        {
            DonQuixote_PortraitShiftLogged = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                $"[DonQuixote] portrait + border shifted by {DonQuixote_Shift}, title plate by {DonQuixote_PlateShift}",
                0);
        }
    }

    private static bool DonQuixote_ChangeNode(
        NCard DonQuixote_Card, string DonQuixote_NodeName, float DonQuixote_BaseTop, float DonQuixote_BaseBottom,
        float DonQuixote_Shift)
    {
        Control DonQuixote_Node = DonQuixote_Card.GetNodeOrNull<Control>(DonQuixote_NodeName);
        if (DonQuixote_Node == null || !GodotObject.IsInstanceValid(DonQuixote_Node))
        {
            return false;
        }

        float DonQuixote_Top = DonQuixote_BaseTop + DonQuixote_Shift;
        float DonQuixote_Bottom = DonQuixote_BaseBottom + DonQuixote_Shift;
        if (Mathf.IsEqualApprox(DonQuixote_Node.OffsetTop, DonQuixote_Top)
            && Mathf.IsEqualApprox(DonQuixote_Node.OffsetBottom, DonQuixote_Bottom))
        {
            return false;
        }

        DonQuixote_Node.OffsetTop = DonQuixote_Top;
        DonQuixote_Node.OffsetBottom = DonQuixote_Bottom;
        return true;
    }

    private static bool DonQuixote_PortraitShiftLogged;
}

/// <summary>
/// 卡面插画下移：卡名（TitleLabel）下沿比插画上沿低 18，卡名一直被插画顶着。
/// 挂在三个时机上（_Ready / UpdateVisuals / Reload），卡牌刚实例化、刷新视图、重载时都能补上。
/// </summary>
[HarmonyPatch(typeof(NCard), nameof(NCard.UpdateVisuals))]
internal static class DonQuixoteCardPortraitShiftPatch
{
    private static void Postfix(NCard __instance)
    {
        DonQuixoteCardVisuals.DonQuixote_ApplyPortraitShift(__instance);
    }
}

[HarmonyPatch(typeof(NCard), "_Ready")]
internal static class DonQuixoteCardPortraitShiftReadyPatch
{
    private static void Postfix(NCard __instance)
    {
        DonQuixoteCardVisuals.DonQuixote_ApplyPortraitShift(__instance);
    }
}

[HarmonyPatch]
internal static class DonQuixoteCardPortraitShiftReloadPatch
{
    private static System.Reflection.MethodBase TargetMethod()
    {
        return AccessTools.Method(typeof(NCard), "Reload");
    }

    private static void Postfix(NCard __instance)
    {
        DonQuixoteCardVisuals.DonQuixote_ApplyPortraitShift(__instance);
    }
}

/// <summary>
/// 卡框：普通卡 -> 卡框 1，堕落卡 -> 卡框 2。
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.Frame), MethodType.Getter)]
internal static class DonQuixoteCardFramePatch
{
    private static void Postfix(CardModel __instance, ref Texture2D __result)
    {
        Texture2D DonQuixote_texture = DonQuixoteCardVisuals.DonQuixote_FrameFor(__instance);
        if (DonQuixote_texture != null)
        {
            __result = DonQuixote_texture;
        }
    }
}

/// <summary>
/// 卡面费用图标：换成模组的能量图标。
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.EnergyIcon), MethodType.Getter)]
internal static class DonQuixoteCardEnergyIconPatch
{
    private static void Postfix(CardModel __instance, ref Texture2D __result)
    {
        if (!DonQuixoteCardVisuals.DonQuixote_IsOurCard(__instance))
        {
            return;
        }

        Texture2D DonQuixote_texture = DonQuixoteCardVisuals.DonQuixote_EnergyIcon();
        if (DonQuixote_texture != null)
        {
            __result = DonQuixote_texture;
        }
    }
}

/// <summary>
/// 卡池能量图标路径：卡池路径由 EnergyColorName 拼出来，这里改成模组的图标。
/// </summary>
[HarmonyPatch(typeof(CardPoolModel), nameof(CardPoolModel.EnergyIconPath), MethodType.Getter)]
internal static class DonQuixoteCardPoolEnergyIconPatch
{
    private static void Postfix(CardPoolModel __instance, ref string __result)
    {
        if (__instance is DonQuixoteCardPool)
        {
            __result = DonQuixoteCardVisuals.DonQuixote_EnergyIconPath;
        }
    }
}

/// <summary>
/// 关键词的升级效果：原版卡在升级前就把关键词抄进本地集合。
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.GetKeywordsWithSources))]
internal static class DonQuixoteKeywordUpgradePatch
{
    private static void Postfix(CardModel __instance, ref IReadOnlySet<CardKeyword> __result)
    {
        if (__instance == null || !DonQuixoteCardVisuals.DonQuixote_IsOurCard(__instance) || !__instance.IsUpgraded)
        {
            return;
        }

        bool DonQuixote_dropsExhaust =
            __instance is Cards.DonQuixoteFollowerConversion || __instance is Cards.DonQuixoteBeRunThrough;

        bool DonQuixote_gainsInnate =
            __instance is Cards.DonQuixoteKnightDream
            || __instance is Cards.DonQuixoteFamilyResponsibility
            || __instance is Cards.DonQuixoteIrresponsibleDream;

        if (!DonQuixote_dropsExhaust && !DonQuixote_gainsInnate)
        {
            return;
        }

        HashSet<CardKeyword> DonQuixote_keywords = __result == null
            ? new HashSet<CardKeyword>()
            : new HashSet<CardKeyword>(__result);

        if (DonQuixote_dropsExhaust)
        {
            DonQuixote_keywords.Remove(CardKeyword.Exhaust);
        }

        if (DonQuixote_gainsInnate)
        {
            DonQuixote_keywords.Add(CardKeyword.Innate);
        }

        __result = DonQuixote_keywords;
    }
}
