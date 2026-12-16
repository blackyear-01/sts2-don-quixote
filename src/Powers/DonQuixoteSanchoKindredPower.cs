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
/// 二代眷属-桑丘（效果版本，与同名遗物 <c>DonQuixoteSanchoFollower</c> 各自独立，遗物保持原样）。
///
/// 只在桑丘联动（工坊 3764112372 的角色与堂吉诃德同队开战）时由
/// <see cref="DonQuixoteCrossover"/> 施加，玩家无法自己获得。
///
/// 效果：每使用 1 张卡自身 +2 级流血、堂吉诃德 +5 点血宴；造成伤害时回复伤害量 10% 的生命；
/// 回合开始时给自身与堂吉诃德各 2 层摇曳【血魔】；施加时附带 10 层梦想（桑丘模组的
/// <c>DonquixoteDreamPower</c>，靠反射施加，对方没装就跳过）。
///
/// 视为特殊眷属：占用一点场上眷属单位总数（见 <see cref="DonQuixoteBloodMagic.DonQuixote_Followers"/>）。
/// 图标复用「责任感」（资源\效果\责任感-小图标 / 特写大图）。
/// </summary>
public sealed class DonQuixotePowerSanchoKindred : ModPowerTemplate
{
    /// <summary>
    /// 每打出一张卡给自身增加的流血强度（层数不变）。
    /// </summary>
    public const int DonQuixote_BleedPerCard = 2;

    /// <summary>
    /// 每打出一张卡给堂吉诃德的血宴。
    /// </summary>
    public const int DonQuixote_FeastPerCard = 5;

    /// <summary>
    /// 回合开始时给自己和堂吉诃德的摇曳【血魔】层数。
    /// </summary>
    public const int DonQuixote_WaveringPerTurn = 2;

    /// <summary>
    /// 施加时附带的梦想层数（桑丘模组的效果，10 层 = 每张卡多打出一次）。
    /// </summary>
    public const int DonQuixote_DreamLayers = 10;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/responsibility.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/responsibility_big.png";

    /// <summary>
    /// 战斗开始被施加时顺手挂上 10 层梦想（只在首次添加时走这里，叠加不会重复给）。
    /// </summary>
    public override async Task AfterApplied(Creature DonQuixote_applier, CardModel DonQuixote_cardSource)
    {
        if (Owner == null || Owner.IsDead)
        {
            return;
        }

        // 梦想是桑丘模组的 Power，由联动层反射施加；对方没装或没加载就静默跳过。
        await DonQuixoteCrossover.DonQuixote_ApplyDream(Owner, DonQuixote_DreamLayers, this);
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext DonQuixote_choiceContext, CardPlay DonQuixote_cardPlay)
    {
        if (Owner == null || Owner.IsDead || DonQuixote_cardPlay?.Player == null
            || Owner.Player == null || !ReferenceEquals(DonQuixote_cardPlay.Player, Owner.Player))
        {
            return;
        }

        // 「不灭」牌的「消耗→自动打出」是同一次使用的第二段，不再算一次「使用卡牌」。
        if (DonQuixote.Enchantments.DonQuixoteIndestructibleState.DonQuixote_AutoPlaying)
        {
            return;
        }

        // 同一次「打出」只结算一次（钩子被多个状态实例重复派发时不会变成 +4）。
        if (!DonQuixoteCardPlayLedger.DonQuixote_TryMark(DonQuixote_cardPlay))
        {
            return;
        }

        // 只有「技能牌」才算：攻击 / 能力 / 状态 / 诅咒都不给流血与血宴。
        if (DonQuixote_cardPlay.Card?.Type != CardType.Skill)
        {
            return;
        }

        // 自身 +2 级流血（只加强度，层数交给流血系统按规则补）。
        await DonQuixoteBloodMagic.DonQuixote_ApplyBleed(
            DonQuixote_choiceContext,
            Owner,
            Applier ?? Owner,
            DonQuixote_cardPlay.Card,
            DonQuixote_BleedPerCard,
            0);

        // 血宴按描述固定给场上的堂吉诃德（不是给施加者）。
        Creature DonQuixote_receiver = DonQuixoteBloodMagic.DonQuixote_PlayerCreature(Owner)
            ?? Applier;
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

    /// <summary>
    /// 回合开始：给自身与堂吉诃德各 2 层摇曳【血魔】。
    ///
    /// 用非 Late 的 <c>AfterSideTurnStart</c>：和两张舞台卡补摇曳的时机一致，
    /// 保证摇曳自己的 <c>AfterSideTurnStartLate</c> 减半发生在这之后。
    /// </summary>
    public override async Task AfterSideTurnStart(
        CombatSide DonQuixote_side,
        IReadOnlyList<Creature> DonQuixote_participants,
        ICombatState DonQuixote_combatState)
    {
        if (DonQuixote_side != CombatSide.Player || Owner == null || Owner.IsDead)
        {
            return;
        }

        // 额外回合时其它玩家可能不在参与者里，此时不结算。
        if (DonQuixote_participants == null || !DonQuixote_participants.Contains(Owner))
        {
            return;
        }

        ThrowingPlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

        await DonQuixoteBloodMagic.DonQuixote_GainWavering(
            DonQuixote_ctx, Owner, DonQuixote_WaveringPerTurn, null);

        Creature DonQuixote_donQuixote = DonQuixoteBloodMagic.DonQuixote_PlayerCreature(Owner);
        if (DonQuixote_donQuixote != null && !DonQuixote_donQuixote.IsDead
            && !ReferenceEquals(DonQuixote_donQuixote, Owner))
        {
            await DonQuixoteBloodMagic.DonQuixote_GainWavering(
                DonQuixote_ctx, DonQuixote_donQuixote, DonQuixote_WaveringPerTurn, null);
        }
    }
}
