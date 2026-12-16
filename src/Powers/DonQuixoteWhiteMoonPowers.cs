using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using STS2RitsuLib.Scaffolding.Content;

namespace DonQuixote.Powers;

/// <summary>
/// 白月骑士：白月骑士-巴里战斗开始时给自己挂上的身份标记（1 层）。
/// 除了当身份标记，这个状态还负责三件事：
/// 1. 阶段 1 锁血 50%（转阶段前血量不会掉到这条线以下）；
/// 2. **每回合**最多受到 500 点伤害（不含流血）；打满 500 就让玩家立刻结束回合、自己直接行动并获得 3 点力量；
/// 3. 血量掉到 50% 时切进第二阶段。
/// </summary>
public sealed class DonQuixotePowerWhiteMoonKnight : ModPowerTemplate
{
    public override PowerType Type => PowerType.None;

    public override PowerStackType StackType => PowerStackType.Single;

    public override string CustomIconPath => "res://DonQuixote/images/powers/white_moon_knight.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/white_moon_knight_big.png";

    /// <summary>
    /// 距离下一次「立刻行动」还差多少伤害。
    /// </summary>
    private int DonQuixote_BurstProgress;

    /// <summary>
    /// 进度日志的条数上限（只在调试时用，避免刷屏）。
    /// </summary>
    private int DonQuixote_BurstLogBudget = 60;

    /// <summary>
    /// 「500 点限伤」日志的条数上限。
    /// </summary>
    private int DonQuixote_CapLogBudget = 40;

