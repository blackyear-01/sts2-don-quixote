using System;
using DonQuixote.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace DonQuixote;

/// <summary>
/// 「堂吉诃德派硬血奥义-球」的牌面伤害预览。
/// 原版 <see cref="DamageVar.UpdateCardPreview"/> 只算基础伤害 + 力量/虚弱，所以这张卡会一直显示 50/55，
/// 看不出硬血、复还的血之冲动与血宴倍率带来的增伤。这里按 OnPlay 的同一套公式补上。
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.UpdateDynamicVarPreview))]
internal static class DonQuixoteOrbDamagePreviewPatch
{
    private static void Postfix(CardModel __instance, DynamicVarSet dynamicVarSet)
    {
        try
        {
            if (__instance is not DonQuixoteHardBloodOrb DonQuixote_orb || dynamicVarSet == null)
            {
                return;
            }

            DynamicVar DonQuixote_damage;
            if (!dynamicVarSet.TryGetValue("Damage", out DonQuixote_damage) || DonQuixote_damage == null)
            {
                return;
            }

            Creature DonQuixote_owner = DonQuixote_orb.Owner?.Creature;
            if (DonQuixote_owner == null)
            {
                return;
            }

            // 硬血：最多付得起卡面写的消耗量（硬血不足时按持有量结算）。
            int DonQuixote_cost = DonQuixote_orb.DonQuixote_HardBloodCost;
            int DonQuixote_have = DonQuixoteBloodMagic.DonQuixote_HardBlood(DonQuixote_owner);
            int DonQuixote_paid = DonQuixote_have > DonQuixote_cost ? DonQuixote_cost : DonQuixote_have;
            if (DonQuixote_paid < 0)
            {
                DonQuixote_paid = 0;
            }

            int DonQuixote_impulse = DonQuixoteBloodMagic.DonQuixote_BloodImpulse(DonQuixote_owner);

            decimal DonQuixote_bonus = DonQuixoteBloodMagic.DonQuixote_HardBloodDamageBonus(DonQuixote_paid)
                + (DonQuixote_impulse * DonQuixote_Var(DonQuixote_orb, "ImpulseBonus"));

            int DonQuixote_total = DonQuixoteBloodMagic.DonQuixote_FeastTotal(DonQuixote_owner);
            int DonQuixote_multiplier = Math.Max(1, DonQuixote_Var(DonQuixote_orb, "FeastMultiplier"));
            decimal DonQuixote_feastMultiplier = 1m + (DonQuixote_total * 0.01m * DonQuixote_multiplier);

            DonQuixote_damage.PreviewValue = (DonQuixote_damage.PreviewValue + DonQuixote_bonus) * DonQuixote_feastMultiplier;
        }
        catch (Exception)
        {
            // 预览出错不影响任何结算，直接放弃这次修正。
        }
    }

    private static int DonQuixote_Var(CardModel DonQuixote_card, string DonQuixote_name)
    {
        DynamicVar DonQuixote_var;
        return DonQuixote_card.DynamicVars.TryGetValue(DonQuixote_name, out DonQuixote_var) && DonQuixote_var != null
            ? DonQuixote_var.IntValue
            : 0;
    }
}
