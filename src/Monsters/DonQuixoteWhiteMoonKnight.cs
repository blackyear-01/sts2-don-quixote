using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Audio;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace DonQuixote.Monsters;

/// <summary>
/// 白月骑士-巴里（Boss）。按敌怪.docx 的两阶段设计：
/// 阶段 1 三个意图（削弱 / 箭矢 / 蓄势），血量掉到 50% 时锁血转阶段；
/// 阶段 2 只剩「箭矢」与「处决」两个意图。
/// </summary>
public sealed class DonQuixoteWhiteMoonKnight : MonsterModel
{
    // ---- 文档数值 ---------------------------------------------------------

    /// <summary>意图1：对所有玩家施加的易损 / 虚弱层数。</summary>
    private const int DonQuixote_Intent1Debuff = 5;

    /// <summary>意图1：回复的生命。</summary>
    private const int DonQuixote_Intent1Heal = 50;

    /// <summary>意图1：护盾（进阶 8 及以上，普通）。</summary>
    private const int DonQuixote_Intent1BlockHigh = 300;

    private const int DonQuixote_Intent1BlockLow = 100;

    /// <summary>箭矢意图：每一支箭造成的伤害。</summary>
    private const int DonQuixote_ArrowDamage = 30;

    /// <summary>意图3：回复的生命 / 获得的敏捷 / 每一段的伤害与段数。</summary>
    private const int DonQuixote_Intent3Heal = 100;

    private const int DonQuixote_Intent3Dexterity = 3;

    private const int DonQuixote_Intent3Damage = 10;

    private const int DonQuixote_Intent3Hits = 3;

    /// <summary>阶段2 处决：每一段的伤害与段数。</summary>
    private const int DonQuixote_ExecuteDamage = 6;

    private const int DonQuixote_ExecuteHits = 5;

    /// <summary>战斗开始时给自己的人工制品层数。</summary>
    private const int DonQuixote_StartArtifact = 5;

    /// <summary>转阶段时补的人工制品层数。</summary>
    private const int DonQuixote_PhaseTwoArtifact = 10;

    /// <summary>阶段2 每个自己回合开始时获得的护盾。</summary>
    public const int DonQuixote_PhaseTwoBlock = 50;

    /// <summary>白月骑士-决斗对象 的层数。</summary>
    private const int DonQuixote_DuelLayers = 1;

    /// <summary>血量低于这个比例就锁血并转阶段。</summary>
    private const decimal DonQuixote_PhaseTwoThreshold = 0.5m;

    /// <summary>受到这么多（不含流血）生命损失就让玩家立刻结束回合。</summary>
    public const int DonQuixote_BurstDamage = 500;

    /// <summary>触发一次「立刻行动」时获得的力量（文档：获得3点力量）。</summary>
    public const int DonQuixote_BurstStrength = 3;

    // ---- 状态 -------------------------------------------------------------

    /// <summary>是否已经进入第二阶段。</summary>
    public bool DonQuixote_PhaseTwo { get; private set; }

    /// <summary>正在切阶段（防止重入）。</summary>
    public bool DonQuixote_SwitchingPhase { get; private set; }

    /// <summary>本回合是否已经因为累计 500 点伤害强制结束过玩家回合。</summary>
    public bool DonQuixote_BurstThisTurn { get; set; }

    /// <summary>
    /// 本回合是否已经发出过「立刻结束玩家回合」的请求（截断 / 转阶段共用，避免重复请求）。
    /// </summary>
    public bool DonQuixote_EndTurnRequested { get; set; }

    /// <summary>
    /// 是否已经把「等当前动作演完 → PlayerCmd.EndTurn」派发出去（防止同一回合重复派发）。
    /// </summary>
    public bool DonQuixote_EndTurnDispatched { get; set; }

    /// <summary>
    /// 正在等它演完再结束回合的那个动作（见 <see cref="DonQuixote_RequestForceEndTurn"/>）。
    /// </summary>
    private GameAction? DonQuixote_EndTurnAction;

    /// <summary>
    /// 这一次强制结束回合是谁请求的（日志用）。
    /// </summary>
    private string DonQuixote_EndTurnReason = "burst";

    /// <summary>
    /// 阶段2 还有没有「回满生命」没补上（转阶段那一下的伤害可能还没结算完，补满放在自己回合开始）。
    /// </summary>
    public bool DonQuixote_PhaseTwoHealPending { get; set; }

    /// <summary>
    /// 有玩家带着扎穿死亡、把这支箭交回来了，需要把下一动切回箭矢意图。
    ///
    /// <para>**只记标志、不当场切**：死亡一般发生在巴里自己的射箭行动内部，行动还没跑完就去
    /// <c>SetMoveImmediate</c> 会把正在执行的行动和「下一动」搅在一起，严重时整场卡住。</para>
    ///
    /// <para>真正的切换放在玩家回合开始（<see cref="DonQuixote_PreselectDuelTarget"/>），
    /// 那时不在任何行动里，改状态机是安全的。</para>
    /// </summary>
    public bool DonQuixote_ArrowSwitchPending { get; set; }

    /// <summary>
    /// 决斗对象的自动预置是否已经跑过一次。
    /// 第一个玩家回合要保留 AfterAddedToRoom 给**全体**挂的那层（文档：第一回合全体获得决斗对象）。
    /// </summary>
    private bool DonQuixote_DuelPreselectStarted;

    private static int DonQuixote_Ascended(int DonQuixote_eightPlus, int DonQuixote_normal)
    {
        return AscensionHelper.GetValueIfAscension(
            AscensionLevel.ToughEnemies, DonQuixote_eightPlus, DonQuixote_normal);
    }

    public override int MinInitialHp => DonQuixote_Ascended(5000, 3250);

    public override int MaxInitialHp => DonQuixote_Ascended(5000, 3250);

    public override DamageSfxType TakeDamageSfxType => DamageSfxType.Armor;

    public override float DeathAnimLengthOverride => 0.8f;

    /// <summary>
    /// 巴里真正倒下时，直接把「已击败巴里」记进模组设置，解锁「非巴里战启用情感等级」。
    ///
    /// 为什么不靠 <c>Hook.AfterCombatVictory</c> 扫生物：战斗收尾阶段生物可能已经被替换/移除，
    /// 之前那道判定就是这样漏掉的，开关一直锁着。这里是怪物自己收到的死亡回调，最直接。
    /// 阶段 1 转阶段是「补血」不是死亡（见 <c>DonQuixote_PhaseTwoHealPending</c>），不会误触发。
    /// </summary>
    public override Task AfterDeath(
        PlayerChoiceContext choiceContext,
        Creature creature,
        CardModel? source,
        bool wasRemovalPrevented,
        float deathAnimLength)
    {
        // 死亡回调会派发给场上所有模型，只有倒下的是巴里自己才算。
        try
        {
            if (creature != null && (creature == Creature || creature.Monster == this))
            {
                DonQuixoteSettingsPage.DonQuixote_MarkBarryDefeated();
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] barry death unlock failed: " + DonQuixote_Exception.Message, 0);
        }

        return base.AfterDeath(choiceContext, creature, source, wasRemovalPrevented, deathAnimLength);
    }