    /// <summary>
    /// 记录 500 点进度，方便在日志里直接确认「有没有在累计」。
    /// </summary>
    private void DonQuixote_LogBurstProgress(int DonQuixote_added)
    {
        if (DonQuixote_BurstLogBudget <= 0)
        {
            return;
        }

        DonQuixote_BurstLogBudget--;
        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] burst progress +" + DonQuixote_added + " => "
            + DonQuixote_BurstProgress + "/"
            + Monsters.DonQuixoteWhiteMoonKnight.DonQuixote_BurstDamage, 0);
    }

    private Monsters.DonQuixoteWhiteMoonKnight DonQuixote_Knight =>
        Owner?.Monster as Monsters.DonQuixoteWhiteMoonKnight;

    /// <summary>
    /// 阶段 1 的那条血线（50%）。
    /// </summary>
    private decimal DonQuixote_HpFloor
    {
        get
        {
            if (Owner == null)
            {
                return 0m;
            }

            return Math.Ceiling(Owner.MaxHp * 0.5m);
        }
    }

    /// <summary>
    /// 从场上找到白月骑士身上的这个状态（没有就返回 null）。
    /// </summary>
    internal static DonQuixotePowerWhiteMoonKnight? DonQuixote_Find(Creature DonQuixote_creature)
    {
        if (DonQuixote_creature?.Powers == null)
        {
            return null;
        }

        foreach (PowerModel DonQuixote_power in DonQuixote_creature.Powers)
        {
            if (DonQuixote_power is DonQuixotePowerWhiteMoonKnight DonQuixote_self)
            {
                return DonQuixote_self;
            }
        }

        return null;
    }

    /// <summary>
    /// 把一次「非流血」的生命损失夹到本回合允许的范围内：
    /// 1. 阶段 1 锁血 50%（掉到线以下的部分抹掉，并准备切阶段）；
    /// 2. **一回合**最多 500 点：本回合额度用完之后全部抹掉。
    ///
    /// 只读状态、**不累计进度**（累计统一在 <c>Creature.LoseHpInternal</c> 的后缀里做），
    /// 因此可以被「伤害预览 / 实际结算 / 底层兜底」重复调用而不会重复扣额度。
    /// </summary>
    internal decimal DonQuixote_ClampHpLoss(
        decimal DonQuixote_amount, bool DonQuixote_allowPhaseSwitch = true)
    {
        if (Owner == null || DonQuixote_amount <= 0m)
        {
            return DonQuixote_amount;
        }

        Monsters.DonQuixoteWhiteMoonKnight DonQuixote_knight = DonQuixote_Knight;

        // ---- 阶段 1 锁血 ----
        if (DonQuixote_knight == null || !DonQuixote_knight.DonQuixote_PhaseTwo)
        {
            decimal DonQuixote_room = Owner.CurrentHp - DonQuixote_HpFloor;

            if (DonQuixote_room <= 0m)
            {
                // 已经到锁血线：这一下不再掉血，直接准备切阶段。
                // 伤害预览（dryRun）里不能真的转阶段，否则只是把鼠标悬停一下就会进第二阶段。
                if (DonQuixote_allowPhaseSwitch)
                {
                    DonQuixote_TryEnterPhaseTwo();
                }

                return 0m;
            }

            if (DonQuixote_amount > DonQuixote_room)
            {
                DonQuixote_amount = DonQuixote_room;
            }
        }

        // ---- 每回合 500 点额度 ----
        decimal DonQuixote_allowed = 0m;

        if (DonQuixote_knight == null || !DonQuixote_knight.DonQuixote_BurstThisTurn)
        {
            DonQuixote_allowed = Math.Max(
                0m,
                Monsters.DonQuixoteWhiteMoonKnight.DonQuixote_BurstDamage - DonQuixote_BurstProgress);
        }

        return Math.Min(DonQuixote_amount, DonQuixote_allowed);
    }

    /// <summary>
    /// 记录一次已经真正掉掉的血，并判断本回合额度是不是打满了。
    ///
    /// 调用点在 <c>Creature.LoseHpInternal</c> 的后缀 —— 那是**所有**扣血的最终出口，
    /// 包括不走 <c>CreatureCmd.Damage</c> 的灼烧、其它 mod 的直伤、不灭牌自动打出。
    /// 以前只在 <see cref="AfterDamageReceived"/> 里累计，那些绕过 Damage 流程的伤害
    /// 既不占额度、也不触发截断，几万点伤害能直接把巴里打死。
    /// </summary>
    internal void DonQuixote_RegisterHpLoss(int DonQuixote_amount)
    {
        if (Owner == null || Owner.IsDead || DonQuixote_amount <= 0)
        {
            return;
        }

        Monsters.DonQuixoteWhiteMoonKnight DonQuixote_knight = DonQuixote_Knight;
        if (DonQuixote_knight == null)
        {
            return;
        }

        // 本回合已经截断过一次：剩下的伤害已经被夹成 0，不用再记。
        if (DonQuixote_knight.DonQuixote_BurstThisTurn)
        {
            return;
        }

        // 额度已经用尽（可能发生在敌方回合：灼烧把 500 打满后没有「结束玩家回合」这一步）。
        if (DonQuixote_BurstProgress >= Monsters.DonQuixoteWhiteMoonKnight.DonQuixote_BurstDamage)
        {
            return;
        }

        DonQuixote_BurstProgress += DonQuixote_amount;
        DonQuixote_LogBurstProgress(DonQuixote_amount);

        if (DonQuixote_BurstProgress
            < Monsters.DonQuixoteWhiteMoonKnight.DonQuixote_BurstDamage)
        {
            return;
        }

        // 打满了：只有玩家回合才「立刻结束玩家回合、自己直接行动」。
        // 敌方回合（灼烧 / 反伤）就保持额度用尽，后续伤害继续被夹成 0，回到玩家回合再重置。
        bool DonQuixote_playerSide =
            Owner.CombatState != null && Owner.CombatState.CurrentSide == CombatSide.Player;

        if (!DonQuixote_playerSide)
        {
            return;
        }

        DonQuixote_BurstProgress = 0;
        DonQuixote_knight.DonQuixote_BurstThisTurn = true;
        TaskHelper.RunSafely(DonQuixote_knight.DonQuixote_Burst());
    }

    /// <summary>
    /// 限伤的第一个入口（伤害预览也走这里，所以 UI 上的数字和实际结算一致）。
    ///
    /// 真正的强约束在 <c>Creature.LoseHpInternal</c> 的前缀（见
    /// <see cref="DonQuixoteWhiteMoonHpLossPatch"/>）：那时才覆盖得到所有绕过
    /// <c>CreatureCmd.Damage</c> 的生命损失。这里夹一次只是为了让预览正确；
    /// 两个地方都调用 <see cref="DonQuixote_ClampHpLoss"/>，逻辑唯一、重复调用也幂等。
    /// </summary>
    public override decimal ModifyHpLostBeforeOsty(
        Creature target,
        decimal amount,
        ValueProp props,
        Creature dealer,
        CardModel cardSource,
        DamagePreviewTiming timing)
    {
        if (Owner == null || target == null || !ReferenceEquals(target, Owner) || amount <= 0m)
        {
            return amount;
        }

        // 流血不吃这条限伤（它也不计入 500 点进度）。
        if (DonQuixote.DonQuixoteBleedHitState.DonQuixote_IsBleedHit(Owner))
        {
            return amount;
        }

        decimal DonQuixote_capped = DonQuixote_ClampHpLoss(amount);

        if (DonQuixote_capped < amount && DonQuixote_CapLogBudget > 0)
        {
            DonQuixote_CapLogBudget--;
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] hp loss cap: " + amount.ToString("0.#")
                + " -> " + DonQuixote_capped.ToString("0.#")
                + " (used " + DonQuixote_BurstProgress + "/"
                + Monsters.DonQuixoteWhiteMoonKnight.DonQuixote_BurstDamage + ")", 0);
        }

        return DonQuixote_capped;
    }

    /// <summary>
    /// 伤害结算钩子：**只负责转阶段**。
    ///
    /// 500 点进度已经改到 <c>Creature.LoseHpInternal</c> 的后缀里累计
    /// （见 <see cref="DonQuixote_RegisterHpLoss"/>）：那里能覆盖所有扣血路径，
    /// 这里再累计一次就会双算，所以这段逻辑已经完全搬走。
    /// </summary>
    public override Task AfterDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature dealer,
        CardModel source)
    {
        if (Owner == null || Owner.IsDead || target == null || !ReferenceEquals(target, Owner))
        {
            return Task.CompletedTask;
        }

        // 血量掉到 50% 就转阶段。
        if (Owner.CurrentHp <= DonQuixote_HpFloor)
        {
            DonQuixote_TryEnterPhaseTwo();
        }

        return Task.CompletedTask;
    }

    public override async Task BeforeSideTurnStart(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        // 「本回合已经截断过一次」必须在**每一次**回合开始时重置：
        // 玩家拿到额外回合时（Ambergris / PaelsEye 之类）TurnNumber 会 +1，
        // 那是一个新的回合，500 点额度必须能再触发一次，否则额外回合里怎么打巴里都不动。
        //
        // 进度也一起清零：限伤的口径是「**一回合**最多受到 500 点伤害」，
        // 不是跨回合累计 —— 每个回合（不管哪一侧开始）都重新给满 500。
        DonQuixote_BurstProgress = 0;

        Monsters.DonQuixoteWhiteMoonKnight DonQuixote_knight = DonQuixote_Knight;
        if (DonQuixote_knight != null)
        {
            DonQuixote_knight.DonQuixote_BurstThisTurn = false;
            DonQuixote_knight.DonQuixote_EndTurnRequested = false;
            DonQuixote_knight.DonQuixote_EndTurnDispatched = false;
        }

        // 玩家回合开始：把决斗对象预置到「这一回合真正会挨打的人」身上。
        // 玩家看谁带标记，就等于看准了这一手的目标（斩杀 = 血量最少，射箭 = 下一个没扎穿的人）；
        // 敌方行动执行时会沿用这个标记，不再自己重新挑人。
        if (side == CombatSide.Player && DonQuixote_knight != null && !Owner.IsDead)
        {
            // 这一段跑在「回合开始」这条主流程上：一旦抛异常，整个回合就起不来，
            // 表现是战斗彻底卡死（出不了牌、结束不了回合）。所以自己吞掉异常并记一条。
            try
            {
                await DonQuixote_knight.DonQuixote_PreselectDuelTarget();
            }
            catch (Exception DonQuixote_exception)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] preselect duel target failed: " + DonQuixote_exception.Message, 0);
            }
        }
    }

    private void DonQuixote_TryEnterPhaseTwo()
    {
        Monsters.DonQuixoteWhiteMoonKnight DonQuixote_knight = DonQuixote_Knight;
        if (DonQuixote_knight == null || DonQuixote_knight.DonQuixote_PhaseTwo
            || DonQuixote_knight.DonQuixote_SwitchingPhase)
        {
            return;
        }

        TaskHelper.RunSafely(DonQuixote_knight.DonQuixote_EnterPhaseTwo());
    }

    /// <summary>
    /// 阶段 2 的护盾：自己每个回合开始时获得 50 点格挡。
    ///
    /// 挂在 <c>AfterSideTurnStart</c> 而不是 <c>BeforeSideTurnStart</c>：
    /// 原版 <c>CombatManager</c> 的顺序是 BeforeSideTurnStart → <c>Creature.AfterTurnStart</c>
    /// （这里才 <c>ClearBlock</c>）→ AfterSideTurnStart，写在前面会被自己回合开始的清盾抹掉。
    /// </summary>
    public override async Task AfterSideTurnStart(
        CombatSide side,
        IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner == null || Owner.IsDead || side != CombatSide.Enemy)
        {
            return;
        }

        if (participants != null && !participants.Contains(Owner))
        {
            return;
        }

        Monsters.DonQuixoteWhiteMoonKnight DonQuixote_knight = DonQuixote_Knight;
        if (DonQuixote_knight == null || !DonQuixote_knight.DonQuixote_PhaseTwo)
        {
            return;
        }

        // 转阶段时那一下伤害可能还没结算完，真正「回满生命」在这里补齐。
        if (DonQuixote_knight.DonQuixote_PhaseTwoHealPending)
        {
            DonQuixote_knight.DonQuixote_PhaseTwoHealPending = false;

            decimal DonQuixote_missingHp = Owner.MaxHp - Owner.CurrentHp;
            if (DonQuixote_missingHp > 0m)
            {
                await CreatureCmd.Heal(Owner, DonQuixote_missingHp, true);
            }
        }

        // 阶段2 的护盾吃敏捷：意图3 每次给 3 点敏捷，按这里累计成每回合的额外格挡。
        //
        // 用 `ValueProp.Unpowered` + 自己把敏捷加上去，而不是让 GainBlock 自己走 hook：
        // 怪物行动的格挡（ValueProp.Move）会不会被 DexterityPower 修正是引擎内部行为，
        // 两边叠加就会双算。这里只有一条明确的算式：50 + 敏捷。
        decimal DonQuixote_dexterity = 0m;

        if (Owner.Powers != null)
        {
            foreach (PowerModel DonQuixote_power in Owner.Powers)
            {
                if (DonQuixote_power is DexterityPower && DonQuixote_power.Amount > 0m)
                {
                    DonQuixote_dexterity += DonQuixote_power.Amount;
                }
            }
        }

        decimal DonQuixote_block =
            Monsters.DonQuixoteWhiteMoonKnight.DonQuixote_PhaseTwoBlock + DonQuixote_dexterity;

        await CreatureCmd.GainBlock(
            Owner,
            DonQuixote_block,
            ValueProp.Unpowered,
            null);

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] phase 2 block: " + Monsters.DonQuixoteWhiteMoonKnight.DonQuixote_PhaseTwoBlock
            + " + " + DonQuixote_dexterity + " dexterity = " + DonQuixote_block, 0);
    }
}

