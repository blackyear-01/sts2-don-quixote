using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using STS2RitsuLib.Scaffolding.Content;

namespace DonQuixote.Powers;

/// <summary>
/// 硬血 X：资源型状态，打出需要消耗硬血的卡时扣除。
/// </summary>
public sealed class DonQuixotePowerHardBlood : ModPowerTemplate
{
    public override PowerType Type => PowerType.None;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/hard_blood.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/hard_blood_big.png";
}

/// <summary>
/// 血铠 X：为下一回合保留至多 X 点护甲，回合结束时层数 -1。
/// </summary>
public sealed class DonQuixotePowerBloodArmor : ModPowerTemplate
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/blood_armor.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/blood_armor_big.png";

    /// <summary>
    /// 有血铠时护甲不随回合开始清空。
    /// </summary>
    public override bool ShouldClearBlock(Creature DonQuixote_creature)
    {
        return !ReferenceEquals(DonQuixote_creature, Owner) || Amount <= 0;
    }

    public override async Task BeforeSideTurnEnd(
        PlayerChoiceContext DonQuixote_choiceContext,
        CombatSide DonQuixote_side,
        IEnumerable<Creature> DonQuixote_participants)
    {
        if (DonQuixote_side != CombatSide.Enemy || Owner == null || Owner.IsDead)
        {
            return;
        }

        int DonQuixote_keep = Amount;
        if (DonQuixote_keep <= 0)
        {
            return;
        }

        int DonQuixote_block = Owner.Block;
        if (DonQuixote_block > DonQuixote_keep)
        {
            await CreatureCmd.LoseBlock(
                DonQuixote_choiceContext, Owner, DonQuixote_block - DonQuixote_keep, Owner);
        }

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] blood armor enemy turn end: block_before=" + DonQuixote_block
            + " kept_up_to=" + DonQuixote_keep + " block_after=" + Owner.Block, 0);

        // 「加强防御」升级版：血铠不再减少。
        if (DonQuixotePowerReinforcedDefense.DonQuixote_KeepsBloodArmor(Owner))
        {
            return;
        }

        if (Amount <= 1)
        {
            await PowerCmd.Remove(this);
        }
        else
        {
            await PowerCmd.Decrement(this);
        }
    }
}

/// <summary>
/// 血编的荆棘 X：受到攻击时，对攻击者施加 5X 级流血强度并触发 X 次流血，然后失去 1 层。
/// </summary>
public sealed class DonQuixotePowerBloodThorns : ModPowerTemplate
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/blood_thorns.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/blood_thorns_big.png";

    public override async Task AfterDamageReceived(
        PlayerChoiceContext DonQuixote_choiceContext,
        Creature DonQuixote_target,
        DamageResult DonQuixote_result,
        ValueProp DonQuixote_props,
        Creature DonQuixote_dealer,
        CardModel DonQuixote_cardSource)
    {
        if (Owner == null || !ReferenceEquals(DonQuixote_target, Owner) || DonQuixote_result == null)
        {
            return;
        }

        if (DonQuixote_result == null || DonQuixote_dealer == null
            || ReferenceEquals(DonQuixote_dealer, Owner) || Amount <= 0)
        {
            return;
        }

        // 文案：受到攻击时，对攻击者施加 5X 级流血强度并触发 X 次流血。
        int DonQuixote_stacks = Amount;
        int DonQuixote_strength = DonQuixote_stacks * 5;
        await DonQuixoteBloodMagic.DonQuixote_ApplyBleed(
            DonQuixote_choiceContext, DonQuixote_dealer, Owner, null, DonQuixote_strength, 0);

        for (int DonQuixote_i = 0; DonQuixote_i < DonQuixote_stacks && !DonQuixote_dealer.IsDead; DonQuixote_i++)
        {
            await DonQuixoteBloodMagic.DonQuixote_TriggerBleed(
                DonQuixote_choiceContext, DonQuixote_dealer, false);
        }

        if (Amount <= 1)
        {
            await PowerCmd.Remove(this);
        }
        else
        {
            await PowerCmd.Decrement(this);
        }
    }
}

/// <summary>
/// 正在凝固的血 X：使目标 X 回合无法行动。
/// </summary>
public sealed class DonQuixotePowerClottingBlood : ModPowerTemplate
{
    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/clotting_blood.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/clotting_blood_big.png";

