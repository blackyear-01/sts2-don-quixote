using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;

namespace DonQuixote;

/// <summary>
/// 白月骑士-巴里的血量不随多人局的人数增长：
/// 原版 <see cref="Creature.ScaleMonsterHpForMultiplayer"/> 会把敌人血量乘上人数与章节系数，
/// 这里对巴里直接跳过。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.ScaleMonsterHpForMultiplayer))]
internal static class DonQuixoteWhiteMoonHpScalePatch
{
    [HarmonyPrefix]
    private static bool Prefix(Creature __instance)
    {
        try
        {
            return !DonQuixoteWhiteMoonDuelRules.DonQuixote_IsWhiteMoonKnight(__instance);
        }
        catch (Exception)
        {
            return true;
        }
    }
}

/// <summary>
/// 同上：巴里获得的格挡也不吃多人缩放（否则血量不涨、护盾却翻倍）。
/// </summary>
[HarmonyPatch(typeof(MultiplayerScalingModel), nameof(MultiplayerScalingModel.ModifyBlockMultiplicative))]
internal static class DonQuixoteWhiteMoonBlockScalePatch
{
    [HarmonyPrefix]
    private static bool Prefix(Creature target, ref decimal __result)
    {
        try
        {
            if (target != null && DonQuixoteWhiteMoonDuelRules.DonQuixote_IsWhiteMoonKnight(target))
            {
                __result = 1m;
                return false;
            }
        }
        catch (Exception)
        {
        }

        return true;
    }
}

/// <summary>
/// 原版的多人数值表只覆盖第 1~3 章，actIndex &gt;= 3 会直接抛异常。
/// 折射轨道线是第 4 层、别的 mod 的层还可能被挤到第 5 层，这里补上这两档，
/// 顺便把「第 4 层以后」的系数按 Boss / 普通房区分开。
/// </summary>
[HarmonyPatch(typeof(MultiplayerScalingModel), nameof(MultiplayerScalingModel.GetMultiplayerScaling))]
internal static class DonQuixoteMultiplayerScalingPatch
{
    [HarmonyPrefix]
    private static bool Prefix(EncounterModel encounter, int actIndex, ref decimal __result)
    {
        if (actIndex <= 2)
        {
            return true;
        }

        __result = encounter != null && encounter.RoomType == RoomType.Boss ? 1.3m : 1.2m;
        return false;
    }
}