/// <summary>
/// 白月骑士-决斗对象：白月骑士点名的目标标记（最大 1 层）。
/// 只负责「隔离」：与白月骑士之间伤害照常结算，对其他角色造成与受到的伤害固定为 0。
/// **不带任何增伤**（曾经有过 +50%，已按需求移除）。
/// </summary>
public sealed class DonQuixotePowerWhiteMoonDuel : ModPowerTemplate
{
    public override PowerType Type => PowerType.None;

    public override PowerStackType StackType => PowerStackType.Counter;

    // 头顶（状态图标）直接用和「决斗对象」一样的特写大图。
    public override string CustomIconPath => "res://DonQuixote/images/powers/duel_target_big.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/duel_target_big.png";

    /// <summary>
    /// 最大值 1：已经挂着就不再叠层。
    /// </summary>
    public override bool TryModifyPowerAmountReceived(
        PowerModel canonicalPower,
        Creature target,
        decimal amount,
        Creature applier,
        out decimal modifiedAmount)
    {
        modifiedAmount = amount;

        if (canonicalPower is not DonQuixotePowerWhiteMoonDuel || target == null)
        {
            return false;
        }

        if (DonQuixoteWhiteMoonDuelRules.DonQuixote_Marked(target))
        {
            modifiedAmount = 0m;
            return true;
        }

        return false;
    }