    /// <summary>
    /// 原版「戏剧性刺穿」特效，用作血刺贯穿的视觉表现。
    /// </summary>
    private const string DonQuixote_ClotVfx = "vfx/vfx_dramatic_stab";

    public override async Task BeforeSideTurnStart(
        PlayerChoiceContext DonQuixote_choiceContext,
        CombatSide DonQuixote_side,
        IReadOnlyList<Creature> DonQuixote_participants,
        ICombatState DonQuixote_combatState)
    {
        if (DonQuixote_side != CombatSide.Enemy || Owner == null || Owner.IsDead || Amount <= 0)
        {
            return;
        }

        if (DonQuixote_participants == null
            || !DonQuixote_participants.Any(DonQuixote_creature => ReferenceEquals(DonQuixote_creature, Owner)))
        {
            return;
        }

        try
        {
            // 血刺贯穿的视觉效果：戏剧性刺穿特效落在被凝固的目标身上。
            VfxCmd.PlayOnCreature(Owner, DonQuixote_ClotVfx);
        }
        catch (Exception DonQuixote_vfxError)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] clotting blood vfx failed: " + DonQuixote_vfxError.Message, 0);
        }

        try
        {
            await CreatureCmd.Stun(Owner, null);
        }
        catch (Exception DonQuixote_error)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] clotting blood stun failed: " + DonQuixote_error.Message, 0);
        }

        if (Amount <= 1)
        {
            await PowerCmd.Remove(this);
        }
        else
        {
            await PowerCmd.Decrement(this);
        }
    }
}

/// <summary>
/// 责任感：造成的伤害 +20%，受到的伤害 +20%。
/// </summary>
public sealed class DonQuixotePowerResponsibility : ModPowerTemplate
{
    public const decimal DonQuixote_DamageBonus = 1.2m;

    /// <summary>
    /// 责任感上限 1 层：噩梦的拉曼却领的翻倍、重复施加都不得超过。
    /// </summary>
    public const int DonQuixote_MaxAmount = 1;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/responsibility.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/responsibility_big.png";

    /// <summary>
    /// 上限 1：任何来源（含噩梦的拉曼却领回合开始的翻倍）都不允许把它叠到 2。
    /// 只拦「加」，减法（降层 / 移除）原样放过。
    /// </summary>
    public override bool TryModifyPowerAmountReceived(
        PowerModel DonQuixote_canonicalPower,
        Creature DonQuixote_target,
        decimal DonQuixote_amount,
        Creature? DonQuixote_applier,
        out decimal DonQuixote_modifiedAmount)
    {
        DonQuixote_modifiedAmount = DonQuixote_amount;

        if (DonQuixote_amount <= 0m || DonQuixote_canonicalPower is not DonQuixotePowerResponsibility)
        {
            return false;
        }

        decimal DonQuixote_room = DonQuixote_MaxAmount - Amount;
        if (DonQuixote_room < 0m)
        {
            DonQuixote_room = 0m;
        }

        if (DonQuixote_amount <= DonQuixote_room)
        {
            return false;
        }

        DonQuixote_modifiedAmount = DonQuixote_room;
        return true;
    }

    public override decimal ModifyDamageMultiplicative(
        Creature DonQuixote_target,
        decimal DonQuixote_amount,
        ValueProp DonQuixote_props,
        Creature DonQuixote_dealer,
        CardModel DonQuixote_cardSource,
        CardPlay DonQuixote_cardPlay)
    {
        if (Owner == null)
        {
            return 1m;
        }

        // 只让第一个实例生效：上限 1 层的状态在被反复施加时可能留下多个实例，
        // 每个都乘一次 1.2 会变成 1.44 / 1.728。
        if (!ReferenceEquals(DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerResponsibility>(Owner), this))
        {
            return 1m;
        }

        if (DonQuixote_dealer != null && ReferenceEquals(DonQuixote_dealer, Owner))
        {
            return DonQuixote_DamageBonus;
        }

        if (DonQuixote_target != null && ReferenceEquals(DonQuixote_target, Owner))
        {
            return DonQuixote_DamageBonus;
        }

        return 1m;
    }
}

/// <summary>
/// 眷属：每使用 1 张卡增加自身 5 级流血、堂吉诃德获得 5 点血宴。
/// </summary>
public sealed class DonQuixotePowerFollower : ModPowerTemplate
{
    /// <summary>
    /// 每打出一张卡给眷属自身增加的流血强度（层数不变）。
    /// </summary>
    public const int DonQuixote_BleedPerCard = 5;

