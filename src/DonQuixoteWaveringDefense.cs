using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using DonQuixote.Powers;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace DonQuixote;

/// <summary>
/// 摇曳【血魔】的护盾结算。
///
/// 默认：我方回合结束时给「裸值」护盾（不经过敏捷 / 脆弱 / 任何附魔），获得时不额外给盾。
/// 开启「摇曳【血魔】视为特殊防御」后：
/// 1. 敏捷与防御类附魔直接抬高「施加的层数」（而不是抬高结算时的护盾值）；
/// 2. 护盾按层数裸值结算，因此不受脆弱削减；
/// 3. 获得时立刻给一次等量护盾；
/// 4. 回合开始的顺序改为「先减半，再按剩余层数给盾」。
/// </summary>
internal static class DonQuixoteWaveringDefense
{
    private sealed class DonQuixote_Stamp
    {
        public int DonQuixote_Round;
    }

    /// <summary>
    /// 每个角色「本回合的回合开始护盾已经给过」的回合号，防止同一回合重复结算。
    /// </summary>
    private static readonly ConditionalWeakTable<Creature, DonQuixote_Stamp> DonQuixote_TurnStartGrants =
        new ConditionalWeakTable<Creature, DonQuixote_Stamp>();

    /// <summary>
    /// 计算实际施加的摇曳层数。
    /// 开启「视为特殊防御」时：卡牌附魔的护盾加成 → 防御类附魔的乘区 → 敏捷（与加格挡同样的加值），
    /// 全部直接算进层数里。关闭时原样返回。
    /// </summary>
    public static int DonQuixote_AmountToApply(Creature DonQuixote_owner, int DonQuixote_amount, CardModel DonQuixote_source)
    {
        if (!DonQuixoteSettingsPage.DonQuixote_WaveringAsDefense
            || DonQuixote_owner == null
            || DonQuixote_amount <= 0)
        {
            return DonQuixote_amount;
        }

        decimal DonQuixote_scaled = DonQuixote_amount;

        // 防御相关的附魔（灵巧 / 粘稠 之类改护盾数值的）先按护盾管线的同一顺序吃一遍。
        EnchantmentModel DonQuixote_enchantment = DonQuixote_source?.Enchantment;
        if (DonQuixote_enchantment != null)
        {
            DonQuixote_scaled += DonQuixote_enchantment.EnchantBlockAdditive(DonQuixote_scaled);
            DonQuixote_scaled *= DonQuixote_enchantment.EnchantBlockMultiplicative(DonQuixote_scaled);
        }

        // 敏捷：和加格挡一样是加值（可以是负数）。
        DonQuixote_scaled += DonQuixoteBloodMagic.DonQuixote_AmountOf<DexterityPower>(DonQuixote_owner);

        int DonQuixote_result = (int)Math.Ceiling(DonQuixote_scaled);
        if (DonQuixote_result < 0)
        {
            DonQuixote_result = 0;
        }

        if (DonQuixote_result != DonQuixote_amount)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] wavering apply scaled: " + DonQuixote_amount + " -> " + DonQuixote_result, 0);
        }

        return DonQuixote_result;
    }

    /// <summary>
    /// 按当前摇曳层数结算一次「回合开始护盾」，同一回合只结算一次。
    /// </summary>
    public static async Task DonQuixote_GrantTurnStartBlock(Creature DonQuixote_owner)
    {
        if (!DonQuixoteSettingsPage.DonQuixote_WaveringAsDefense
            || DonQuixote_owner == null
            || DonQuixote_owner.IsDead)
        {
            return;
        }

        int DonQuixote_amount = DonQuixoteBloodMagic.DonQuixote_AmountOf<DonQuixotePowerWavering>(DonQuixote_owner);
        await DonQuixote_GrantBlock(DonQuixote_owner, DonQuixote_amount, true);
    }

    /// <summary>
    /// 给一次摇曳护盾。护盾一律按裸值结算：敏捷与防御附魔已经在「施加层数」那一步算过了，
    /// 这里再走一遍修正就是重复计算，而且脆弱会把数值压掉。
    /// <paramref name="DonQuixote_turnStart"/> 为 true 时登记回合号，让同一回合的另一处回合开始结算跳过。
    /// </summary>
    public static async Task DonQuixote_GrantBlock(
        Creature DonQuixote_owner,
        int DonQuixote_amount,
        bool DonQuixote_turnStart = false)
    {
        if (DonQuixote_owner == null || DonQuixote_owner.IsDead || DonQuixote_amount <= 0)
        {
            return;
        }

        if (DonQuixote_turnStart)
        {
            int DonQuixote_round = DonQuixote_CurrentRound(DonQuixote_owner);
            if (DonQuixote_round > 0)
            {
                if (DonQuixote_AlreadyGranted(DonQuixote_owner, DonQuixote_round))
                {
                    return;
                }

                DonQuixote_TurnStartGrants.GetOrCreateValue(DonQuixote_owner).DonQuixote_Round = DonQuixote_round;
            }
        }

        // 裸值结算：不经过敏捷、脆弱或任何其它修正。
        DonQuixoteBloodMagic.DonQuixote_RawBlockGain = true;
        try
        {
            await CreatureCmd.GainBlock(DonQuixote_owner, DonQuixote_amount, ValueProp.Move, null, false);
        }
        finally
        {
            DonQuixoteBloodMagic.DonQuixote_RawBlockGain = false;
        }
    }

    private static bool DonQuixote_AlreadyGranted(Creature DonQuixote_owner, int DonQuixote_round)
    {
        return DonQuixote_TurnStartGrants.TryGetValue(DonQuixote_owner, out DonQuixote_Stamp DonQuixote_stamp)
            && DonQuixote_stamp != null
            && DonQuixote_stamp.DonQuixote_Round == DonQuixote_round;
    }

    private static int DonQuixote_CurrentRound(Creature DonQuixote_owner)
    {
        return DonQuixote_owner?.CombatState?.RoundNumber ?? 0;
    }
}