    // 到期时机由白月骑士的行动负责，不再按回合自动收回。
    //
    // 时序必须是：点名（意图1/意图3）挂标记 → 玩家回合带标记输出 → **敌方回合射箭**读这个标记
    // 决定射谁 → 射完由下一次点名/射箭的 ClearDuelMarks 收回。
    //
    // 以前写在 AfterSideTurnEnd(Player) 自动移除，标记在玩家回合结束就没了，
    // 射箭回合读不到「上一轮点名的是谁」，只能重新随机挑人 —— 表现就是
    // 「点名了玩家1，回合结束标记消失，巴里却点名玩家2并打了玩家2」。
}

/// <summary>
/// 白月骑士-决斗的荣耀：白月骑士侧的「决斗的荣耀」，和玩家侧同名状态共用图标与头顶标记。
/// </summary>
public sealed class DonQuixotePowerWhiteMoonGlory : ModPowerTemplate
{
    public override PowerType Type => PowerType.None;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/duel_glory_big.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/duel_glory_big.png";
}

/// <summary>
/// 白月骑士限伤的**强约束**：<c>Creature.LoseHpInternal</c> 是所有扣血的最终出口，
/// 在这里夹一次，才覆盖得到那些**不走 <c>CreatureCmd.Damage</c>** 的生命损失 ——
/// 灼烧类 DoT、其它模组直接扣血、不灭牌自动打出等。
///
/// 为什么之前的 <c>ModifyHpLostBeforeOsty</c> 拦不住：那个钩子只在 <c>CreatureCmd.Damage</c>
/// 的伤害流程里被调用（文档原文：This runs when damage is being dealt）。
/// 一发放几万点的直伤绕开了它，500 点上限整个失效，巴里当场被打死。
///
/// 进度累计也搬到这里（见 <see cref="DonQuixotePowerWhiteMoonKnight.DonQuixote_RegisterHpLoss"/>），
/// 因为「累计」必须和「真正的扣血」同源，否则绕过 Damage 的伤害不占额度。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.LoseHpInternal))]
internal static class DonQuixoteWhiteMoonHpLossPatch
{
    /// <summary>
    /// 「夹了一次」的日志条数上限（避免 AOE 刷屏）。
    /// </summary>
    private static int DonQuixote_ClampLogBudget = 30;