    public const int DonQuixote_FeastPerCard = 5;

    /// <summary>
    /// 眷属上限 1 层：噩梦的拉曼却领的翻倍、重复施加都不得超过。
    /// </summary>
    public const int DonQuixote_MaxAmount = 1;

    /// <summary>
    /// 上一次已经结算过的「打出」：同一个 CardPlay 被重复派发时只算一次。
    /// 真正的跨实例去重在 <see cref="DonQuixoteCardPlayLedger"/>（状态可能残留多个实例，
    /// 每个实例都会收到同一个 CardPlay）。
    /// </summary>
    private CardPlay DonQuixote_LastCountedPlay;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/follower.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/follower_big.png";

    /// <summary>
    /// 上限 1：任何来源（含噩梦的拉曼却领回合开始的翻倍）都不允许把它叠到 2。
    /// 只拦「加」，减法（降层 / 移除）原样放过。
    /// </summary>
    public override bool TryModifyPowerAmountReceived(
        PowerModel DonQuixote_canonicalPower,
        Creature DonQuixote_target,
        decimal DonQuixote_amount,
        Creature? DonQuixote_applier,
        out decimal DonQuixote_modifiedAmount)
    {
        DonQuixote_modifiedAmount = DonQuixote_amount;

        if (DonQuixote_amount <= 0m || DonQuixote_canonicalPower is not DonQuixotePowerFollower)
        {
            return false;
        }

        decimal DonQuixote_room = DonQuixote_MaxAmount - Amount;
        if (DonQuixote_room < 0m)
        {
            DonQuixote_room = 0m;
        }

        if (DonQuixote_amount <= DonQuixote_room)
        {
            return false;
        }

        DonQuixote_modifiedAmount = DonQuixote_room;
        return true;
    }

    /// <summary>
    /// 上限 1 层时，被截断成 0 层的重复施加仍然会新建一个空实例；
    /// 空实例会在每次打牌时再结算一遍（一张牌 +10 / +15 流血），这里直接清掉。
    /// </summary>
    public override async Task AfterApplied(Creature DonQuixote_applier, CardModel DonQuixote_cardSource)
    {
        if (Owner == null || Owner.IsDead || Amount > 0)
        {
            return;
        }

        try
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] follower: removing empty instance (already at max)", 0);
            await PowerCmd.Remove(this);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] follower: empty instance removal failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext DonQuixote_choiceContext, CardPlay DonQuixote_cardPlay)
    {
        if (Owner == null || Owner.IsDead || DonQuixote_cardPlay?.Player == null
            || Owner.Player == null || !ReferenceEquals(DonQuixote_cardPlay.Player, Owner.Player))
        {
            return;
        }

        // 「不灭」牌的「消耗→自动打出」是同一次使用的第二段，不再算一次「使用卡牌」；
        // 否则打出一张不灭牌就会变成 +10 流血。
        if (DonQuixote.Enchantments.DonQuixoteIndestructibleState.DonQuixote_AutoPlaying)
        {
            return;
        }

        // 同一次「打出」只结算一次：状态可能残留多个实例（上限 1 层时被截断成 0 层的实例
        // 也会挂在身上），每个实例都会收到同一个 CardPlay，从而变成 +10 / +15 流血。
        if (ReferenceEquals(DonQuixote_cardPlay, DonQuixote_LastCountedPlay))
        {
            return;
        }

        DonQuixote_LastCountedPlay = DonQuixote_cardPlay;

        if (!DonQuixoteCardPlayLedger.DonQuixote_TryMark(DonQuixote_cardPlay))
        {
            return;
        }

        // 只有「技能牌」才算：攻击 / 能力 / 状态 / 诅咒都不给流血与血宴。
        if (DonQuixote_cardPlay.Card?.Type != CardType.Skill)
        {
            return;
        }

        int DonQuixote_instances = 0;
        foreach (PowerModel DonQuixote_power in Owner.Powers)
        {
            if (DonQuixote_power is DonQuixotePowerFollower)
            {
                DonQuixote_instances++;
            }
        }

        if (DonQuixote_instances > 1)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] follower has " + DonQuixote_instances
                + " instances on one creature (only one settles)", 0);
        }

        // 施加的是「流血强度」，层数不动：眷属越打越「血债缠身」。
        await DonQuixoteBloodMagic.DonQuixote_ApplyBleed(
            DonQuixote_choiceContext,
            Owner,
            Applier ?? Owner,
            DonQuixote_cardPlay.Card,
            DonQuixote_BleedPerCard,
            0);

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] follower: +" + DonQuixote_BleedPerCard + " bleed for "
            + (DonQuixote_cardPlay.Card?.Id.Entry ?? "-")
            + " -> strength " + DonQuixoteBloodMagic.DonQuixote_BleedStrength(Owner)
            + " instances=" + DonQuixote_instances, 0);

        // 血宴给「施加眷属的人」（谁转化的谁拿），取不到才回退到场上那名堂吉诃德。
        Creature DonQuixote_receiver = Applier
            ?? DonQuixoteBloodMagic.DonQuixote_PlayerCreature(Owner);
        if (DonQuixote_receiver != null && !DonQuixote_receiver.IsDead)
        {
            await DonQuixoteBloodMagic.DonQuixote_GainBloodFeast(
                DonQuixote_choiceContext, DonQuixote_receiver, DonQuixote_FeastPerCard, null);
        }
    }

    public override async Task AfterDamageGiven(
        PlayerChoiceContext DonQuixote_choiceContext,
        Creature DonQuixote_dealer,
        DamageResult DonQuixote_result,
        ValueProp DonQuixote_props,
        Creature DonQuixote_target,
        CardModel DonQuixote_cardSource)
    {
        if (Owner == null || Owner.IsDead || DonQuixote_dealer == null
            || !ReferenceEquals(DonQuixote_dealer, Owner) || DonQuixote_result == null)
        {
            return;
        }

        decimal DonQuixote_heal = DonQuixoteBloodMagic.DonQuixote_CeilPercent(DonQuixote_result.TotalDamage, 0.10m);
        if (DonQuixote_heal > 0m)
        {
            await CreatureCmd.Heal(Owner, DonQuixote_heal, true);
        }
    }
}

