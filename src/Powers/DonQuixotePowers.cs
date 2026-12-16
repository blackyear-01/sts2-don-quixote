using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.ValueProps;
using STS2RitsuLib.Combat.Ui.ExtraCornerAmountLabels;
using STS2RitsuLib.Scaffolding.Content;

namespace DonQuixote.Powers;

/// <summary>
/// 血宴：触发流血时获得的资源，血宴不足 X 的卡无法打出。
/// </summary>
public sealed class DonQuixotePowerBloodFeast : ModPowerTemplate
{
    public override PowerType Type => PowerType.None;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    public override string CustomIconPath => "res://DonQuixote/images/powers/blood_feast.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/blood_feast_big.png";
}

/// <summary>
/// 堕落值：上限 100，每 10 点使消耗血宴的卡伤害 +5%。
/// </summary>
public sealed class DonQuixotePowerCorruption : ModPowerTemplate
{
    public override PowerType Type => PowerType.None;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    public override string CustomIconPath => "res://DonQuixote/images/powers/corruption.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/corruption_big.png";

    /// <summary>
    /// 抽到可腐化的卡时，若堕落值已达阈值就替换成腐化版本。
    /// </summary>
    public override Task AfterCardDrawn(PlayerChoiceContext choiceContext, CardModel card, bool fromHandDraw)
    {
        return DonQuixoteCorruption.DonQuixote_TryCorruptOnDraw(choiceContext, this, card);
    }

    /// <summary>
    /// 堕落值的双向增伤：非「骑士」词条的卡：每 10 点堕落值，最终伤害 +5%。
    /// </summary>
    public override decimal ModifyDamageMultiplicative(
        Creature DonQuixote_target,
        decimal DonQuixote_amount,
        ValueProp DonQuixote_props,
        Creature DonQuixote_dealer,
        CardModel DonQuixote_cardSource,
        CardPlay DonQuixote_cardPlay)
    {
        if (Owner == null
            || DonQuixote_dealer == null
            || !ReferenceEquals(DonQuixote_dealer, Owner)
            || DonQuixote_cardSource == null)
        {
            return 1m;
        }

        int DonQuixote_amountNow = Amount > 0 ? (int)Amount : 0;
        if (DonQuixote_amountNow > DonQuixoteBloodMagic.DonQuixote_CorruptionMax)
        {
            DonQuixote_amountNow = DonQuixoteBloodMagic.DonQuixote_CorruptionMax;
        }

        int DonQuixote_knightSteps =
            (DonQuixoteBloodMagic.DonQuixote_CorruptionMax - DonQuixote_amountNow) / 10;
        int DonQuixote_plainSteps = DonQuixote_amountNow / 10;

        int DonQuixote_steps;
        if (DonQuixote_cardSource is Cards.DonQuixoteBloodFeastLance)
        {
            // 「饱食鲜血的长枪」是长枪的血魔形态：骑士侧与非骑士侧的增伤同时生效 （骑士牌按「离 100 的差额」算。
            DonQuixote_steps = DonQuixote_knightSteps + DonQuixote_plainSteps;
        }
        else
        {
            DonQuixote_steps = DonQuixoteKeywords.DonQuixote_IsKnightCard(DonQuixote_cardSource)
                ? DonQuixote_knightSteps
                : DonQuixote_plainSteps;
        }

        if (DonQuixote_steps <= 0)
        {
            return 1m;
        }

        return 1m + (DonQuixoteBloodMagic.DonQuixote_CorruptionDamageStep * DonQuixote_steps);
    }

    /// <summary>
    /// 堕落值一变高，手牌里已满足条件的牌立刻转化，不需要打出。
    /// </summary>
    public override async Task AfterPowerAmountChanged(
        PlayerChoiceContext choiceContext,
        PowerModel power,
        decimal amount,
        Creature applier,
        CardModel cardSource)
    {
        if (!ReferenceEquals(power, this) || Owner == null || Owner.Player == null)
        {
            return;
        }

        await DonQuixoteCorruption.DonQuixote_TryCorruptHand(choiceContext, this, Owner.Player);
    }
}

/// <summary>
/// 复还的血之冲动：上限 10。
/// </summary>
public sealed class DonQuixotePowerBloodImpulse : ModPowerTemplate
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    public override string CustomIconPath => "res://DonQuixote/images/powers/blood_impulse.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/blood_impulse_big.png";
}