    /// <summary>
    /// 逐帧贴图做成的视觉场景（Sprite2D，没有 spine）。
    /// </summary>
    protected override string VisualsPath =>
        "res://DonQuixote/scenes/creature_visuals/white_moon_knight_spine.tscn";

    /// <summary>
    /// 骨架版视觉：所有动作动画都由 <see cref="DonQuixoteWhiteMoonPose"/> 在 track 1 上播。
    /// </summary>
    public override CreatureAnimator GenerateAnimator(MegaSprite controller)
    {
        AnimState DonQuixote_idle = new AnimState("idle_loop", isLooping: true);
        AnimState DonQuixote_die = new AnimState("die");

        CreatureAnimator DonQuixote_animator = new CreatureAnimator(DonQuixote_idle, controller);
        DonQuixote_animator.AddAnyState("Idle", DonQuixote_idle);
        DonQuixote_animator.AddAnyState("Dead", DonQuixote_die);
        return DonQuixote_animator;
    }

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();

        // 新的一场战斗：第一个玩家回合要保留下面给全体挂的决斗对象（见 PreselectDuelTarget）。
        DonQuixote_DuelPreselectStarted = false;

        // 专属战斗背景（资源\人物\白月骑士战斗背景.png），盖在原版背景之上、角色之下。
        DonQuixoteWhiteMoonBackdrop.DonQuixote_Show();

        // 专属战斗 BGM（Studio EIM - Canto VII Battle Theme D）：压掉原版 BGM 后循环播，
        // 场地卡（幸福笑容 / 噩梦的拉曼却领）的曲子优先级更高，会把它暂停让位。
        DonQuixoteBarryMusic.DonQuixote_Start();

