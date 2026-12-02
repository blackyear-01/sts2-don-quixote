using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.ValueProps;

namespace DonQuixote;

/// <summary>
/// 摇曳【血魔】的护盾结算。
///
/// 默认：我方回合结束时给「裸值」护盾（不经过敏捷 / 脆弱 / 任何附魔），获得时不额外给盾。
/// 开启「摇曳【血魔】视为特殊防御」后：走正常护盾管线（敏捷、脆弱、防御类附魔都参与），
/// 获得时立刻给等量护盾，并且每回合的护盾改在我方回合开始时给。
/// </summary>
internal static class DonQuixoteWaveringDefense
{
    private sealed class DonQuixote_Stamp
    {
        public int DonQuixote_Round;
    }

    /// <summary>
    /// 每个角色「本回合的回合开始护盾已经给过」的回合号。
    /// 舞台卡（幸福笑容 / 噩梦）会在回合开始补摇曳，和摇曳自身的回合开始结算可能撞在一起，
    /// 用这份标记保证一回合只按当前层数给一次。
    /// </summary>
    private static readonly ConditionalWeakTable<Creature, DonQuixote_Stamp> DonQuixote_TurnStartGrants =
        new ConditionalWeakTable<Creature, DonQuixote_Stamp>();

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

        int DonQuixote_round = DonQuixote_CurrentRound(DonQuixote_owner);
        if (DonQuixote_round > 0)
        {
            if (DonQuixote_AlreadyGranted(DonQuixote_owner, DonQuixote_round))
            {
                return;
            }

            DonQuixote_TurnStartGrants.GetOrCreateValue(DonQuixote_owner).DonQuixote_Round = DonQuixote_round;
        }

        int DonQuixote_amount = DonQuixoteBloodMagic.DonQuixote_AmountOf<Powers.DonQuixotePowerWavering>(DonQuixote_owner);
        await DonQuixote_GrantBlock(DonQuixote_owner, DonQuixote_amount);
    }

    /// <summary>
    /// 给一次摇曳护盾。<paramref name="DonQuixote_turnStart"/> 为 true 时同时登记回合号，
    /// 让同一回合的另一处回合开始结算直接跳过。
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
                DonQuixote_TurnStartGrants.GetOrCreateValue(DonQuixote_owner).DonQuixote_Round = DonQuixote_round;
            }
        }

        if (!DonQuixoteSettingsPage.DonQuixote_WaveringAsDefense)
        {
            // 默认：裸值结算，不经过敏捷、脆弱或任何其它修正。
            DonQuixoteBloodMagic.DonQuixote_RawBlockGain = true;
            try
            {
                await CreatureCmd.GainBlock(DonQuixote_owner, DonQuixote_amount, ValueProp.Move, null, false);
            }
            finally
            {
                DonQuixoteBloodMagic.DonQuixote_RawBlockGain = false;
            }

            return;
        }

        // 视为特殊防御：走正常护盾管线，敏捷 / 脆弱 / 防御类附魔都会参与。
        await CreatureCmd.GainBlock(DonQuixote_owner, DonQuixote_amount, ValueProp.Move, null, false);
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