/// <summary>
/// 摇曳[血魔]：回合结束时获得等量护盾，下回合开始失去一半层数（向上取整）。
/// 开启「摇曳【血魔】视为特殊防御」后改为：获得时立刻给等量护盾（吃敏捷与防御附魔），
/// 并且护盾在我方回合开始时结算。
/// </summary>
public sealed class DonQuixotePowerWavering : ModPowerTemplate
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/wavering.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/wavering_big.png";

    /// <summary>
    /// 开启「视为特殊防御」时，状态说明换成另一套文案。
    /// </summary>
    public override LocString Description
    {
        get
        {
            if (!DonQuixoteSettingsPage.DonQuixote_WaveringAsDefense)
            {
                return base.Description;
            }

            return LocString.GetIfExists("powers", Id.Entry + ".description_defense") ?? base.Description;
        }
    }

    public override async Task BeforeSideTurnEnd(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Player || Owner == null || Owner.IsDead)
        {
            return;
        }

        // 「视为特殊防御」后护盾改到我方回合开始结算，回合结束不再给。
        if (DonQuixoteSettingsPage.DonQuixote_WaveringAsDefense)
        {
            return;
        }

        int DonQuixote_block = Amount;
        if (DonQuixote_block <= 0)
        {
            return;
        }

        await DonQuixoteWaveringDefense.DonQuixote_GrantBlock(Owner, DonQuixote_block);
    }

    // 联机安全：会改层数的回合开始效果必须走 AfterSideTurnStart 系列。
    //
    // 这里用 Late（同一钩子的第二趟）：幸福笑容 / 噩梦的拉曼却领是在 AfterSideTurnStart 里补摇曳，
    // 放 Late 才能保证「舞台先把层数加上去 → 摇曳再按（可能不变的）层数给盾」。
    // 舞台持续期间 DonQuixote_KeepsWavering 为真，摇曳整段不减，护盾按全层数发放。
    public override async Task AfterSideTurnStartLate(
        CombatSide side,
        IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (side != CombatSide.Player || Owner == null || Owner.IsDead)
        {
            return;
        }

        if (participants == null || !participants.Contains(Owner))
        {
            return;
        }

        int DonQuixote_before = Amount;
        if (DonQuixote_before <= 0)
        {
            return;
        }

        bool DonQuixote_halve = true;

        // 「加强防御」：摇曳持续多 1 回合后减半。
        if (DonQuixoteBloodMagic.DonQuixote_AmountOf<DonQuixotePowerReinforcedDefense>(Owner) > 0)
        {
            int DonQuixote_round = combatState?.RoundNumber ?? 0;
            if (DonQuixote_round % 2 == 0)
            {
                DonQuixote_halve = false;
            }
        }

        // 「幸福笑容如鲜花般绽放之地 / 噩梦的拉曼却领」持续期间：摇曳不会在回合开始时消失。
        if (DonQuixoteStageRules.DonQuixote_KeepsWavering(Owner))
        {
            DonQuixote_halve = false;
        }

        if (DonQuixote_halve)
        {
            // 向上取整的是保留的那一半：7 层保留 4 层（失去 3），5 层保留 3 层（失去 2）。
            int DonQuixote_kept = DonQuixoteBloodMagic.DonQuixote_CeilHalf(DonQuixote_before);
            if (DonQuixote_kept >= DonQuixote_before)
            {
                DonQuixote_kept = 0;
            }

            int DonQuixote_loss = DonQuixote_before - DonQuixote_kept;
            await PowerCmd.ModifyAmount(new ThrowingPlayerChoiceContext(), this, -DonQuixote_loss, Owner, null, false);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] wavering turn start layers " + DonQuixote_before
                + " -> kept " + DonQuixote_kept
                + " -> lost " + DonQuixote_loss,
                0);
        }

        // 「视为特殊防御」：减半之后再按剩余层数给护盾（此时护盾已被清空，给完能吃到敌方回合）。
        await DonQuixoteWaveringDefense.DonQuixote_GrantTurnStartBlock(Owner);
    }
}

/// <summary>
/// 流血 X/Y：敌方按头顶的意图行动时受到 X 点伤害——攻击意图每段触发一次，其它意图每次行动触发一次。
/// </summary>
public sealed class DonQuixotePowerBleed : ModPowerTemplate, IPowerExtraIconAmountLabelsProvider
{
    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/bleed.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/bleed_big.png";

    /// <summary>
    /// 图标右侧的主数字显示剩余层数，左侧的角标显示流血强度。
    /// </summary>
    public override int DisplayAmount => DonQuixoteBloodMagic.DonQuixote_BleedLayers(Owner);

    /// <summary>
    /// 层数是存在另一个 power 上的。
    /// </summary>
    public void DonQuixote_RefreshAmountDisplay()
    {
        InvokeDisplayAmountChanged();
    }

    public IReadOnlyList<ExtraIconAmountLabelSlot> GetPowerExtraIconAmountLabelSlots()
    {
        if (Amount <= 0)
        {
            return Array.Empty<ExtraIconAmountLabelSlot>();
        }

        return new[]
        {
            new ExtraIconAmountLabelSlot(
                Amount.ToString(),
                ExtraIconAmountLabelCorner.TopLeft,
                default,
                new Godot.Color(0.93f, 0.55f, 0.58f),
                new Godot.Color(0.12f, 0.05f, 0.05f)),
        };
    }

    public override Task BeforeSideTurnStart(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (side == CombatSide.Enemy && choiceContext != null)
        {
            DonQuixoteBloodMagic.DonQuixote_LastContext = choiceContext;
        }

        return Task.CompletedTask;
    }