        // 命定之战入场动画：全屏放 3.6 秒。
        //
        // 【绝对不要 await】AfterAddedToRoom 是「战斗开始」序列里的一环，在这里等 4 秒
        // 就等于把 StartCombat 推迟 4 秒；而别的模组在 NCombatRoom._Ready 里等「战斗是否开始」
        // 只等 120 帧（约 2 秒），超时后整段放弃。琥珀心（AmberHeart）的中招方式就是：
        // MoodGaugeAttachPatch.ApplyStartForm → WaitForCombatStart 返回 false
        // → 不挂 PreviousLifePower（烛火）→ AmberHeartForm.Of 默认落到 Law（律法）
        // → 律法下情绪技能 Z 被隐藏（召唤、形态切换一起没）。
        //
        // 日志实证（巴里战）：`[MoodGauge] Attach`（形态判定起点）比 `barry intro play` 早 9 行，
        // `barry intro done` 之后才开始挂 power —— 2 秒早就过了。
        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] white moon intro (non blocking) inProgress="
            + (CombatManager.Instance != null && CombatManager.Instance.IsInProgress), 0);

        _ = DonQuixoteBarryIntro.DonQuixote_Play();

        PlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

        // 以下三段各自 try/catch：别的模组（例如 TheFoolQOL）在 NPower 建节点时的异常
        // 会从 PowerCmd.Apply 里冒出来，一段抛了不该连累后面几段。
        try
        {
            // 文档：战斗开始时获得 5 层人工制品和 1 层白月骑士。
            await PowerCmd.Apply<ArtifactPower>(
                DonQuixote_ctx, Creature, DonQuixote_StartArtifact, Creature, null, false);
            await PowerCmd.Apply<Powers.DonQuixotePowerWhiteMoonKnight>(
                DonQuixote_ctx, Creature, 1m, Creature, null, false);
        }
        catch (Exception DonQuixote_exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] white moon start powers failed: " + DonQuixote_exception.Message, 0);
        }

        try
        {
            // 自身获得四色箭矢。
            await Powers.DonQuixoteWhiteMoonArrows.DonQuixote_GrantAll(DonQuixote_ctx, Creature);
        }
        catch (Exception DonQuixote_exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] white moon arrows failed: " + DonQuixote_exception.Message, 0);
        }

        try
        {
            // 对全体玩家施加 1 层「白月骑士-决斗对象」，并给每人挂上情感等级。
            List<Creature> DonQuixote_players = DonQuixoteWhiteMoonRules.DonQuixote_Players(Creature);
            if (DonQuixote_players.Count > 0)
            {
                await PowerCmd.Apply<Powers.DonQuixotePowerWhiteMoonDuel>(
                    DonQuixote_ctx, DonQuixote_players, DonQuixote_DuelLayers, Creature, null, false);

                await PowerCmd.Apply<Powers.DonQuixotePowerEmotionLevel>(
                    DonQuixote_ctx, DonQuixote_players, 1m, Creature, null, false);

                // 文档：情感等级从 **0 级**开始（0 级没有任何加成）。
                // PowerCmd.Apply 对 amount == 0 会直接返回、状态挂不上，
                // 所以先挂 1 层再立刻归零；0 层不会被移除（见 DonQuixoteEmotionLevelKeepZeroPatch）。
                foreach (Creature DonQuixote_player in DonQuixote_players)
                {
                    Powers.DonQuixotePowerEmotionLevel? DonQuixote_emotion =
                        DonQuixoteBloodMagic.DonQuixote_Find<Powers.DonQuixotePowerEmotionLevel>(
                            DonQuixote_player);

                    if (DonQuixote_emotion != null && DonQuixote_emotion.Amount != 0)
                    {
                        DonQuixote_emotion.SetAmount(0, true);
                    }
                }
            }
        }
        catch (Exception DonQuixote_exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] white moon duel/emotion powers failed: "
                + DonQuixote_exception.Message, 0);
        }
    }

    /// <summary>
    /// 是否已经锁血（阶段 1 血量只能停在这一条线上）。
    /// </summary>
    public decimal DonQuixote_HpFloor => Math.Ceiling(Creature.MaxHp * DonQuixote_PhaseTwoThreshold);

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        List<MonsterState> DonQuixote_states = new List<MonsterState>();

        // ---- 阶段 1 ------------------------------------------------------
        // 箭矢意图每回合只发一支：只要身上还有箭，就一直走箭矢意图；
        // 箭矢用光后进入「蓄势（三段）」，之后就一直重复蓄势，不再回到号令。
        MoveState DonQuixote_oath = new DonQuixoteBranchMoveState(
            DonQuixote_MoveOath,
            DonQuixote_OathMove,
            () => DonQuixote_HasArrow ? DonQuixote_MoveArrow : DonQuixote_MoveCharge,
            new DefendIntent(),
            new DebuffIntent(true),
            new HealIntent());

        MoveState DonQuixote_arrow = new DonQuixoteBranchMoveState(
            DonQuixote_MoveArrow,
            DonQuixote_ArrowMove,
            () => DonQuixote_HasArrow ? DonQuixote_MoveArrow : DonQuixote_MoveCharge,
            new DebuffIntent(true),
            new SingleAttackIntent(DonQuixote_ArrowDamage));

        MoveState DonQuixote_charge = new DonQuixoteBranchMoveState(
            DonQuixote_MoveCharge,
            DonQuixote_ChargeMove,
            // 意图 2 结束之后只重复意图 3，不再回到意图 1；
            // 只有玩家带扎穿死亡把箭送回来时，才插回箭矢意图。
            () => DonQuixote_HasArrow ? DonQuixote_MoveArrow : DonQuixote_MoveCharge,
            new BuffIntent(),
            new HealIntent(),
            new MultiAttackIntent(DonQuixote_Intent3Damage, DonQuixote_Intent3Hits));

        // ---- 阶段 2 ------------------------------------------------------
        MoveState DonQuixote_arrowTwo = new DonQuixoteBranchMoveState(
            DonQuixote_MoveArrowTwo,
            DonQuixote_ArrowMove,
            () => DonQuixote_HasArrow ? DonQuixote_MoveArrowTwo : DonQuixote_MoveExecute,
            new DebuffIntent(true),
            new SingleAttackIntent(DonQuixote_ArrowDamage));

        MoveState DonQuixote_execute = new DonQuixoteBranchMoveState(
            DonQuixote_MoveExecute,
            DonQuixote_ExecuteMove,
            () => DonQuixote_HasArrow ? DonQuixote_MoveArrowTwo : DonQuixote_MoveExecute,
            new DebuffIntent(true),
            new MultiAttackIntent(DonQuixote_ExecuteDamage, DonQuixote_ExecuteHits));

        DonQuixote_states.Add(DonQuixote_oath);
        DonQuixote_states.Add(DonQuixote_arrow);
        DonQuixote_states.Add(DonQuixote_charge);
        DonQuixote_states.Add(DonQuixote_arrowTwo);
        DonQuixote_states.Add(DonQuixote_execute);

        return new MonsterMoveStateMachine(DonQuixote_states, DonQuixote_oath);
    }

    /// <summary>
    /// 身上还有没有箭矢（决定下一个意图是不是「箭矢意图」）。
    /// </summary>
    private bool DonQuixote_HasArrow =>
        Creature != null && Powers.DonQuixoteWhiteMoonArrows.DonQuixote_Present(Creature).Count > 0;

    /// <summary>
    /// 允许按当前战况决定下一动的 <see cref="MoveState"/>。
    ///
    /// 原版 <see cref="MoveState"/> 的下一动是固定字段（FollowUpState），
    /// 而箭矢意图要「还有箭就继续、没箭就落到普通意图」，所以改成回调。
    /// </summary>
    private sealed class DonQuixoteBranchMoveState : MoveState
    {
        private readonly Func<string> DonQuixote_next;

        public DonQuixoteBranchMoveState(
            string DonQuixote_id,
            Func<IReadOnlyList<Creature>, Task> DonQuixote_perform,
            Func<string> DonQuixote_nextState,
            params AbstractIntent[] DonQuixote_intents)
            : base(DonQuixote_id, DonQuixote_perform, DonQuixote_intents)
        {
            DonQuixote_next = DonQuixote_nextState;
        }

        public override string GetNextState(Creature owner, MegaCrit.Sts2.Core.Random.Rng rng)
        {
            return DonQuixote_next();
        }
    }

    private const string DonQuixote_MoveOath = "WHITE_MOON_LANCE";

    private const string DonQuixote_MoveArrow = "WHITE_MOON_ARROW";

    private const string DonQuixote_MoveCharge = "WHITE_MOON_CHARGE";

    private const string DonQuixote_MoveArrowTwo = "WHITE_MOON_ARROW_P2";

    private const string DonQuixote_MoveExecute = "WHITE_MOON_EXECUTE";

    /// <summary>
    /// 意图1：点名一名玩家，全体易损 / 虚弱，回血并获得护盾。
    /// </summary>
    private async Task DonQuixote_OathMove(IReadOnlyList<Creature> DonQuixote_targets)
    {
        PlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

        // 先把上一轮的决斗对象收干净再点名：场上只允许一个人带标记，
        // 否则「唯一带标记 = 下一箭目标」这条判断会失效。
        await DonQuixote_ClearDuelMarks(DonQuixote_ctx, DonQuixote_targets);

        await DonQuixote_MarkRandom(DonQuixote_ctx, DonQuixote_targets);

        List<Creature> DonQuixote_players = DonQuixoteWhiteMoonRules.DonQuixote_Players(Creature);
        if (DonQuixote_players.Count > 0)
        {
            await PowerCmd.Apply<VulnerablePower>(
                DonQuixote_ctx, DonQuixote_players, DonQuixote_Intent1Debuff, Creature, null, false);
            await PowerCmd.Apply<WeakPower>(
                DonQuixote_ctx, DonQuixote_players, DonQuixote_Intent1Debuff, Creature, null, false);
        }

        await CreatureCmd.Heal(Creature, DonQuixote_Intent1Heal, true);
        await CreatureCmd.GainBlock(
            Creature,
            DonQuixote_Ascended(DonQuixote_Intent1BlockHigh, DonQuixote_Intent1BlockLow),
            ValueProp.Move,
            null);
    }

    /// <summary>
    /// 箭矢意图：本回合「点名 → 30 点伤害 → 消耗一支箭 → 扎穿」，只发一支。
    ///
    /// 「一直重复直到没有箭矢可用」指的是**逐回合**：只要身上还剩箭，下一动还是这个意图
    /// （由 <see cref="DonQuixote_HasArrow"/> 在状态机里决定），不是一次行动里把箭全射完。
    /// </summary>
    private async Task DonQuixote_ArrowMove(IReadOnlyList<Creature> DonQuixote_targets)
    {
        PlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

        // 拉弓：先摆瞄准，最后松弦。
        if (!DonQuixoteWhiteMoonPose.DonQuixote_IsAiming(Creature))
        {
            DonQuixoteWhiteMoonPose.DonQuixote_SnapBowAim(Creature);
        }

        if (!DonQuixote_HasArrow)
        {
            await DonQuixoteWhiteMoonPose.DonQuixote_PlayBowRelease(Creature);
            return;
        }

        // 先看「上一轮点名了谁」：意图1/意图3 挂的那个标记还在玩家身上，
        // 这一箭就该射他 —— 点名和命中必须是同一个人，**他就算已经插着箭也照射**。
        //
        // 曾经这里加过「扎穿到上限就让位」：结果第三回合出现
        // 「回合结束时标记在玩家1身上，射箭瞬间标记跳到玩家2并打玩家2」——
        // 因为玩家1 身上已经有一支箭（阶段1 上限 1），就被否掉改随机了。
        // 只有「场上没有唯一的标记」（开局 AfterAddedToRoom 给全体挂的那层，人数 >= 2）才重新挑人。
        Creature DonQuixote_victim = DonQuixote_PickDuelTarget(DonQuixote_targets);
        DonQuixote_victim ??= DonQuixote_PickUnpierced(DonQuixote_targets);
        if (DonQuixote_victim == null)
        {
            await DonQuixoteWhiteMoonPose.DonQuixote_PlayBowRelease(Creature);
            return;
        }

        // 射箭回合的「决斗对象」= 这一箭点名的人，别的都不算。
        //
        // 战斗开始时 AfterAddedToRoom 给全体玩家挂过 1 层决斗对象（让第一回合谁都能打巴里），
        // 那层旧标记不带进射箭回合：先全部收掉，再只给被点名的人挂。
        // 不然「谁身上有标记」和「这一箭射谁」是两回事，看起来就是扎错人/不射箭。
        await DonQuixote_ClearDuelMarks(DonQuixote_ctx, DonQuixote_targets);

        await PowerCmd.Apply<Powers.DonQuixotePowerWhiteMoonDuel>(
            DonQuixote_ctx, DonQuixote_victim, DonQuixote_DuelLayers, Creature, null, false);

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] arrow aimed at " + DonQuixote_victim.Name, 0);

        // 这一发箭的结算顺序：**抽弹药 → 把箭扎到目标身上 → 造成伤害**。
        //
        // 为什么「先扎箭、后伤害」：
        //   这一箭很可能直接把人打死。箭要是等伤害结算完再挂，被打死的目标身上就
        //   根本没有这支箭，「扎穿_箭矢」的 AfterDeath 收不到它 —— 这支箭等于凭空蒸发，
        //   于是巴里的箭一支支少下去、回合推不下去（卡住）。
        //   先扎上，死亡时 power 还在尸体上，AfterDeath 正常把这支箭交还巴里。
        //
        // 消耗哪一支必须是同步随机：传怪物自己的 Rng，两端抽到同一支颜色。
        Powers.DonQuixoteArrowColor? DonQuixote_color =
            await Powers.DonQuixoteWhiteMoonArrows.DonQuixote_ConsumeRandom(
                DonQuixote_ctx, Creature, Rng);

        if (DonQuixote_color != null)
        {
            // 只扎这一箭点名的那个人。
            await Powers.DonQuixoteWhiteMoonArrows.DonQuixote_ApplyImpaled(
                DonQuixote_ctx, DonQuixote_victim, DonQuixote_color.Value, Creature);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] arrow stuck: " + DonQuixote_color.Value
                + " on " + DonQuixote_victim.Name, 0);
        }

        // 这一发伤害**不触发刚扎上去的那支箭**：否则意图写着 30 点，实际会变成
        // 30 + 红箭追打 10 / 蓝箭当场扣生命上限 / 白箭把这段凑进判定，数值和意图对不上。
        // 只屏蔽这一种颜色：目标身上原先插着的别的箭照常响应。
        if (DonQuixote_color != null)
        {
            Powers.DonQuixoteFreshImpaleState.DonQuixote_Begin(
                DonQuixote_victim, DonQuixote_color.Value);
        }

        try
        {
            // 攻击对全体结算：没挂「白月骑士-决斗对象」的目标会被隔离规则压成 0（-100%）。
            // 所以这里不指定单体 —— 原版 FromMonster 也强制 AOE。
            await DamageCmd.Attack(DonQuixote_ArrowDamage)
                .FromMonster(this)
                .OnlyPlayAnimOnce()
                .Execute(DonQuixote_ctx);
        }
        finally
        {
            if (DonQuixote_color != null)
            {
                Powers.DonQuixoteFreshImpaleState.DonQuixote_End(
                    DonQuixote_victim, DonQuixote_color.Value);
            }
        }

        // 这一箭结算完了：把「决斗对象」从被射中的人身上收走 ——
        // 他已经中箭退出决斗，之后不该再拿这层标记对巴里打全额伤害。
        //
        // 下一位由「玩家回合开始时预置」负责挂（见 DonQuixote_PreselectDuelTarget），
        // 这样标记永远等于「这一回合真正会挨打的人」，玩家在意图阶段就能看准。
        await DonQuixote_ClearDuelMarks(DonQuixote_ctx, DonQuixote_targets);

        await DonQuixoteWhiteMoonPose.DonQuixote_PlayBowRelease(Creature);
    }

    /// <summary>
    /// 意图3：点名、回血、加力量、三段攻击。
    /// </summary>
    private async Task DonQuixote_ChargeMove(IReadOnlyList<Creature> DonQuixote_targets)
    {
        PlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

        // 玩家回合开始时已经按「下一动」预置好了这一手要打的人（见 PreselectDuelTarget），
        // 这里优先沿用同一个目标；只有预置没成功时才兜底随机点名。
        Creature DonQuixote_victim = DonQuixote_PickDuelTarget(DonQuixote_targets)
            ?? DonQuixote_PickRandom(DonQuixote_targets);

        // 挂新标记之前必须先把上一位被点名者身上的收掉：
        // 「白月骑士-决斗对象」要一直保留到「下一次点名或射箭」读走它（那是玩家的输出窗口，
        // 也是下一发箭的瞄准依据），所以敌方回合开始时场上还带着上一轮的那个标记。
        // 如果直接 Apply，AOE 会同时命中「上一轮被点名的」和「这一轮被点名的」两个人 —— 表现就是打错人。
        await DonQuixote_ClearDuelMarks(DonQuixote_ctx, DonQuixote_targets);

        if (DonQuixote_victim != null)
        {
            await PowerCmd.Apply<Powers.DonQuixotePowerWhiteMoonDuel>(
                DonQuixote_ctx, DonQuixote_victim, DonQuixote_DuelLayers, Creature, null, false);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] duel aimed at " + DonQuixote_victim.Name, 0);
        }

        await CreatureCmd.Heal(Creature, DonQuixote_Intent3Heal, true);

        // 阶段1 的蓄势给的是**敏捷**（不是力量）：白月骑士本身不打平砍，
        // 它的成长体现在「阶段2 每回合的护盾」上，见 DonQuixotePowerWhiteMoonKnight.AfterSideTurnStart。
        await PowerCmd.Apply<DexterityPower>(
            DonQuixote_ctx, Creature, DonQuixote_Intent3Dexterity, Creature, null, false);

        DonQuixoteWhiteMoonPose.DonQuixote_PlayAttack(Creature);

        // 文档：造成 10 点伤害 3 次（AOE 结算，只有决斗对象真的掉血）。
        await DamageCmd.Attack(DonQuixote_Intent3Damage)
            .FromMonster(this)
            .WithHitCount(DonQuixote_Intent3Hits)
            .OnlyPlayAnimOnce()
            .Execute(DonQuixote_ctx);
    }

    /// <summary>
    /// 阶段2 意图2：点名当前生命最少的玩家，6 点伤害 5 次。
    /// </summary>
    private async Task DonQuixote_ExecuteMove(IReadOnlyList<Creature> DonQuixote_targets)
    {
        PlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

        // 同上：沿用玩家回合开始时预置的目标（斩杀 = 血量最少的那位），
        // 只有预置没成功才在这里重新挑。
        Creature DonQuixote_victim = DonQuixote_PickDuelTarget(DonQuixote_targets)
            ?? DonQuixote_PickWeakest(DonQuixote_targets);

        await DonQuixote_ClearDuelMarks(DonQuixote_ctx, DonQuixote_targets);

        if (DonQuixote_victim != null)
        {
            await PowerCmd.Apply<Powers.DonQuixotePowerWhiteMoonDuel>(
                DonQuixote_ctx, DonQuixote_victim, DonQuixote_DuelLayers, Creature, null, false);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] execute aimed at " + DonQuixote_victim.Name, 0);
        }

        DonQuixoteWhiteMoonPose.DonQuixote_PlayAttack(Creature);

        // 文档：造成 6 点伤害 5 次（AOE 结算，只有决斗对象真的掉血）。
        await DamageCmd.Attack(DonQuixote_ExecuteDamage)
            .FromMonster(this)
            .WithHitCount(DonQuixote_ExecuteHits)
            .OnlyPlayAnimOnce()
            .WithHitFx("vfx/vfx_attack_blunt")
            .Execute(DonQuixote_ctx);
    }

    /// <summary>
    /// 收掉玩家身上所有「白月骑士-决斗对象」。
    ///
    /// 射箭回合自己说了算：战斗开始时全体挂的那 1 层（第一回合的输出窗口）不算数，
    /// 只有这一箭点名的人才带标记。这样「带标记 = 被这一箭射中」永远成立。
    /// </summary>
    private async Task DonQuixote_ClearDuelMarks(
        PlayerChoiceContext DonQuixote_ctx,
        IReadOnlyList<Creature> DonQuixote_targets)
    {
        foreach (Creature DonQuixote_candidate in DonQuixote_Pool(DonQuixote_targets))
        {
            Powers.DonQuixotePowerWhiteMoonDuel? DonQuixote_power =
                DonQuixoteBloodMagic.DonQuixote_Find<Powers.DonQuixotePowerWhiteMoonDuel>(
                    DonQuixote_candidate);

            if (DonQuixote_power == null)
            {
                continue;
            }

            try
            {
                await PowerCmd.Remove(DonQuixote_power);
            }
            catch (Exception DonQuixote_exception)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] clear duel mark failed: " + DonQuixote_exception.Message, 0);
            }
        }
    }

    // ---- 阶段切换 ---------------------------------------------------------

    /// <summary>
    /// 玩家带着扎穿死亡、箭矢回到白月骑士身上时，立刻把下一动切回箭矢意图。
    /// </summary>
    public void DonQuixote_SwitchToArrowIfNeeded()
    {
        try
        {
            if (Creature == null || Creature.IsDead || MoveStateMachine == null)
            {
                return;
            }

            string DonQuixote_id = DonQuixote_PhaseTwo ? DonQuixote_MoveArrowTwo : DonQuixote_MoveArrow;
            if (NextMove != null && NextMove.Id == DonQuixote_id)
            {
                return;
            }

            if (MoveStateMachine.States.TryGetValue(DonQuixote_id, out MonsterState DonQuixote_state)
                && DonQuixote_state is MoveState DonQuixote_move)
            {
                SetMoveImmediate(DonQuixote_move, true);
            }
        }
        catch (Exception DonQuixote_exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] switch to arrow move failed: " + DonQuixote_exception.Message, 0);
        }
    }

    /// <summary>
    /// 进入第二阶段：清掉身上的负面状态、补 10 层人工制品、重新拿到四色箭矢，
    /// 并且「重新进入使用箭矢的意图」。
    /// </summary>
    public async Task DonQuixote_EnterPhaseTwo()
    {
        if (DonQuixote_PhaseTwo || DonQuixote_SwitchingPhase)
        {
            return;
        }

        DonQuixote_SwitchingPhase = true;
        try
        {
            DonQuixote_PhaseTwo = true;

            PlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

            // 清除身上所有负面状态。
            List<PowerModel> DonQuixote_debuffs = Creature.Powers
                .Where(DonQuixote_power => DonQuixote_power != null
                    && DonQuixote_power.Type == PowerType.Debuff)
                .ToList();

            foreach (PowerModel DonQuixote_power in DonQuixote_debuffs)
            {
                await PowerCmd.Remove(DonQuixote_power);
            }

            await PowerCmd.Apply<ArtifactPower>(
                DonQuixote_ctx, Creature, DonQuixote_PhaseTwoArtifact, Creature, null, false);

            await Powers.DonQuixoteWhiteMoonArrows.DonQuixote_GrantAll(DonQuixote_ctx, Creature);

            var DonQuixote_machine = MoveStateMachine;
            if (DonQuixote_machine != null
                && DonQuixote_machine.States.TryGetValue(DonQuixote_MoveArrowTwo, out MonsterState DonQuixote_arrowTwo)
                && DonQuixote_arrowTwo is MoveState DonQuixote_arrowMove)
            {
                // 「重新获得箭矢则重新进入使用箭矢的意图」。
                SetMoveImmediate(DonQuixote_arrowMove, true);
            }

            // 转阶段演出：拉弓姿势先收掉，避免停在旧动作上。
            DonQuixoteWhiteMoonPose.DonQuixote_ResetOathCycle(Creature);

            // 转阶段回满血（文档要求：进入阶段2 立刻回满生命）。
            // 注意：这一下伤害可能还没结算完（我们是从伤害钩子里起来的），所以先补一次，
            // 真正的「补满」留到巴里下个回合开始时再做（DonQuixote_PhaseTwoHealPending）。
            DonQuixote_PhaseTwoHealPending = true;

            decimal DonQuixote_missingHp = Creature.MaxHp - Creature.CurrentHp;
            if (DonQuixote_missingHp > 0m)
            {
                await CreatureCmd.Heal(Creature, DonQuixote_missingHp, true);
            }

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] white moon knight entered phase 2 (hp=" + Creature.CurrentHp
                + "/" + Creature.MaxHp + ")", 0);

            // 转阶段的这一刻立刻结束玩家回合，让巴里直接行动。
            DonQuixote_RequestForceEndTurn("phase two");
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] phase 2 switch failed: " + DonQuixote_Exception.Message, 0);
        }
        finally
        {
            DonQuixote_SwitchingPhase = false;
        }
    }

    /// <summary>
    /// 累计 500 点生命损失之后的爆发：+3 力量，并让所有玩家立刻结束回合（巴里直接行动）。
    /// </summary>
    public async Task DonQuixote_Burst()
    {
        PlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

        // 先**同步**锁住玩家（禁手 + 取消排队中还没执行的行动），再去加力量。
        // 亚波伦 RequestGuardTurnEnd 就是这个顺序：不等任何动画先把玩家按住，
        // 否则这段 await 的时间里玩家还能再塞一张牌进队列，回合结束又得往后拖。
        DonQuixote_LockPlayerActions("burst");

        await PowerCmd.Apply<StrengthPower>(
            DonQuixote_ctx, Creature, DonQuixote_BurstStrength, Creature, null, false);

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] white moon knight burst: player turn force-ended (+"
            + DonQuixote_BurstStrength + " strength)", 0);

        DonQuixote_RequestForceEndTurn("burst");

        // 诊断：3 秒后还没切到敌方就记一条，方便判断截断有没有被额外回合吞掉。
        TaskHelper.RunSafely(DonQuixote_BurstVerify());
    }

    /// <summary>
    /// 强行结束玩家回合（转阶段 / 累计 500 点伤害两种场合共用）。
    ///
    /// 写法参照工坊 3820786873（goety 的下界亚波伦）：
    /// 1. <c>OnEndedTurnLocally</c> 立刻禁掉本地玩家的出牌；
    /// 2. <c>StartCancellingAllPlayerDrivenCombatActions</c> 把**排队中**的玩家行动取消掉
    ///    （正在执行的那一张不动），否则结束回合的流程会一直等队列里的玩家行动；
    /// 3. 正在执行的动作还没结束就先挂 <c>JustBeforeFinished</c>，等它演完**再**调
    ///    <c>PlayerCmd.EndTurn</c>。
    ///
    /// 直接在伤害钩子里调 <c>PlayerCmd.EndTurn</c> 时，回合结束信号会被记在「正在执行的这张牌」上，
    /// 而回合循环还要等队列里所有玩家驱动的行动结束；玩家还能继续出牌时这次截断就一直被推迟，
    /// 表现为「掉了 500 血但巴里不动」。
    /// </summary>
    public void DonQuixote_RequestForceEndTurn(string DonQuixote_reason)
    {
        try
        {
            CombatManager? DonQuixote_manager = DonQuixote_CanForceEndTurn();
            if (DonQuixote_manager == null)
            {
                return;
            }

            // 还没锁就先锁（转阶段那条路会先单独调用一次 Lock）。
            DonQuixote_LockPlayerActions(DonQuixote_reason);

            // 已经派发过「等动作演完 → EndTurn」就不用再来一遍。
            if (DonQuixote_EndTurnDispatched)
            {
                return;
            }

            DonQuixote_EndTurnDispatched = true;
            DonQuixote_EndTurnReason = DonQuixote_reason;

            // 正在执行的动作演完再结束回合。
            GameAction? DonQuixote_running = RunManager.Instance?.ActionExecutor?.CurrentlyRunningAction;
            if (DonQuixote_running != null)
            {
                DonQuixote_EndTurnAction = DonQuixote_running;
                DonQuixote_running.JustBeforeFinished += DonQuixote_OnEndTurnActionFinished;

                // 兜底：万一那个动作没触发 JustBeforeFinished（被取消 / 卡住），
                // 2 秒后自己补一次，不能让玩家被锁在「不能出牌但回合也没结束」。
                TaskHelper.RunSafely(DonQuixote_EndTurnWatchdog(DonQuixote_reason));
                return;
            }

            DonQuixote_EndPlayerTurnsNow(DonQuixote_reason);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] " + DonQuixote_reason + " turn end request failed: "
                + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 现在能不能「强行结束玩家回合」：战斗中、玩家回合、不在结束流程里。
    /// </summary>
    private CombatManager? DonQuixote_CanForceEndTurn()
    {
        try
        {
            ICombatState? DonQuixote_state = CombatState;
            CombatManager? DonQuixote_manager = CombatManager.Instance;
            if (DonQuixote_state == null || DonQuixote_manager == null
                || !DonQuixote_state.IsLiveCombat())
            {
                return null;
            }

            // 只在玩家回合才有「结束回合」这回事。
            if (DonQuixote_state.CurrentSide != CombatSide.Player)
            {
                return null;
            }

            // 已经在结束流程里了，再请求只会撞车。
            if (DonQuixote_manager.EndingPlayerTurnPhaseOne || DonQuixote_manager.EndingPlayerTurnPhaseTwo)
            {
                return null;
            }

            return DonQuixote_manager;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 同步锁住玩家：禁手 + 取消排队中的玩家驱动行动。可以重复调用（只生效一次）。
    /// </summary>
    private void DonQuixote_LockPlayerActions(string DonQuixote_reason)
    {
        try
        {
            CombatManager? DonQuixote_manager = DonQuixote_CanForceEndTurn();
            if (DonQuixote_manager == null || DonQuixote_EndTurnRequested)
            {
                return;
            }

            DonQuixote_EndTurnRequested = true;
            DonQuixote_EndTurnReason = DonQuixote_reason;

            // 1) 玩家不能再出牌了（本地玩家）。
            DonQuixote_manager.OnEndedTurnLocally();

            // 2) 取消排队中的玩家行动，避免回合结束流程一直等它们。
            RunManager.Instance?.ActionQueueSet?.StartCancellingAllPlayerDrivenCombatActions();

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] " + DonQuixote_reason + ": player actions locked", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] lock player actions failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    private void DonQuixote_OnEndTurnActionFinished(GameAction DonQuixote_action)
    {
        if (DonQuixote_action != DonQuixote_EndTurnAction)
        {
            return;
        }

        string DonQuixote_reason = DonQuixote_EndTurnReason;

        DonQuixote_ClearEndTurnAction();
        DonQuixote_EndPlayerTurnsNow(DonQuixote_reason);
    }

    private void DonQuixote_ClearEndTurnAction()
    {
        if (DonQuixote_EndTurnAction != null)
        {
            DonQuixote_EndTurnAction.JustBeforeFinished -= DonQuixote_OnEndTurnActionFinished;
            DonQuixote_EndTurnAction = null;
        }
    }

    /// <summary>
    /// 兜底：等动作播放完再结束回合的那条路没走通时，自己补一次。
    /// 只有「还在玩家回合、本回合的请求没被重置」才动手，避免误伤玩家的额外回合。
    /// </summary>
    private async Task DonQuixote_EndTurnWatchdog(string DonQuixote_reason)
    {
        try
        {
            await Cmd.CustomScaledWait(2.0f, 2.6f);

            ICombatState? DonQuixote_state = CombatState;
            CombatManager? DonQuixote_manager = CombatManager.Instance;
            if (DonQuixote_state == null || DonQuixote_manager == null
                || !DonQuixote_state.IsLiveCombat()
                || DonQuixote_state.CurrentSide != CombatSide.Player)
            {
                return;
            }

            // 回合已经换过（新回合开始时会把请求标记清掉），或者已经在结束流程里，都不要插手。
            if (!DonQuixote_EndTurnRequested
                || DonQuixote_manager.EndingPlayerTurnPhaseOne
                || DonQuixote_manager.EndingPlayerTurnPhaseTwo)
            {
                return;
            }

            DonQuixote_ClearEndTurnAction();
            DonQuixote_EndPlayerTurnsNow(DonQuixote_reason + " (watchdog)");
        }
        catch (Exception)
        {
        }
    }

    private void DonQuixote_EndPlayerTurnsNow(string DonQuixote_reason)
    {
        try
        {
            ICombatState? DonQuixote_state = CombatState;
            if (DonQuixote_state?.Players == null || DonQuixote_state.CurrentSide != CombatSide.Player)
            {
                return;
            }

            foreach (Player DonQuixote_player in DonQuixote_state.Players)
            {
                if (DonQuixote_player == null)
                {
                    continue;
                }

                // 已经阵亡的玩家不要再 EndTurn：他们没有回合可结束，
                // 对尸体调 PlayerCmd.EndTurn 会让「所有玩家都结束了吗」这件事永远定不下来，
                // 表现就是截断之后整场战斗推不动（卡住）。
                if (DonQuixote_player.Creature == null || DonQuixote_player.Creature.IsDead)
                {
                    continue;
                }

                try
                {
                    PlayerCmd.EndTurn(DonQuixote_player, false);
                }
                catch (Exception DonQuixote_Exception)
                {
                    DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                        "[DonQuixote] " + DonQuixote_reason + " end turn failed: "
                        + DonQuixote_Exception.Message, 0);
                }
            }

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] " + DonQuixote_reason
                + ": forced end of player turn (side=" + DonQuixote_state.CurrentSide + ")", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] " + DonQuixote_reason + " turn end failed: "
                + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 只做诊断：截断发出后如果侧别还停在玩家，说明这一次「立刻行动」被别的机制吞了。
    /// </summary>
    private async Task DonQuixote_BurstVerify()
    {
        try
        {
            await Cmd.CustomScaledWait(2.4f, 3.0f);

            ICombatState? DonQuixote_state = CombatState;
            if (DonQuixote_state == null || !DonQuixote_state.IsLiveCombat())
            {
                return;
            }

            if (DonQuixote_state.CurrentSide == CombatSide.Player)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] burst did not switch side (still player turn, extra turn?)", 0);
            }
        }
        catch (Exception)
        {
        }
    }

    // ---- 目标挑选 ---------------------------------------------------------

    private List<Creature> DonQuixote_Pool(IReadOnlyList<Creature> DonQuixote_targets)
    {
        List<Creature> DonQuixote_pool = DonQuixoteWhiteMoonRules.DonQuixote_Players(Creature);

        if (DonQuixote_pool.Count == 0 && DonQuixote_targets != null)
        {
            DonQuixote_pool = DonQuixote_targets
                .Where(DonQuixote_c => DonQuixote_c != null && DonQuixote_c.IsAlive)
                .ToList();
        }

        return DonQuixote_pool;
    }

    /// <summary>
    /// 一个人身上最多能插几支箭：阶段1 一支，阶段2 两支（阶段1 那支还插着，第二阶段的箭再叠一支）。
    /// </summary>
    private int DonQuixote_ImpaledLimit => DonQuixote_PhaseTwo ? 2 : 1;

    /// <summary>
    /// 玩家回合开始前，把「白月骑士-决斗对象」预置到「这一回合真正会挨打的人」身上。
    ///
    /// 以前标记只在敌方行动执行的那一刻才定，玩家回合内看到的是上一轮留下的旧标记：
    /// 斩杀意图按「血量最少」选人，跟玩家看到的那个人对不上 ——
    /// 表现就是「斩杀回合的决斗对象上错了，但攻击依然对血量最少的人生效」。
    ///
    /// 现在按下一动（<see cref="NextMove"/>）预置，行动执行时严格沿用同一个目标，
    /// 标记和实际挨打的人永远一致：
    ///   斩杀（阶段2 意图2）→ 血量最少的人
    ///   射箭（意图2）      → 优先还没扎穿的人（阶段2 上限两支）
    ///   蓄势 / 号令        → 随机一名玩家
    /// </summary>
    public async Task DonQuixote_PreselectDuelTarget()
    {
        // 先将「有人带扎穿死亡把箭交回来」这笔账结掉。
        // 玩家回合刚开始，不在任何行动里，此刻改状态机是安全的；
        // 死亡当下那一下不能改（见 DonQuixote_ArrowSwitchPending 的说明）。
        if (DonQuixote_ArrowSwitchPending)
        {
            DonQuixote_ArrowSwitchPending = false;
            DonQuixote_SwitchToArrowIfNeeded();
        }

        List<Creature> DonQuixote_players = DonQuixoteWhiteMoonRules.DonQuixote_Players(Creature);

        if (DonQuixote_players.Count == 0)
        {
            return;
        }

        // 战斗开始的第一个玩家回合：保留 AfterAddedToRoom 给**全体**玩家挂的那层决斗对象。
        // 文档要求「第一回合全体获得决斗对象」（谁都能对巴里造成全额伤害），
        // 所以第一次预置只记一笔就退出，不去清场重挂。
        if (!DonQuixote_DuelPreselectStarted)
        {
            DonQuixote_DuelPreselectStarted = true;
            return;
        }

        string? DonQuixote_next = NextMove?.StateId;

        Creature DonQuixote_target;

        if (string.Equals(DonQuixote_next, DonQuixote_MoveExecute, StringComparison.Ordinal))
        {
            DonQuixote_target = DonQuixote_PickWeakest(DonQuixote_players);
        }
        else if (string.Equals(DonQuixote_next, DonQuixote_MoveArrow, StringComparison.Ordinal)
            || string.Equals(DonQuixote_next, DonQuixote_MoveArrowTwo, StringComparison.Ordinal))
        {
            DonQuixote_target = DonQuixote_PickUnpierced(DonQuixote_players);
        }
        else
        {
            DonQuixote_target = DonQuixote_PickRandom(DonQuixote_players);
        }

        if (DonQuixote_target == null)
        {
            return;
        }

        PlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

        await DonQuixote_ClearDuelMarks(DonQuixote_ctx, DonQuixote_players);
        await PowerCmd.Apply<Powers.DonQuixotePowerWhiteMoonDuel>(
            DonQuixote_ctx, DonQuixote_target, DonQuixote_DuelLayers, Creature, null, false);

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] duel preselected for " + (DonQuixote_next ?? "?")
            + ": " + DonQuixote_target.Name, 0);
    }

    /// <summary>
    /// 上一轮点名的人（身上带「白月骑士-决斗对象」的那个）。
    ///
    /// 只在**恰好一个人**带标记时才算数：战斗开始时 AfterAddedToRoom 给全体玩家挂过一层，
    /// 那种「人人都带」的旧标记不是点名结果，要忽略（见用户要求：第一回合全体带决斗对象时不射箭、不认）。
    /// 纯遍历判断，不碰 Rng，多人两端结果一致。
    /// </summary>
    private Creature DonQuixote_PickDuelTarget(IReadOnlyList<Creature> DonQuixote_targets)
    {
        Creature DonQuixote_found = null;
        int DonQuixote_count = 0;

        foreach (Creature DonQuixote_candidate in DonQuixote_Pool(DonQuixote_targets))
        {
            if (DonQuixoteBloodMagic.DonQuixote_Find<Powers.DonQuixotePowerWhiteMoonDuel>(
                    DonQuixote_candidate) == null)
            {
                continue;
            }

            DonQuixote_found = DonQuixote_candidate;
            DonQuixote_count++;
        }

        return DonQuixote_count == 1 ? DonQuixote_found : null;
    }

    /// <summary>
    /// 箭矢意图的点名对象。
    ///
    /// 阶段1：还没被扎穿的玩家 —— 要求身上 0 个扎穿效果。
    /// 阶段2：**还没有第二个扎穿效果的玩家** —— 要求身上不足 2 个扎穿效果
    ///        （阶段1 留下的那一支还插在身上，第二阶段的箭可以再叠一支，但不会叠第三支）。
    /// 两种条件都找不到人时退化成「随机一名存活玩家」。
    /// </summary>
    private Creature DonQuixote_PickUnpierced(IReadOnlyList<Creature> DonQuixote_targets)
    {
        int DonQuixote_limit = DonQuixote_ImpaledLimit;

        List<Creature> DonQuixote_pool = DonQuixote_Pool(DonQuixote_targets)
            .Where(DonQuixote_c => DonQuixote_ImpaledCount(DonQuixote_c) < DonQuixote_limit)
            .ToList();

        if (DonQuixote_pool.Count == 0)
        {
            DonQuixote_pool = DonQuixote_Pool(DonQuixote_targets);
        }

        return DonQuixote_pool.Count == 0 ? null : Rng.NextItem(DonQuixote_pool);
    }

    private bool DonQuixote_HasImpaled(Creature DonQuixote_creature)
    {
        return DonQuixote_ImpaledCount(DonQuixote_creature) > 0;
    }

    /// <summary>
    /// 身上插着几支箭（扎穿_箭矢_X 的层数之和：同色叠到 2 层就是两支箭）。
    /// </summary>
    private static int DonQuixote_ImpaledCount(Creature DonQuixote_creature)
    {
        if (DonQuixote_creature == null)
        {
            return 0;
        }

        int DonQuixote_total = 0;

        foreach (PowerModel DonQuixote_power in DonQuixote_creature.Powers)
        {
            if (DonQuixote_power is Powers.DonQuixotePowerImpaledBase)
            {
                DonQuixote_total += Math.Max(1, DonQuixote_power.Amount);
            }
        }

        return DonQuixote_total;
    }

    private Creature DonQuixote_PickRandom(IReadOnlyList<Creature> DonQuixote_targets)
    {
        List<Creature> DonQuixote_pool = DonQuixote_Pool(DonQuixote_targets);
        return DonQuixote_pool.Count == 0 ? null : Rng.NextItem(DonQuixote_pool);
    }

    private Creature DonQuixote_PickWeakest(IReadOnlyList<Creature> DonQuixote_targets)
    {
        Creature DonQuixote_weakest = null;
        decimal DonQuixote_lowest = decimal.MaxValue;

        foreach (Creature DonQuixote_candidate in DonQuixote_Pool(DonQuixote_targets))
        {
            if (DonQuixote_candidate.CurrentHp >= DonQuixote_lowest)
            {
                continue;
            }

            DonQuixote_lowest = DonQuixote_candidate.CurrentHp;
            DonQuixote_weakest = DonQuixote_candidate;
        }

        return DonQuixote_weakest;
    }

    /// <summary>
    /// 随机点名一名玩家：施加 1 层「白月骑士-决斗对象」。
    /// </summary>
    private async Task DonQuixote_MarkRandom(
        PlayerChoiceContext DonQuixote_ctx,
        IReadOnlyList<Creature> DonQuixote_targets)
    {
        Creature DonQuixote_pick = DonQuixote_PickRandom(DonQuixote_targets);
        if (DonQuixote_pick == null)
        {
            return;
        }

        await PowerCmd.Apply<Powers.DonQuixotePowerWhiteMoonDuel>(
            DonQuixote_ctx, DonQuixote_pick, DonQuixote_DuelLayers, Creature, null, false);
    }
}