    [HarmonyPrefix]
    private static void Prefix(Creature __instance, ref decimal amount, bool dryRun)
    {
        try
        {
            if (__instance == null || amount <= 0m)
            {
                return;
            }

            DonQuixotePowerWhiteMoonKnight? DonQuixote_power =
                DonQuixotePowerWhiteMoonKnight.DonQuixote_Find(__instance);

            if (DonQuixote_power == null)
            {
                return;
            }

            // 流血不吃这条限伤（也不占 500 额度）。
            if (DonQuixote.DonQuixoteBleedHitState.DonQuixote_IsBleedHit(__instance))
            {
                return;
            }

            decimal DonQuixote_capped =
                DonQuixote_power.DonQuixote_ClampHpLoss(amount, !dryRun);

            if (DonQuixote_capped >= amount)
            {
                return;
            }

            if (DonQuixote_ClampLogBudget > 0)
            {
                DonQuixote_ClampLogBudget--;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] hp loss clamped at source: " + amount.ToString("0.#")
                    + " -> " + DonQuixote_capped.ToString("0.#")
                    + (dryRun ? " (preview)" : string.Empty), 0);
            }

            amount = DonQuixote_capped;
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] hp loss clamp failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(Creature __instance, HpLossResult __result, bool dryRun)
    {
        try
        {
            // 预览不能攒进度（否则鼠标悬停就能把 500 点额度算满、直接触发截断）。
            if (__instance == null || __result.hpLost <= 0m || dryRun)
            {
                return;
            }

            // 流血不占额度。
            if (DonQuixote.DonQuixoteBleedHitState.DonQuixote_IsBleedHit(__instance))
            {
                return;
            }

            DonQuixotePowerWhiteMoonKnight? DonQuixote_power =
                DonQuixotePowerWhiteMoonKnight.DonQuixote_Find(__instance);

            decimal DonQuixote_lost = (decimal)__result.hpLost;

            DonQuixote_power?.DonQuixote_RegisterHpLoss((int)Math.Ceiling(DonQuixote_lost));
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] hp loss progress failed: " + DonQuixote_Exception.Message, 0);
        }
    }
}