    public override async Task BeforeDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        decimal amount,
        ValueProp props,
        Creature dealer,
        CardModel cardSource)
    {
        if (Owner == null || Owner.IsDead || dealer == null || target == null)
        {
            return;
        }

        // 玩家身上的流血只由「打出 / 消耗卡牌」触发。
        if (Owner.Player != null)
        {
            return;
        }

        if (!ReferenceEquals(dealer, Owner) || ReferenceEquals(target, Owner))
        {
            return;
        }

        // 只认「怪物自己行动时的攻击段」：ValueProp.Move 才是攻击伤害（尖刺 / 反伤 / 中毒这类是 Unpowered / Unblockable）。
        if (!props.HasFlag(ValueProp.Move))
        {
            return;
        }

        if (Owner.Monster == null || !Owner.Monster.IsPerformingMove)
        {
            return;
        }

        // 眩晕 / 睡眠只是「跳过回合」，不算行动。
        if (DonQuixote_CurrentMoveInert)
        {
            return;
        }

        // 多段攻击按「段」结算：每一段都触发一次流血，并且各扣 1 层（层数扣完就自然停下）。
        // 同一次伤害结算打中多个玩家（多人联机）只算一段，不会因为人数变多而多触发。
        if (DonQuixote_LastBleedBatch == DonQuixote_DamageBatch)
        {
            return;
        }

        // 意图上写了多少段就最多触发多少次：怪物把一次攻击拆成对每个玩家单独结算时也不会翻倍。
        if (DonQuixote_CurrentMoveAttackHits > 0
            && DonQuixote_MoveTriggerCount >= DonQuixote_CurrentMoveAttackHits)
        {
            return;
        }

        DonQuixote_LastBleedBatch = DonQuixote_DamageBatch;
        DonQuixote_MoveTriggerCount++;

        // 攻击段也算「这次行动结算过」，这样行动结束的兜底不会再补一次。
        DonQuixote_MarkActionSettled(Owner);

        await DonQuixoteBloodMagic.DonQuixote_TriggerBleed(choiceContext, Owner, true);
    }

    /// <summary>
    /// 最近一张由流血玩家打出的牌，用于「打出并消耗」只结算一次。
    /// </summary>
    private static CardModel DonQuixote_LastPlayedCard;

    /// <summary>
    /// 敌方行动序号：每次 MonsterModel.PerformMove 开始时 +1（见 DonQuixoteEnemyMovePrefixPatch）。
    /// </summary>
    internal static long DonQuixote_MoveSerial;

    /// <summary>
    /// 这次行动已经结算过的「类别:条目」。
    /// </summary>
    private static readonly HashSet<string> DonQuixote_Claims = new HashSet<string>();

    /// <summary>
    /// 认领表对应的（行动序号 + 生物）。
    /// </summary>
    private static long DonQuixote_ClaimSerial = -1;

    private static Creature DonQuixote_ClaimActor;

    /// <summary>
    /// 当前这次敌方行动是不是「眩晕 / 睡眠」——这类行动不触发流血。
    /// </summary>
    private static bool DonQuixote_CurrentMoveInert;

    /// <summary>
    /// 当前这次敌方行动的意图里有没有攻击（有攻击时只按段数结算，不再额外按效果结算）。
    /// </summary>
    internal static bool DonQuixote_CurrentMoveHasAttack;

    /// <summary>
    /// 当前这次敌方行动的意图里一共有多少段攻击（多段攻击按段触发流血）。
    /// </summary>
    internal static int DonQuixote_CurrentMoveAttackHits;

    /// <summary>
    /// 当前这次敌方行动的 id（只用来打日志）。
    /// </summary>
    internal static string DonQuixote_CurrentMoveId;

    /// <summary>
    /// 这次行动里已经因为攻击触发过几次流血（用来卡「段数」上限）。
    /// </summary>
    private static int DonQuixote_MoveTriggerCount;

    /// <summary>
    /// 这次敌方行动到目前为止有没有结算过流血（有无都会阻止「行动结束兜底」再补一次）。
    /// </summary>
    private static bool DonQuixote_AnyClaimThisAction;

    /// <summary>
    /// 流血结算类别：攻击不参与认领（按段各自结算）。
    /// </summary>
    internal const int DonQuixote_BleedCategoryBlock = 1;

    internal const int DonQuixote_BleedCategoryBuff = 2;

    internal const int DonQuixote_BleedCategoryDebuff = 3;

    internal const int DonQuixote_BleedCategoryCards = 4;

    internal const int DonQuixote_BleedCategoryOther = 5;

    /// <summary>
    /// 伤害「段」编号：每次 CreatureCmd.Damage 进入真正结算时 +1 （见 DonQuixoteDamageBatchPatch）。
    /// </summary>
    internal static long DonQuixote_DamageBatch;

    /// <summary>
    /// 上一次因为攻击触发流血时所在的段编号，用来保证一段只结算一次。
    /// </summary>
    private static long DonQuixote_LastBleedBatch = -1;

    /// <summary>
    /// 进入一段新的伤害结算。
    /// </summary>
    internal static void DonQuixote_NextDamageBatch()
    {
        DonQuixote_DamageBatch++;
    }

    /// <summary>
    /// 开始一次敌方行动：序号 +1，并记下这次行动是不是眩晕/睡眠。
    /// </summary>
    internal static void DonQuixote_BeginAction(MoveState DonQuixote_move)
    {
        DonQuixote_MoveSerial++;
        DonQuixote_CurrentMoveId = DonQuixote_move?.Id;
        DonQuixote_CurrentMoveInert = DonQuixote_IsInertMove(DonQuixote_move);
        DonQuixote_CurrentMoveHasAttack = false;
        DonQuixote_CurrentMoveAttackHits = 0;
        DonQuixote_MoveTriggerCount = 0;
        if (!DonQuixote_CurrentMoveInert && DonQuixote_move?.Intents != null)
        {
            foreach (AbstractIntent DonQuixote_intent in DonQuixote_move.Intents)
            {
                if (DonQuixote_intent is AttackIntent DonQuixote_attack)
                {
                    DonQuixote_CurrentMoveHasAttack = true;
                    if (DonQuixote_attack.Repeats > 0)
                    {
                        DonQuixote_CurrentMoveAttackHits += DonQuixote_attack.Repeats;
                    }
                }
            }
        }

        DonQuixote_Claims.Clear();
        DonQuixote_ClaimSerial = -1;
        DonQuixote_ClaimActor = null;
        DonQuixote_AnyClaimThisAction = false;
    }

    /// <summary>
    /// 本次行动结束后复位，避免影响回合外的其它钩子。
    /// </summary>
    internal static void DonQuixote_EndAction()
    {
        DonQuixote_CurrentMoveInert = false;
        DonQuixote_CurrentMoveHasAttack = false;
        DonQuixote_CurrentMoveAttackHits = 0;
        DonQuixote_MoveTriggerCount = 0;
        DonQuixote_CurrentMoveId = null;
        DonQuixote_AnyClaimThisAction = false;
        DonQuixote_Claims.Clear();
        DonQuixote_ClaimSerial = -1;
        DonQuixote_ClaimActor = null;
    }

    /// <summary>
    /// 「非攻击类效果」能不能触发流血：只有正在执行、且意图里没有攻击的行动才算一次行动。
    /// 这样「获得格挡 / 上状态 / 塞牌」不会各自再触发一遍，多人时也不会因为目标多而多触发。
    /// </summary>
    internal static bool DonQuixote_CanTriggerFromMoveEffect(Creature DonQuixote_actor)
    {
        if (DonQuixote_actor == null || DonQuixote_actor.IsDead)
        {
            return false;
        }

        if (DonQuixote_CurrentMoveInert)
        {
            return false;
        }

        if (DonQuixote_CurrentMoveHasAttack)
        {
            return false;
        }

        if (DonQuixote_actor.Monster == null || !DonQuixote_actor.Monster.IsPerformingMove)
        {
            return false;
        }

        return DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerBleed>(DonQuixote_actor) != null;
    }

    private static bool DonQuixote_IsInertMove(MoveState DonQuixote_move)
    {
        if (DonQuixote_move == null)
        {
            return true;
        }

        if (DonQuixote_move.Intents != null)
        {
            foreach (AbstractIntent DonQuixote_intent in DonQuixote_move.Intents)
            {
                if (DonQuixote_intent is StunIntent || DonQuixote_intent is SleepIntent)
                {
                    return true;
                }
            }
        }

        string DonQuixote_id = DonQuixote_move.Id ?? string.Empty;
        return DonQuixote_id.IndexOf("STUN", StringComparison.OrdinalIgnoreCase) >= 0
            || DonQuixote_id.IndexOf("SLEEP", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// 认领「这次敌方行动某一类的流血结算」。
    /// </summary>
    internal static bool DonQuixote_TryClaimAction(
        Creature DonQuixote_actor,
        int DonQuixote_category,
        string DonQuixote_detail)
    {
        if (DonQuixote_actor == null || DonQuixote_actor.IsDead)
        {
            return false;
        }

        if (DonQuixote_CurrentMoveInert)
        {
            return false;
        }

        if (DonQuixote_ClaimSerial != DonQuixote_MoveSerial
            || !ReferenceEquals(DonQuixote_ClaimActor, DonQuixote_actor))
        {
            DonQuixote_ClaimSerial = DonQuixote_MoveSerial;
            DonQuixote_ClaimActor = DonQuixote_actor;
            DonQuixote_Claims.Clear();
        }

        // 一次行动只结算一次：同一次行动里先后获得格挡 / 上状态 / 塞牌都算同一个意图。
        if (DonQuixote_AnyClaimThisAction)
        {
            return false;
        }

        string DonQuixote_key = DonQuixote_category.ToString()
            + ":"
            + (DonQuixote_detail ?? string.Empty);

        if (!DonQuixote_Claims.Add(DonQuixote_key))
        {
            return false;
        }

        DonQuixote_AnyClaimThisAction = true;
        return true;
    }

    /// <summary>
    /// 这次敌方行动到目前为止有没有结算过（任意类别）。
    /// </summary>
    internal static bool DonQuixote_ActionAlreadySettled(Creature DonQuixote_actor)
    {
        return DonQuixote_AnyClaimThisAction
            && DonQuixote_ClaimSerial == DonQuixote_MoveSerial
            && ReferenceEquals(DonQuixote_ClaimActor, DonQuixote_actor);
    }

    /// <summary>
    /// 不检查「是否已经结算过」。
    /// </summary>
    internal static void DonQuixote_MarkActionSettled(Creature DonQuixote_actor)
    {
        if (DonQuixote_CurrentMoveInert)
        {
            return;
        }

        DonQuixote_ClaimSerial = DonQuixote_MoveSerial;
        DonQuixote_ClaimActor = DonQuixote_actor;
        DonQuixote_AnyClaimThisAction = true;
    }

    /// <summary>
    /// 兜底：有些行动（自愈、召唤、纯台词、抢钱…）不造成伤害也不给格挡/状态/塞牌。
    /// </summary>
    internal static void DonQuixote_SettleActionFallback(Creature DonQuixote_actor)
    {
        try
        {
            if (DonQuixote_actor == null || DonQuixote_actor.IsDead)
            {
                return;
            }

            if (!MegaCrit.Sts2.Core.Combat.CombatManager.Instance.IsInProgress)
            {
                return;
            }

            if (DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerBleed>(DonQuixote_actor) == null)
            {
                return;
            }

            // 这次行动已经因为格挡 / 上状态 / 塞牌 / 攻击结算过了，兜底不再补。
            if (DonQuixote_ActionAlreadySettled(DonQuixote_actor))
            {
                return;
            }

            if (!DonQuixote_TryClaimAction(
                    DonQuixote_actor,
                    DonQuixote_BleedCategoryOther,
                    DonQuixote_actor.Monster?.NextMove?.Id))
            {
                return;
            }

            PlayerChoiceContext DonQuixote_ctx = DonQuixoteBloodMagic.DonQuixote_LastContext;
            if (DonQuixote_ctx == null)
            {
                return;
            }

            MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(
                DonQuixoteBloodMagic.DonQuixote_TriggerBleed(DonQuixote_ctx, DonQuixote_actor));
        }
        catch (Exception DonQuixote_ex)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] bleed action fallback failed: " + DonQuixote_ex.Message, 0);
        }
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner == null || Owner.IsDead || cardPlay == null || cardPlay.Player == null)
        {
            return;
        }

        if (Owner.Player == null || !ReferenceEquals(cardPlay.Player.Creature, Owner))
        {
            return;
        }

        // 记下这张牌：如果它紧接着被消耗，消耗钩子不再重复结算。
        DonQuixote_LastPlayedCard = cardPlay.Card;

        await DonQuixoteBloodMagic.DonQuixote_TriggerBleed(choiceContext, Owner);
    }

    public override async Task AfterCardExhausted(
        PlayerChoiceContext choiceContext, CardModel card, bool causedByEthereal)
    {
        if (Owner == null || Owner.IsDead || card == null || card.Owner == null)
        {
            return;
        }

        if (Owner.Player == null || !ReferenceEquals(card.Owner.Creature, Owner))
        {
            return;
        }

        // 这张牌刚刚被打出过（打出即消耗）→ 已经结算过一次，这里跳过。
        if (ReferenceEquals(card, DonQuixote_LastPlayedCard))
        {
            DonQuixote_LastPlayedCard = null;
            return;
        }

        await DonQuixoteBloodMagic.DonQuixote_TriggerBleed(choiceContext, Owner);
    }

    public override async Task AfterBlockGained(
        Creature creature,
        decimal amount,
        ValueProp props,
        CardModel cardSource)
    {
        if (Owner == null || Owner.IsDead || creature == null)
        {
            return;
        }

        if (!ReferenceEquals(creature, Owner))
        {
            return;
        }

        // 只有敌方获取防御才算「敌方行动」。
        if (Owner.Player != null)
        {
            return;
        }

        // 必须是这次意图本身给的格挡（被动涨甲、玩家给盾都不算），并且这次行动里没有攻击意图。
        if (!DonQuixote_CanTriggerFromMoveEffect(Owner))
        {
            return;
        }

        if (!DonQuixote_TryClaimAction(Owner, DonQuixote_BleedCategoryBlock, null))
        {
            return;
        }

        await DonQuixoteBloodMagic.DonQuixote_TriggerBleed(
            DonQuixoteBloodMagic.DonQuixote_LastContext, Owner);
    }

    /// <summary>
    /// 敌方行动：给玩家塞牌（原版「策略」这类给状态牌的意图）也算一次敌方行动，要触发怪物的流血。
    /// </summary>
    public override async Task AfterCardGeneratedForCombat(
        CardModel card,
        MegaCrit.Sts2.Core.Entities.Players.Player creator)
    {
        // creator 非空 = 玩家（或队友）自己生成的牌。
        if (creator != null)
        {
            return;
        }

        if (Owner == null || Owner.IsDead || card == null || card.Owner == null)
        {
            return;
        }

        // 玩家身上的流血只由「打出 / 消耗卡牌」触发。
        if (Owner.Player != null)
        {
            return;
        }

        MegaCrit.Sts2.Core.Combat.ICombatState DonQuixote_state = Owner.CombatState;
        if (DonQuixote_state == null)
        {
            return;
        }

        // 认领这次行动的怪物。
        MonsterModel DonQuixote_actor = null;
        foreach (Creature DonQuixote_creature in DonQuixote_state.Creatures)
        {
            if (DonQuixote_creature != null
                && DonQuixote_creature.Monster != null
                && DonQuixote_creature.Monster.IsPerformingMove)
            {
                DonQuixote_actor = DonQuixote_creature.Monster;
                break;
            }
        }

        if (DonQuixote_actor == null || !ReferenceEquals(DonQuixote_actor.Creature, Owner))
        {
            return;
        }

        // 这次行动里带攻击的话，只按攻击的段数结算。
        if (!DonQuixote_CanTriggerFromMoveEffect(Owner))
        {
            return;
        }

        // 一次行动里连给多张状态牌只结算一次（否则「给 10 张」会瞬间打光 10 层）。
        if (!DonQuixote_TryClaimAction(Owner, DonQuixote_BleedCategoryCards, null))
        {
            return;
        }

        await DonQuixoteBloodMagic.DonQuixote_TriggerBleed(
            DonQuixoteBloodMagic.DonQuixote_LastContext, Owner);
    }

    public override async Task AfterPowerAmountChanged(
        PlayerChoiceContext choiceContext,
        PowerModel power,
        decimal amount,
        Creature applier,
        CardModel cardSource)
    {
        // ---- 白月骑士：流血强度硬上限 300 级 ----
        //
        // 正常路径（DonQuixote_ApplyBleed）在施加前就会夹，但那只覆盖「我们自己施加」；
        // 控制台、其它模组的直伤、状态复制等直接 PowerCmd.Apply 的路径都能绕过它，
        // 这里在数值变化之后兜一次，不管来源是什么都压回 300。
        // 放在最前面：夹值不依赖 applier，后面的「敌方行动触发流血」逻辑才依赖。
        if (ReferenceEquals(power, this) && Owner != null && Amount > 300m
            && DonQuixoteBloodMagic.DonQuixote_AmountOf<DonQuixotePowerWhiteMoonKnight>(Owner) > 0)
        {
            decimal DonQuixote_was = Amount;
            SetAmount(300, true);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] bleed strength capped: " + DonQuixote_was + " -> 300 (white moon knight)", 0);
        }

        if (Owner == null || Owner.IsDead || power == null || applier == null)
        {
            return;
        }

        if (power is DonQuixotePowerBleed || power is DonQuixotePowerBleedLayers)
        {
            return;
        }

        if (!ReferenceEquals(applier, Owner))
        {
            return;
        }

        // 自己给自己上状态不算「行动」；敌方给自己/队友上状态、或给玩家上状态才算敌方行动。
        if (Owner.Player != null)
        {
            return;
        }

        // 上增益和上负面是同一类「行动」：一次行动只结算一次，多人时每个目标各触发一遍也不重复。
        if (!DonQuixote_CanTriggerFromMoveEffect(Owner))
        {
            return;
        }

        if (!DonQuixote_TryClaimAction(Owner, DonQuixote_BleedCategoryBuff, null))
        {
            return;
        }

        await DonQuixoteBloodMagic.DonQuixote_TriggerBleed(choiceContext, Owner);
    }
}

