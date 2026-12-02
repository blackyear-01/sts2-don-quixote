using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace DonQuixote;

/// <summary>
/// 单回合血宴获取限制：记录每个角色本回合已经拿到了多少血宴，回合号变了就清零。
/// 只存在于战斗内，不需要进存档；用弱表挂着，避免战斗结束后角色对象被这里拽住。
/// </summary>
internal static class DonQuixoteFeastTurnLimit
{
    private sealed class DonQuixote_Counter
    {
        public int DonQuixote_Round;

        public int DonQuixote_Gained;
    }

    private static readonly ConditionalWeakTable<Creature, DonQuixote_Counter> DonQuixote_Counters =
        new ConditionalWeakTable<Creature, DonQuixote_Counter>();

    /// <summary>
    /// 按「本回合还能拿多少」裁一次获得量；额度用完时返回 0。
    /// </summary>
    public static int DonQuixote_Allow(Creature DonQuixote_creature, int DonQuixote_amount)
    {
        if (DonQuixote_creature == null || DonQuixote_amount <= 0)
        {
            return DonQuixote_amount;
        }

        int DonQuixote_limit = DonQuixoteSettingsPage.DonQuixote_FeastTurnLimit;
        int DonQuixote_round = DonQuixote_creature.CombatState?.RoundNumber ?? 0;

        DonQuixote_Counter DonQuixote_counter = DonQuixote_Counters.GetOrCreateValue(DonQuixote_creature);
        if (DonQuixote_counter.DonQuixote_Round != DonQuixote_round)
        {
            DonQuixote_counter.DonQuixote_Round = DonQuixote_round;
            DonQuixote_counter.DonQuixote_Gained = 0;
        }

        int DonQuixote_room = DonQuixote_limit - DonQuixote_counter.DonQuixote_Gained;
        if (DonQuixote_room <= 0)
        {
            return 0;
        }

        if (DonQuixote_amount > DonQuixote_room)
        {
            DonQuixote_amount = DonQuixote_room;
        }

        DonQuixote_counter.DonQuixote_Gained += DonQuixote_amount;
        return DonQuixote_amount;
    }
}