/// <summary>
/// 血袋：造成伤害时回复伤害量 5% 的生命；堂吉诃德血宴不足时可以用生命代替。
/// </summary>
public sealed class DonQuixotePowerBloodBag : ModPowerTemplate
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/blood_bag.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/blood_bag_big.png";

    public override async Task AfterDamageGiven(
        PlayerChoiceContext DonQuixote_choiceContext,
        Creature DonQuixote_dealer,
        DamageResult DonQuixote_result,
        ValueProp DonQuixote_props,
        Creature DonQuixote_target,
        CardModel DonQuixote_cardSource)
    {
        if (Owner == null || Owner.IsDead || DonQuixote_dealer == null
            || !ReferenceEquals(DonQuixote_dealer, Owner) || DonQuixote_result == null)
        {
            return;
        }

        decimal DonQuixote_heal = DonQuixoteBloodMagic.DonQuixote_CeilPercent(DonQuixote_result.TotalDamage, 0.05m);
        if (DonQuixote_heal > 0m)
        {
            await CreatureCmd.Heal(Owner, DonQuixote_heal, true);
        }
    }
}

/// <summary>
/// 消耗血宴总数：记录本场战斗里「血宴 X」与「消耗至多 X 点血宴」累计支付的数值。
/// </summary>
public sealed class DonQuixotePowerFeastTotal : ModPowerTemplate
{
    public override PowerType Type => PowerType.None;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    public override string CustomIconPath => "res://DonQuixote/images/powers/feast_total.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/feast_total_big.png";

    /// <summary>
    /// 每 1 点让「施加流血」的卡最终伤害 +1%（无上限）。
    /// </summary>
    public override decimal ModifyDamageMultiplicative(
        Creature DonQuixote_target,
        decimal DonQuixote_amount,
        ValueProp DonQuixote_props,
        Creature DonQuixote_dealer,
        CardModel DonQuixote_cardSource,
        CardPlay DonQuixote_cardPlay)
    {
        if (!ReferenceEquals(DonQuixote_dealer, Owner) || DonQuixote_cardSource == null)
        {
            return 1m;
        }

        if (!DonQuixote_cardSource.DynamicVars.ContainsKey("Bleed")
            && !DonQuixote_cardSource.DynamicVars.ContainsKey("BleedStrength")
            && !DonQuixote_cardSource.DynamicVars.ContainsKey("BleedLayers")
            && !DonQuixote_cardSource.DynamicVars.ContainsKey("BleedTimes"))
        {
            return 1m;
        }

        int DonQuixote_total = Amount;
        return 1m + (DonQuixote_total * 0.01m);
    }
}