/// <summary>
/// 给「一次敌方行动」编号，并记下这次行动是不是眩晕/睡眠。
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove))]
internal static class DonQuixoteEnemyMovePrefixPatch
{
    private static void Prefix(MonsterModel __instance)
    {
        DonQuixotePowerBleed.DonQuixote_BeginAction(__instance?.NextMove);
    }
}

/// <summary>
/// 行动结束兜底：自愈 / 召唤 / 抢钱 / 纯台词这类「什么钩子都不响」的行动。
/// </summary>
[HarmonyLib.HarmonyPatch(
    typeof(MegaCrit.Sts2.Core.Combat.History.CombatHistory),
    nameof(MegaCrit.Sts2.Core.Combat.History.CombatHistory.MonsterPerformedMove))]
internal static class DonQuixoteEnemyMoveSettledPatch
{
    private static void Postfix(MonsterModel monster)
    {
        try
        {
            if (monster?.Creature != null)
            {
                DonQuixotePowerBleed.DonQuixote_SettleActionFallback(monster.Creature);
            }
        }
        finally
        {
            DonQuixotePowerBleed.DonQuixote_EndAction();
        }
    }
}

/// <summary>
/// 给每一段伤害编号：CreatureCmd.Damage 是真正结算的地方。
/// </summary>
[HarmonyLib.HarmonyPatch(
    typeof(CreatureCmd),
    nameof(CreatureCmd.Damage),
    new[]
    {
        // v0.113.0 起 Damage 多了 ModifyDamageHookType 参数.
        typeof(PlayerChoiceContext),
        typeof(IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.DamageTargetData>),
        typeof(decimal),
        typeof(ValueProp),
        typeof(Creature),
        typeof(CardModel),
        typeof(CardPlay),
        typeof(MegaCrit.Sts2.Core.Hooks.ModifyDamageHookType),
    })]
