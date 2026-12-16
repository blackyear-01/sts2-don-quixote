using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace DonQuixote;

/// <summary>
/// 层数一变就要换图标的状态（目前只有「情感等级」）。
/// 图标路径按 Amount 算出来，NPower 那边补一次贴图刷新。
/// </summary>
public interface DonQuixote_IAmountIconPower
{
    Texture2D DonQuixote_AmountIcon { get; }

    Texture2D DonQuixote_AmountBigIcon { get; }
}

/// <summary>
/// 原版 NPower 只在 _Ready 时读一次 Model.Icon，之后加层只刷新数字，图标是死的。
/// 这里挂在 RefreshAmount 后面（_Ready 的 Reload 与层数变化都会走到它），
/// 把按层数算出来的贴图重新贴上去。
/// </summary>
[HarmonyPatch(typeof(NPower), "RefreshAmount")]
internal static class DonQuixoteAmountIconRefreshPatch
{
    private static AccessTools.FieldRef<NPower, TextureRect?>? DonQuixote_IconField;

    private static AccessTools.FieldRef<NPower, CpuParticles2D?>? DonQuixote_FlashField;

    private static bool DonQuixote_FieldsResolved;

    private static bool DonQuixote_Warned;

    [HarmonyPostfix]
    private static void Postfix(NPower __instance)
    {
        try
        {
            if (__instance == null
                || __instance.Model is not DonQuixote_IAmountIconPower DonQuixote_power)
            {
                return;
            }

            DonQuixote_ResolveFields();

            if (DonQuixote_IconField != null)
            {
                TextureRect? DonQuixote_icon = DonQuixote_IconField(__instance);
                if (DonQuixote_icon != null)
                {
                    DonQuixote_icon.Texture = DonQuixote_power.DonQuixote_AmountIcon;
                }
            }

            if (DonQuixote_FlashField != null)
            {
                CpuParticles2D? DonQuixote_flash = DonQuixote_FlashField(__instance);
                if (DonQuixote_flash != null)
                {
                    DonQuixote_flash.Texture = DonQuixote_power.DonQuixote_AmountBigIcon;
                }
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            if (DonQuixote_Warned)
            {
                return;
            }

            DonQuixote_Warned = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] amount icon refresh failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 字段名是原版内部的，取不到就安静放弃（图标维持第一次贴上去的水平）。
    /// </summary>
    private static void DonQuixote_ResolveFields()
    {
        if (DonQuixote_FieldsResolved)
        {
            return;
        }

        DonQuixote_FieldsResolved = true;

        try
        {
            DonQuixote_IconField = AccessTools.FieldRefAccess<NPower, TextureRect?>("_icon");
        }
        catch (Exception)
        {
            DonQuixote_IconField = null;
        }

        try
        {
            DonQuixote_FlashField = AccessTools.FieldRefAccess<NPower, CpuParticles2D?>("_powerFlash");
        }
        catch (Exception)
        {
            DonQuixote_FlashField = null;
        }
    }
}