internal static class DonQuixoteDamageBatchPatch
{
    private static void Prefix()
    {
        DonQuixotePowerBleed.DonQuixote_NextDamageBatch();
    }
}

/// <summary>
/// 流血层数 Y。
/// </summary>
public sealed class DonQuixotePowerBleedLayers : ModPowerTemplate
{
    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    protected override bool IsVisibleInternal => false;

    /// <summary>
    /// 白月骑士身上的流血层数**硬上限 10 层**（同 <see cref="DonQuixotePowerBleed"/> 的做法：
    /// 施加前夹一次 + 这里兜一次，覆盖所有绕过 ApplyBleed 的路径）。
    /// </summary>
    public override Task AfterPowerAmountChanged(
        PlayerChoiceContext choiceContext,
        PowerModel power,
        decimal amount,
        Creature applier,
        CardModel cardSource)
    {
        if (!ReferenceEquals(power, this) || Owner == null)
        {
            return Task.CompletedTask;
        }

        const int DonQuixote_Cap = 10;

        if (Amount <= DonQuixote_Cap)
        {
            return Task.CompletedTask;
        }

        if (DonQuixoteBloodMagic.DonQuixote_AmountOf<DonQuixotePowerWhiteMoonKnight>(Owner) <= 0)
        {
            return Task.CompletedTask;
        }

        decimal DonQuixote_was = Amount;
        SetAmount(DonQuixote_Cap, true);

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] bleed layers capped: " + DonQuixote_was + " -> " + DonQuixote_Cap
            + " (white moon knight)", 0);

        return Task.CompletedTask;
    }
}

/// <summary>
/// 决斗对象：对堂吉诃德造成 / 受到伤害 +50%，对其他角色伤害为 0，回合结束减 1 层。
/// </summary>
public sealed class DonQuixotePowerDuelTarget : ModPowerTemplate
{
    /// <summary>
    /// 每累计受到多少点伤害给 1 层「决斗的荣耀」。
    /// </summary>
    private const int DonQuixote_GloryDamageThreshold = 100;

    /// <summary>
    /// 「决斗的荣耀」层数上限。
    /// </summary>
    private const int DonQuixote_GloryMax = 2;

    /// <summary>
    /// 已经累计、还没换成荣耀的伤害（每满 100 换 1 层，余数留到下一次）。
    /// </summary>
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty(
        MegaCrit.Sts2.Core.Saves.Runs.SerializationCondition.SaveIfNotTypeDefault)]
    public int DonQuixote_DamageTaken { get; set; }

    public override PowerType Type => PowerType.None;

    public override PowerStackType StackType => PowerStackType.Counter;

    // 头顶（状态图标）直接用特写大图，小图标太糊看不清。
    public override string CustomIconPath => "res://DonQuixote/images/powers/duel_target_big.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/duel_target_big.png";

    public override async Task BeforeSideTurnEndVeryEarly(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IEnumerable<Creature> participants)
    {
        // 决斗对象挂在敌人身上。
        if (side != CombatSide.Enemy || Owner == null || Owner.IsDead)
        {
            return;
        }

        Info("duel target turn end amount=" + Amount);

        if (Amount <= 1)
        {
            // 「持续了三天的决斗」：下两回合对同一目标继续施加决斗对象。
            DonQuixotePowerDuelRenewal DonQuixote_renewal =
                DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerDuelRenewal>(Owner);
            if (DonQuixote_renewal != null && DonQuixote_renewal.Amount > 0)
            {
                await PowerCmd.Decrement(DonQuixote_renewal);
                Info("duel target renewed, remaining=" + DonQuixote_renewal.Amount);
                return;
            }

            await PowerCmd.Remove(this);
            return;
        }

        await PowerCmd.Decrement(this);
    }

    private static void Info(string DonQuixote_message)
    {
        DonQuixoteModEntry.DonQuixote_Logger?.Info("[DonQuixote] " + DonQuixote_message, 0);
    }

    /// <summary>
    /// 决斗对象只和堂吉诃德互相造成 150% 伤害，与其他人之间造成与受到的伤害都为 0。
    /// </summary>
    public override decimal ModifyDamageMultiplicative(
        Creature target,
        decimal amount,
        ValueProp props,
        Creature dealer,
        CardModel cardSource,
        CardPlay cardPlay)
    {
        if (Owner == null || target == null || dealer == null || Amount <= 0)
        {
            return 1m;
        }

        // 文案：对「施加者」造成与受到的最终伤害 +50%，对其他角色固定 0。
        Creature DonQuixote_duelist = Applier ?? DonQuixoteBloodMagic.DonQuixote_PlayerCreature(Owner);
        if (DonQuixote_duelist == null)
        {
            return 1m;
        }

        if (ReferenceEquals(dealer, Owner))
        {
            if (!ReferenceEquals(target, DonQuixote_duelist))
            {
                return 0m;
            }

            // 决斗对象自带 +50%；带「骑士」关键词的卡再额外 +50%（两者相乘）。
            decimal DonQuixote_bonus = 1.5m;
            if (DonQuixoteKeywords.DonQuixote_IsKnightCard(cardSource))
            {
                DonQuixote_bonus *= 1.5m;
            }

            return DonQuixote_bonus;
        }

        if (ReferenceEquals(target, Owner))
        {
            return ReferenceEquals(dealer, DonQuixote_duelist) ? 1.5m : 0m;
        }

        return 1m;
    }

    /// <summary>
    /// 拥有该状态的对象每累计受到 100 点伤害，给予施加者 1 层决斗的荣耀；
    /// 余数留到之后继续累计，荣耀层数上限 2。
    /// </summary>
    public override async Task AfterDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature dealer,
        CardModel cardSource)
    {
        if (Owner == null || Owner.IsDead || target == null || result == null)
        {
            return;
        }

        if (!ReferenceEquals(target, Owner))
        {
            return;
        }

        int DonQuixote_dealt = result.UnblockedDamage;
        if (DonQuixote_dealt <= 0)
        {
            return;
        }

        Creature DonQuixote_duelist = Applier ?? DonQuixoteBloodMagic.DonQuixote_PlayerCreature(Owner);
        if (DonQuixote_duelist == null || DonQuixote_duelist.IsDead)
        {
            return;
        }

        // 荣耀满了就不再累计：不然攒下的伤害会在层数掉下来时立刻又换一层。
        DonQuixotePowerDuelGlory DonQuixote_glory =
            DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerDuelGlory>(DonQuixote_duelist);
        if (DonQuixote_glory != null && DonQuixote_glory.Amount >= DonQuixote_GloryMax)
        {
            DonQuixote_DamageTaken = 0;
            return;
        }

        DonQuixote_DamageTaken += DonQuixote_dealt;

        Info("duel target took " + DonQuixote_dealt + " -> accumulated " + DonQuixote_DamageTaken);

        while (DonQuixote_DamageTaken >= DonQuixote_GloryDamageThreshold)
        {
            DonQuixote_DamageTaken -= DonQuixote_GloryDamageThreshold;

            await PowerCmd.Apply<DonQuixotePowerDuelGlory>(
                choiceContext,
                DonQuixote_duelist,
                1m,
                DonQuixote_duelist,
                (CardModel)null,
                false);

            Info("duel glory +1 (leftover " + DonQuixote_DamageTaken + ")");

            DonQuixote_glory = DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerDuelGlory>(DonQuixote_duelist);
            if (DonQuixote_glory != null && DonQuixote_glory.Amount >= DonQuixote_GloryMax)
            {
                DonQuixote_DamageTaken = 0;
                break;
            }
        }
    }
}

/// <summary>
/// 决斗的荣耀：回合结束减 1 层，获得额外 1 回合。
/// </summary>
public sealed class DonQuixotePowerDuelGlory : ModPowerTemplate
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    // 头顶（状态图标）直接用特写大图。
    public override string CustomIconPath => "res://DonQuixote/images/powers/duel_glory_big.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/duel_glory_big.png";

    public override bool ShouldTakeExtraTurn(MegaCrit.Sts2.Core.Entities.Players.Player player)
    {
        return Owner != null && player != null && Owner.Player == player && Amount > 0;
    }

    /// <summary>
    /// 额外回合结束时才扣除层数。
    /// </summary>
    public override async Task AfterTakingExtraTurn(MegaCrit.Sts2.Core.Entities.Players.Player player)
    {
        if (Owner == null || player == null || Owner.Player != player)
        {
            return;
        }

        if (Amount <= 1)
        {
            await PowerCmd.Remove(this);
            return;
        }

        await PowerCmd.Decrement(this);
    }
}

/// <summary>
/// 决斗续期：「持续了三天的决斗」用。
/// </summary>
public sealed class DonQuixotePowerDuelRenewal : ModPowerTemplate
{
    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    protected override bool IsVisibleInternal => false;
}

/// <summary>
/// 骑士的梦：每使用 1 张技能卡获得 1 点格挡。
/// </summary>
public sealed class DonQuixotePowerKnightDream : ModPowerTemplate
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/knight_dream.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/knight_dream_big.png";

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner == null || cardPlay?.Card == null || cardPlay.Card.Type != CardType.Skill)
        {
            return;
        }

        if (cardPlay.Card.Owner != Owner.Player)
        {
            return;
        }

        int DonQuixote_block = Amount;
        if (DonQuixote_block <= 0)
        {
            return;
        }

        await CreatureCmd.GainBlock(Owner, DonQuixote_block, ValueProp.Move, cardPlay, false);
    }
}

/// <summary>
/// 不负责任的梦：堕落牌有 50% 概率重放 1 次。
/// </summary>
public sealed class DonQuixotePowerIrresponsibleDream : ModPowerTemplate
{
    private static bool DonQuixote_Replaying;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    public override string CustomIconPath => "res://DonQuixote/images/powers/irresponsible_dream.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/irresponsible_dream_big.png";

    /// <summary>
    /// 每层 50% 独立判定；叠层后综合概率 = 1 - 0.5^层数。
    /// </summary>
    private int DonQuixote_ReplayChancePercent
    {
        get
        {
            int DonQuixote_stacks = Amount > 0 ? Amount : 1;
            return (int)Math.Round((1.0 - Math.Pow(0.5, DonQuixote_stacks)) * 100.0);
        }
    }

    public override LocString Description
    {
        get
        {
            LocString DonQuixote_text = base.Description;
            DonQuixote_text.Add("Chance", DonQuixote_ReplayChancePercent);
            return DonQuixote_text;
        }
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext DonQuixote_choiceContext, CardPlay DonQuixote_cardPlay)
    {
        if (DonQuixote_Replaying || DonQuixote_cardPlay?.Card == null)
        {
            return;
        }

        if (!(DonQuixote_cardPlay.Card is IDonQuixoteCorruptedCard))
        {
            return;
        }

        // 联机：只对自己打出的堕落牌生效。
        if (DonQuixote_cardPlay.Player == null
            || Owner?.Player == null
            || !ReferenceEquals(DonQuixote_cardPlay.Player, Owner.Player))
        {
            return;
        }

        // 联机同步：绝对不能用 Random.Shared（各客户端各自随机。
        MegaCrit.Sts2.Core.Random.Rng DonQuixote_rng =
            DonQuixote_cardPlay.Player?.RunState?.Rng?.Niche;
        if (DonQuixote_rng == null)
        {
            return;
        }

        // 每一层各掷一次（联机两端层数相同、Rng 序列相同，结果一致）。
        bool DonQuixote_replay = false;
        int DonQuixote_stacks = Amount > 0 ? Amount : 1;
        for (int DonQuixote_i = 0; DonQuixote_i < DonQuixote_stacks; DonQuixote_i++)
        {
            if (DonQuixote_rng.NextBool())
            {
                DonQuixote_replay = true;
            }
        }

        if (!DonQuixote_replay)
        {
            return;
        }

        DonQuixote_Replaying = true;
        try
        {
            await CardCmd.AutoPlay(
                DonQuixote_choiceContext, DonQuixote_cardPlay.Card, DonQuixote_cardPlay.Target, AutoPlayType.Default, false, false);
        }
        catch (Exception DonQuixote_ex)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] irresponsible dream replay failed: " + DonQuixote_ex.Message, 0);
        }
        finally
        {
            DonQuixote_Replaying = false;
        }
    }
}

/// <summary>
/// 潜伏之血（展现洒落在战场上的潜伏之血）：血宴获取量 +Amount%（普通 50 = 1.5 倍。
/// </summary>
public sealed class DonQuixotePowerLatentBlood : ModPowerTemplate
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    public override string CustomIconPath => "res://DonQuixote/images/powers/latent_blood.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/latent_blood_big.png";
}

/// <summary>
/// 好点子形态：每累计消耗 <see cref="DonQuixote_Threshold"/> 点血宴。
/// </summary>
public sealed class DonQuixotePowerGoodIdeaForm : ModPowerTemplate
{
    /// <summary>
    /// 一张「好点子形态」自己的进度：按这张牌自己的阈值独立累计。
    /// 升级版（15）和普通版（20）混着打时各算各的，互不覆盖、也不会把 15 套到普通版上。
    /// </summary>
    private sealed class DonQuixoteGoodIdeaCopy
    {
        public int DonQuixote_threshold = 20;

        public int DonQuixote_converted;
    }

    private readonly List<DonQuixoteGoodIdeaCopy> DonQuixote_copies = new List<DonQuixoteGoodIdeaCopy>();

    /// <summary>
    /// 每多少点血宴换 1 点能量（混打时取最低的用于显示）。
    /// </summary>
    private int DonQuixote_threshold = 20;

    /// <summary>
    /// 已经换算过能量的「消耗血宴总数」额度（旧字段，保留用于兜底）。
    /// </summary>
    private int DonQuixote_converted;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    /// <summary>
    /// 图标上显示「被打出的次数」（= 叠层）。
    /// </summary>
    public override int DisplayAmount => Amount;

    /// <summary>
    /// 状态说明里的「每消耗 X 点血宴」用的是阈值。
    /// </summary>
    public override LocString Description
    {
        get
        {
            LocString DonQuixote_text = base.Description;
            DonQuixote_text.Add("Threshold", DonQuixote_Threshold);
            DonQuixote_text.Add("Gain", Amount > 0 ? Amount : 1);
            return DonQuixote_text;
        }
    }

    public override string CustomIconPath => "res://DonQuixote/images/powers/good_idea_form.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/good_idea_form_big.png";

    public int DonQuixote_Threshold => DonQuixote_threshold > 0 ? DonQuixote_threshold : 20;

    /// <summary>
    /// 打出能力时调用：登记这一张牌自己的阈值与起始进度（不会追溯打出前已消耗的血宴）。
    /// </summary>
    public void DonQuixote_Initialize(int DonQuixote_newThreshold, int DonQuixote_feastTotal)
    {
        if (DonQuixote_newThreshold <= 0)
        {
            DonQuixote_newThreshold = 20;
        }

        DonQuixote_copies.Add(new DonQuixoteGoodIdeaCopy
        {
            DonQuixote_threshold = DonQuixote_newThreshold,
            DonQuixote_converted = DonQuixote_feastTotal / DonQuixote_newThreshold,
        });

        if (DonQuixote_threshold <= 0 || DonQuixote_newThreshold < DonQuixote_threshold)
        {
            DonQuixote_threshold = DonQuixote_newThreshold;
        }

        int DonQuixote_baseline = DonQuixote_feastTotal / DonQuixote_Threshold;
        if (DonQuixote_baseline > DonQuixote_converted)
        {
            DonQuixote_converted = DonQuixote_baseline;
        }
    }

    public override async Task AfterPowerAmountChanged(
        PlayerChoiceContext DonQuixote_choiceContext,
        PowerModel DonQuixote_power,
        decimal DonQuixote_amount,
        Creature DonQuixote_applier,
        CardModel DonQuixote_cardSource)
    {
        if (DonQuixote_power is not DonQuixotePowerFeastTotal)
        {
            return;
        }

        Creature DonQuixote_owner = Owner;
        if (DonQuixote_owner == null || DonQuixote_owner.Player == null)
        {
            return;
        }

        if (DonQuixote_copies.Count == 0)
        {
            // 兜底：老存档 / 没有走 Initialize 的情况按最低阈值补一份。
            DonQuixote_copies.Add(new DonQuixoteGoodIdeaCopy
            {
                DonQuixote_threshold = DonQuixote_Threshold,
                DonQuixote_converted = DonQuixote_converted,
            });
        }

        int DonQuixote_total = DonQuixoteBloodMagic.DonQuixote_FeastTotal(DonQuixote_owner);

        // 层数（Amount）通常就是打出的张数；被「噩梦的拉曼却领」翻倍后按同样比例放大每张牌的产出。
        decimal DonQuixote_weight = Amount > 0
            ? (decimal)Amount / DonQuixote_copies.Count
            : 1m;

        decimal DonQuixote_gainExact = 0m;
        foreach (DonQuixoteGoodIdeaCopy DonQuixote_copy in DonQuixote_copies)
        {
            int DonQuixote_should = DonQuixote_total / DonQuixote_copy.DonQuixote_threshold;
            if (DonQuixote_should <= DonQuixote_copy.DonQuixote_converted)
            {
                continue;
            }

            int DonQuixote_steps = DonQuixote_should - DonQuixote_copy.DonQuixote_converted;
            DonQuixote_copy.DonQuixote_converted = DonQuixote_should;
            DonQuixote_gainExact += DonQuixote_steps * DonQuixote_weight;
        }

        int DonQuixote_gain = (int)Math.Ceiling(DonQuixote_gainExact);
        if (DonQuixote_gain <= 0)
        {
            return;
        }

        int DonQuixote_newConverted = DonQuixote_total / DonQuixote_Threshold;
        if (DonQuixote_newConverted > DonQuixote_converted)
        {
            DonQuixote_converted = DonQuixote_newConverted;
        }

        await PlayerCmd.GainEnergy(DonQuixote_gain, DonQuixote_owner.Player);
        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] good idea form energy +" + DonQuixote_gain
            + " (copies " + Amount + ", tracked " + DonQuixote_copies.Count + ")"
            + " (feast total " + DonQuixote_total + ", threshold " + DonQuixote_Threshold + ")", 0);
    }
}
