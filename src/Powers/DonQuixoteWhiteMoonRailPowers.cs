using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Afflictions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.ValueProps;
using STS2RitsuLib.Scaffolding.Content;

namespace DonQuixote.Powers;

/// <summary>
/// 箭矢的四个颜色。白月骑士身上的「箭矢_X」是它这一轮的弹药。
/// </summary>
public enum DonQuixoteArrowColor
{
    Red,
    White,
    Black,
    Blue,
}

/// <summary>
/// 箭矢相关的公共工具：查、给、消耗。
/// </summary>
public static class DonQuixoteWhiteMoonArrows
{
    public static readonly DonQuixoteArrowColor[] DonQuixote_AllColors =
    {
        DonQuixoteArrowColor.Red,
        DonQuixoteArrowColor.White,
        DonQuixoteArrowColor.Black,
        DonQuixoteArrowColor.Blue,
    };

    public static Type DonQuixote_ArrowPowerType(DonQuixoteArrowColor DonQuixote_color)
    {
        switch (DonQuixote_color)
        {
            case DonQuixoteArrowColor.Red:
                return typeof(DonQuixotePowerArrowRed);
            case DonQuixoteArrowColor.White:
                return typeof(DonQuixotePowerArrowWhite);
            case DonQuixoteArrowColor.Black:
                return typeof(DonQuixotePowerArrowBlack);
            default:
                return typeof(DonQuixotePowerArrowBlue);
        }
    }

    public static Type DonQuixote_ImpaledPowerType(DonQuixoteArrowColor DonQuixote_color)
    {
        switch (DonQuixote_color)
        {
            case DonQuixoteArrowColor.Red:
                return typeof(DonQuixotePowerImpaledRed);
            case DonQuixoteArrowColor.White:
                return typeof(DonQuixotePowerImpaledWhite);
            case DonQuixoteArrowColor.Black:
                return typeof(DonQuixotePowerImpaledBlack);
            default:
                return typeof(DonQuixotePowerImpaledBlue);
        }
    }

    /// <summary>
    /// 白月骑士身上还剩哪些颜色的箭矢。
    /// </summary>
    public static List<DonQuixoteArrowColor> DonQuixote_Present(Creature DonQuixote_boss)
    {
        List<DonQuixoteArrowColor> DonQuixote_found = new List<DonQuixoteArrowColor>();
        if (DonQuixote_boss == null)
        {
            return DonQuixote_found;
        }

        foreach (DonQuixoteArrowColor DonQuixote_color in DonQuixote_AllColors)
        {
            if (DonQuixote_Has(DonQuixote_boss, DonQuixote_color))
            {
                DonQuixote_found.Add(DonQuixote_color);
            }
        }

        return DonQuixote_found;
    }

    public static bool DonQuixote_Has(Creature DonQuixote_boss, DonQuixoteArrowColor DonQuixote_color)
    {
        if (DonQuixote_boss == null)
        {
            return false;
        }

        try
        {
            Type DonQuixote_type = DonQuixote_ArrowPowerType(DonQuixote_color);
            foreach (PowerModel DonQuixote_power in DonQuixote_boss.Powers)
            {
                if (DonQuixote_power != null && DonQuixote_power.GetType() == DonQuixote_type
                    && DonQuixote_power.Amount > 0)
                {
                    return true;
                }
            }
        }
        catch (Exception)
        {
        }

        return false;
    }

    /// <summary>
    /// 给白月骑士补满四色箭矢（战斗开始 / 转阶段用）。
    /// </summary>
    public static async Task DonQuixote_GrantAll(PlayerChoiceContext DonQuixote_ctx, Creature DonQuixote_boss)
    {
        if (DonQuixote_boss == null)
        {
            return;
        }

        foreach (DonQuixoteArrowColor DonQuixote_color in DonQuixote_AllColors)
        {
            await DonQuixote_Grant(DonQuixote_ctx, DonQuixote_boss, DonQuixote_color);
        }
    }

    public static async Task DonQuixote_Grant(
        PlayerChoiceContext DonQuixote_ctx,
        Creature DonQuixote_boss,
        DonQuixoteArrowColor DonQuixote_color)
    {
        if (DonQuixote_boss == null)
        {
            return;
        }

        // 已经有这支箭就不再加：箭是「一支一次性弹药」，重复 Grant 会让同一颜色出现两次，
        // 消耗一次之后还能再消耗一次 —— 目标身上就会莫名叠两支同色的扎穿。
        if (DonQuixote_Has(DonQuixote_boss, DonQuixote_color))
        {
            return;
        }

        // 同色的「0 层残骸」（消耗兜底归零、但还没被移除的实例）直接补回 1 层，
        // **不要再 Apply 一份**：同色出现两个实例时，消耗一次只吃得掉一个，
        // 另一份还在，扎穿就会在「巴里已经没有这种箭」的情况下继续叠。
        // 转阶段 GrantAll 补满四色时最容易撞上这种情况。
        PowerModel? DonQuixote_residue = DonQuixote_FindArrowPower(DonQuixote_boss, DonQuixote_color);
        if (DonQuixote_residue != null)
        {
            DonQuixote_residue.SetAmount(1, true);
            return;
        }

        switch (DonQuixote_color)
        {
            case DonQuixoteArrowColor.Red:
                await PowerCmd.Apply<DonQuixotePowerArrowRed>(
                    DonQuixote_ctx, DonQuixote_boss, 1m, DonQuixote_boss, null, false);
                break;
            case DonQuixoteArrowColor.White:
                await PowerCmd.Apply<DonQuixotePowerArrowWhite>(
                    DonQuixote_ctx, DonQuixote_boss, 1m, DonQuixote_boss, null, false);
                break;
            case DonQuixoteArrowColor.Black:
                await PowerCmd.Apply<DonQuixotePowerArrowBlack>(
                    DonQuixote_ctx, DonQuixote_boss, 1m, DonQuixote_boss, null, false);
                break;
            default:
                await PowerCmd.Apply<DonQuixotePowerArrowBlue>(
                    DonQuixote_ctx, DonQuixote_boss, 1m, DonQuixote_boss, null, false);
                break;
        }
    }

    /// <summary>
    /// 随机消耗一支箭矢，返回它的颜色；没有箭矢时返回 null。
    ///
    /// **联机同步**：随机源必须由调用方传入同步的 <c>Rng</c>（怪物自己的
    /// <see cref="MonsterModel.Rng"/>）。这里以前用的是 <c>Random.Shared</c>，
    /// 每端各自随机 —— 主机可能消耗黑箭、队友消耗白箭，
    /// 于是「巴里身上剩的箭矢」和「玩家身上挂的扎穿颜色」两端不一致，
    /// 敌方回合结束的 checksum 直接对不上，把队友踢出房间。
    /// </summary>
    public static async Task<DonQuixoteArrowColor?> DonQuixote_ConsumeRandom(
        PlayerChoiceContext DonQuixote_ctx,
        Creature DonQuixote_boss,
        Rng DonQuixote_rng = null)
    {
        List<DonQuixoteArrowColor> DonQuixote_present = DonQuixote_Present(DonQuixote_boss);
        if (DonQuixote_present.Count == 0)
        {
            return null;
        }

        // 没有同步随机源时退化成「永远取第一支」：至少两端一致，不会再分歧。
        int DonQuixote_index = DonQuixote_rng != null
            ? DonQuixote_rng.NextInt(DonQuixote_present.Count)
            : 0;

        DonQuixoteArrowColor DonQuixote_color = DonQuixote_present[DonQuixote_index];

        // 把这个颜色的箭**全部**收掉，而不是只 Remove 找到的第一个。
        //
        // 实战日志里出现过「同一支红箭被消耗两次、目标身上叠了两支红」：
        // 只要 Remove 没吃干净（延迟结算 / 身上有重复实例），下一回合 Present 还能读到它，
        // 扎穿就会在「巴里已经没有这种箭」的情况下继续叠。
        Type DonQuixote_type = DonQuixote_ArrowPowerType(DonQuixote_color);

        foreach (PowerModel DonQuixote_candidate in DonQuixote_boss.Powers.ToList())
        {
            if (DonQuixote_candidate == null || DonQuixote_candidate.GetType() != DonQuixote_type)
            {
                continue;
            }

            try
            {
                await PowerCmd.Remove(DonQuixote_candidate);
            }
            catch (Exception DonQuixote_exception)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] consume arrow failed: " + DonQuixote_exception.Message, 0);
            }
        }

        // 兜底：Remove 没吃掉就强制归零（ShouldRemoveDueToAmount 会把它整条移除）。
        PowerModel? DonQuixote_left = DonQuixote_FindArrowPower(DonQuixote_boss, DonQuixote_color);

        if (DonQuixote_left != null)
        {
            DonQuixote_left.SetAmount(0, true);
        }

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] arrow consumed: " + DonQuixote_color
            + " remaining=[" + string.Join(",", DonQuixote_Present(DonQuixote_boss)) + "]", 0);

        return DonQuixote_color;
    }

    public static PowerModel DonQuixote_FindArrowPower(Creature DonQuixote_boss, DonQuixoteArrowColor DonQuixote_color)
    {
        if (DonQuixote_boss == null)
        {
            return null;
        }

        Type DonQuixote_type = DonQuixote_ArrowPowerType(DonQuixote_color);
        foreach (PowerModel DonQuixote_power in DonQuixote_boss.Powers)
        {
            if (DonQuixote_power != null && DonQuixote_power.GetType() == DonQuixote_type)
            {
                return DonQuixote_power;
            }
        }

        return null;
    }

    /// <summary>
    /// 把某个颜色对应的「扎穿」施加到目标身上。
    /// 已经带着同色扎穿时会**再加一层**（多插一支箭），阶段 2 就是靠这个叠加的。
    /// </summary>
    public static async Task DonQuixote_ApplyImpaled(
        PlayerChoiceContext DonQuixote_ctx,
        Creature DonQuixote_target,
        DonQuixoteArrowColor DonQuixote_color,
        Creature DonQuixote_applier)
    {
        if (DonQuixote_target == null || DonQuixote_target.IsDead)
        {
            return;
        }

        switch (DonQuixote_color)
        {
            case DonQuixoteArrowColor.Red:
                await PowerCmd.Apply<DonQuixotePowerImpaledRed>(
                    DonQuixote_ctx, DonQuixote_target, 1m, DonQuixote_applier, null, false);
                break;
            case DonQuixoteArrowColor.White:
                await PowerCmd.Apply<DonQuixotePowerImpaledWhite>(
                    DonQuixote_ctx, DonQuixote_target, 1m, DonQuixote_applier, null, false);
                break;
            case DonQuixoteArrowColor.Black:
                await PowerCmd.Apply<DonQuixotePowerImpaledBlack>(
                    DonQuixote_ctx, DonQuixote_target, 1m, DonQuixote_applier, null, false);
                break;
            default:
                await PowerCmd.Apply<DonQuixotePowerImpaledBlue>(
                    DonQuixote_ctx, DonQuixote_target, 1m, DonQuixote_applier, null, false);
                break;
        }
    }
}

/// <summary>
/// 箭矢_红：白月骑士的弹药（红色）。
/// </summary>
public sealed class DonQuixotePowerArrowRed : DonQuixotePowerArrowBase
{
    public override string CustomIconPath => "res://DonQuixote/images/powers/arrow_red.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/arrow_red_big.png";
}

/// <summary>
/// 箭矢_白：白月骑士的弹药（白色）。
/// </summary>
public sealed class DonQuixotePowerArrowWhite : DonQuixotePowerArrowBase
{
    public override string CustomIconPath => "res://DonQuixote/images/powers/arrow_white.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/arrow_white_big.png";
}

/// <summary>
/// 箭矢_黑：白月骑士的弹药（黑色）。
/// </summary>
public sealed class DonQuixotePowerArrowBlack : DonQuixotePowerArrowBase
{
    public override string CustomIconPath => "res://DonQuixote/images/powers/arrow_black.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/arrow_black_big.png";
}

/// <summary>
/// 箭矢_蓝：白月骑士的弹药（蓝色）。
/// </summary>
public sealed class DonQuixotePowerArrowBlue : DonQuixotePowerArrowBase
{
    public override string CustomIconPath => "res://DonQuixote/images/powers/arrow_blue.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/arrow_blue_big.png";
}

/// <summary>
/// 箭矢的公共形态：只是一个资源标记，最高 1 层、不可被驱散。
/// </summary>
public abstract class DonQuixotePowerArrowBase : ModPowerTemplate
{
    public override PowerType Type => PowerType.None;

    public override PowerStackType StackType => PowerStackType.Single;

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => true;
}

/// <summary>
/// 标记「这一段伤害是扎穿_箭矢_红自己追打出来的」。
///
/// 红箭的追打走普通伤害管线，会再触发其它扎穿的 <c>AfterDamageReceived</c>：
/// 蓝箭会因此额外扣 10 点生命上限、白箭会把它凑进「单次 &gt; 20 点损失」的判定。
/// 追打只是红箭效果的延伸，不算玩家「新受到的一次伤害」，所以打上标记让蓝/白跳过。
/// </summary>
internal static class DonQuixoteArrowHitState
{
    private static readonly HashSet<Creature> DonQuixote_Hitting = new HashSet<Creature>();

    internal static void DonQuixote_Begin(Creature DonQuixote_creature)
    {
        if (DonQuixote_creature != null)
        {
            DonQuixote_Hitting.Add(DonQuixote_creature);
        }
    }

    internal static void DonQuixote_End(Creature DonQuixote_creature)
    {
        if (DonQuixote_creature != null)
        {
            DonQuixote_Hitting.Remove(DonQuixote_creature);
        }
    }

    internal static bool DonQuixote_IsArrowHit(Creature DonQuixote_creature) =>
        DonQuixote_creature != null && DonQuixote_Hitting.Contains(DonQuixote_creature);
}

/// <summary>
/// 标记「白月骑士这一发箭刚扎上去的那支箭」。
///
/// <para>射箭的顺序是 <c>抽弹药 → 把扎穿扎到目标身上 → 结算这一发的伤害</c>。
/// 必须先扎箭再打伤害：这一发要是直接把人打死，箭得已经在他身上，
/// 死亡时 <c>AfterDeath</c> 才收得到、才谈得上「返箭」；
/// 反过来（先伤害后扎箭）打死人时那支箭没有宿主，就等于凭空蒸发了。</para>
///
/// <para>但这支刚扎上去的箭**不该响应它自己被射出去的那一下伤害**：否则意图写着 30 点，
/// 实际会变成 30 再加红箭追打 10 / 蓝箭当场扣生命上限 / 白箭把这一段凑进判定，
/// 数值和意图对不上。所以这一发伤害期间给目标打标记，扎穿看到标记直接跳过。</para>
/// </summary>
internal static class DonQuixoteFreshImpaleState
{
    // 按「谁 + 哪个颜色」记：只让这一发刚扎上去的那支箭跳过，
    // 目标身上原先插着的别的颜色的箭照常响应这一发伤害。
    private static readonly Dictionary<Creature, HashSet<DonQuixoteArrowColor>> DonQuixote_Fresh =
        new Dictionary<Creature, HashSet<DonQuixoteArrowColor>>();

    internal static void DonQuixote_Begin(Creature DonQuixote_creature, DonQuixoteArrowColor DonQuixote_color)
    {
        if (DonQuixote_creature == null)
        {
            return;
        }

        if (!DonQuixote_Fresh.TryGetValue(DonQuixote_creature, out HashSet<DonQuixoteArrowColor> DonQuixote_set))
        {
            DonQuixote_set = new HashSet<DonQuixoteArrowColor>();
            DonQuixote_Fresh[DonQuixote_creature] = DonQuixote_set;
        }

        DonQuixote_set.Add(DonQuixote_color);
    }

    internal static void DonQuixote_End(Creature DonQuixote_creature, DonQuixoteArrowColor DonQuixote_color)
    {
        if (DonQuixote_creature == null
            || !DonQuixote_Fresh.TryGetValue(DonQuixote_creature, out HashSet<DonQuixoteArrowColor> DonQuixote_set))
        {
            return;
        }

        DonQuixote_set.Remove(DonQuixote_color);

        if (DonQuixote_set.Count == 0)
        {
            DonQuixote_Fresh.Remove(DonQuixote_creature);
        }
    }

    internal static bool DonQuixote_IsFresh(Creature DonQuixote_creature, DonQuixoteArrowColor DonQuixote_color)
    {
        return DonQuixote_creature != null
            && DonQuixote_Fresh.TryGetValue(DonQuixote_creature, out HashSet<DonQuixoteArrowColor> DonQuixote_set)
            && DonQuixote_set.Contains(DonQuixote_color);
    }
}

/// <summary>
/// 扎穿_箭矢_X 的公共形态：扎在玩家身上的箭。
/// 视觉上直接复用原版愚者的「扎穿的箭矢」（<c>vfx/impaled_arrow_vfx</c>）。
///
/// **层数 = 插在身上的箭的支数**：阶段 2 会重复射箭，同一名玩家身上可以叠到 2 支以上，
/// 每支箭各自结算一次追加效果，所以这里用 <see cref="PowerStackType.Counter"/> 而不是 Single。
/// </summary>
public abstract class DonQuixotePowerImpaledBase : ModPowerTemplate
{
    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    protected abstract DonQuixoteArrowColor DonQuixote_Color { get; }

    /// <summary>
    /// 颜色对外的只读出口：表现层（箭矢特效对账）要按颜色补箭，但它拿不到 protected 成员。
    /// </summary>
    public DonQuixoteArrowColor DonQuixote_ColorValue => DonQuixote_Color;

    /// <summary>
    /// 身上插着几支这个颜色的箭（至少算 1，避免异常状态下 Amount 为 0 时效果全灭）。
    /// </summary>
    protected int DonQuixote_Arrows => Math.Max(1, Amount);

    /// <summary>
    /// 这一次伤害是不是「流血结算」打出来的。
    /// 流血不触发扎穿_箭矢的追加效果（否则每跳一次流血就会连锁触发一整轮箭矢效果）。
    /// </summary>
    protected bool DonQuixote_IsBleedHit =>
        DonQuixoteBleedHitState.DonQuixote_IsBleedHit(Owner);

    /// <summary>
    /// 这一段伤害是不是「刚把这支箭扎上去的那一发」打出来的。
    /// 是的话这支箭跳过结算：它还没来得及生效，不该反过来放大/追打把它射出去的那一下。
    /// </summary>
    protected bool DonQuixote_IsFreshImpale =>
        DonQuixoteFreshImpaleState.DonQuixote_IsFresh(Owner, DonQuixote_Color);

    public override async Task AfterApplied(Creature applier, CardModel cardSource)
    {
        // 复用原版扎穿箭矢特效：箭插在角色身上，移除时飞回去。
        DonQuixoteWhiteMoonImpaledVfx.DonQuixote_Sync(Owner, this, DonQuixote_Color, DonQuixote_Arrows);
        await Task.CompletedTask;
    }

    /// <summary>
    /// 再挨一支同色的箭（层数 +1）时 <c>AfterApplied</c> **不会**再跑
    /// （<c>PowerCmd.ModifyAmount</c> 只改数值），所以视觉补箭挂在这里。
    /// </summary>
    public override Task AfterPowerAmountChanged(
        PlayerChoiceContext choiceContext,
        PowerModel power,
        decimal amount,
        Creature applier,
        CardModel cardSource)
    {
        if (ReferenceEquals(power, this) && Owner != null && !Owner.IsDead)
        {
            DonQuixoteWhiteMoonImpaledVfx.DonQuixote_Sync(Owner, this, DonQuixote_Color, DonQuixote_Arrows);
        }

        return Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        DonQuixoteWhiteMoonImpaledVfx.DonQuixote_Detach(oldOwner, this);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 玩家死亡时，把这一支箭交回给白月骑士。
    /// </summary>
    public override async Task AfterDeath(
        PlayerChoiceContext choiceContext,
        Creature creature,
        CardModel source,
        bool wasRemovalPrevented,
        float deathAnimLength)
    {
        if (creature == null || Owner == null || !ReferenceEquals(creature, Owner))
        {
            return;
        }

        // 死亡被挡下来（凤凰羽毛 / 复活之类）时人还活着，箭不该还回去。
        if (wasRemovalPrevented)
        {
            return;
        }

        Creature DonQuixote_boss = DonQuixoteWhiteMoonRules.DonQuixote_FindBoss(Owner);
        if (DonQuixote_boss == null || DonQuixote_boss.IsDead)
        {
            return;
        }

        // **不要复用死亡流程传进来的 choiceContext**：那时玩家已经在做死亡处理，
        // 这个 context 可能已结束 / 被取消，PowerCmd.Apply 会直接抛掉，
        // 表现就是「死了不返箭」。自己开一个干净的、走完即弃的 context。
        PlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

        await DonQuixoteWhiteMoonArrows.DonQuixote_Grant(DonQuixote_ctx, DonQuixote_boss, DonQuixote_Color);

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] arrow returned: " + DonQuixote_Color
            + " from " + Owner.Name
            + " remaining=[" + string.Join(",", DonQuixoteWhiteMoonArrows.DonQuixote_Present(DonQuixote_boss)) + "]", 0);

        // 文档：重新获得箭矢就回到「使用箭矢的意图」，不等下一轮轮转。
        //
        // **但这里不能直接 SetMoveImmediate**：死亡通常发生在巴里的射箭行动内部，
        // 行动还没跑完就去改状态机的当前状态，会把正在执行的行动和「下一动」搅在一起，
        // 严重时整场战斗推不动（卡住）。
        // 改成只记一笔，由玩家回合开始时的 DonQuixote_PreselectDuelTarget 在安全时机切换。
        if (DonQuixote_boss.Monster is DonQuixote.Monsters.DonQuixoteWhiteMoonKnight DonQuixote_knight)
        {
            DonQuixote_knight.DonQuixote_ArrowSwitchPending = true;
        }
    }
}

/// <summary>
/// 扎穿_箭矢_红：每受到伤害追打 10 点，并叠 1 级 1 层流血。
/// </summary>
public sealed class DonQuixotePowerImpaledRed : DonQuixotePowerImpaledBase
{
    public const int DonQuixote_ExtraDamage = 10;

    private static readonly HashSet<Creature> DonQuixote_InFlight = new HashSet<Creature>();

    protected override DonQuixoteArrowColor DonQuixote_Color => DonQuixoteArrowColor.Red;

    public override string CustomIconPath => "res://DonQuixote/images/powers/impaled_red.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/impaled_red_big.png";

    public override async Task AfterDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature dealer,
        CardModel source)
    {
        if (Owner == null || Owner.IsDead || target == null || !ReferenceEquals(target, Owner))
        {
            return;
        }

        // 流血造成的那一段伤害不触发箭矢效果。
        if (DonQuixote_IsBleedHit || DonQuixote_IsFreshImpale)
        {
            return;
        }

        if (result == null || result.UnblockedDamage <= 0)
        {
            return;
        }

        // 自己追加的那一段不再连锁触发。
        if (!DonQuixote_InFlight.Add(Owner))
        {
            return;
        }

        try
        {
            // 追打这一段不算「玩家新受到的一次伤害」，其它颜色的箭矢不跟着触发。
            DonQuixoteArrowHitState.DonQuixote_Begin(Owner);
            try
            {
                // 每支箭各追打一次：插着 2 支红箭就追打 20 点。
                await CreatureCmd.Damage(
                    choiceContext, Owner, DonQuixote_ExtraDamage * DonQuixote_Arrows,
                    ValueProp.Unblockable, dealer, null, (CardPlay)null);
            }
            finally
            {
                DonQuixoteArrowHitState.DonQuixote_End(Owner);
            }

            // 「1级1层流血」也是每支箭一份。
            await DonQuixoteBloodMagic.DonQuixote_ApplyBleed(
                choiceContext, Owner, dealer, null, 1, DonQuixote_Arrows);
        }
        finally
        {
            DonQuixote_InFlight.Remove(Owner);
        }
    }
}

/// <summary>
/// 扎穿_箭矢_白：单次超过 20 点生命损失时叠加 20 层精神损伤。
/// </summary>
public sealed class DonQuixotePowerImpaledWhite : DonQuixotePowerImpaledBase
{
    public const int DonQuixote_Threshold = 20;

    public const int DonQuixote_MindDamage = 20;

    protected override DonQuixoteArrowColor DonQuixote_Color => DonQuixoteArrowColor.White;

    public override string CustomIconPath => "res://DonQuixote/images/powers/impaled_white.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/impaled_white_big.png";

    public override async Task AfterDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature dealer,
        CardModel source)
    {
        if (Owner == null || Owner.IsDead || target == null || !ReferenceEquals(target, Owner))
        {
            return;
        }

        // 流血造成的那一段伤害不触发箭矢效果。
        if (DonQuixote_IsBleedHit || DonQuixote_IsFreshImpale)
        {
            return;
        }

        // 红箭追打出来的那一段不参与白箭的「单次 > 20 点生命损失」判定
        // （阶段2 两支箭同时插在身上时，它会把阈值凑满导致连续叠精神裂痕）。
        if (DonQuixoteArrowHitState.DonQuixote_IsArrowHit(Owner))
        {
            return;
        }

        if (result == null || result.UnblockedDamage <= DonQuixote_Threshold)
        {
            return;
        }

        await DonQuixoteWhiteMoonMind.DonQuixote_Add(
            choiceContext, Owner, DonQuixote_MindDamage * DonQuixote_Arrows);
    }
}

/// <summary>
/// 扎穿_箭矢_黑：回合结束时随机消耗 3 张手牌，叠 10 层精神损伤。
/// </summary>
public sealed class DonQuixotePowerImpaledBlack : DonQuixotePowerImpaledBase
{
    public const int DonQuixote_CardsPerTurn = 3;

    public const int DonQuixote_MindDamage = 10;

    protected override DonQuixoteArrowColor DonQuixote_Color => DonQuixoteArrowColor.Black;

    public override string CustomIconPath => "res://DonQuixote/images/powers/impaled_black.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/impaled_black_big.png";

    /// <summary>
    /// 用 <c>BeforeSideTurnEnd</c> 而不是 <c>AfterSideTurnEnd</c>：
    /// 原版 <c>CombatManager.AfterAllPlayersReadyToBeginEnemyTurn</c> 里
    /// <c>FlushPlayerHand</c>（弃掉/保留手牌）跑在 <c>Hook.AfterSideTurnEnd</c> **之前**，
    /// 等到 AfterSideTurnEnd 时手牌已经空了，永远抓不到 3 张牌可以消耗。
    /// BeforeSideTurnEnd 在 DoTurnEnd 与洗牌之前，手牌完整。
    /// </summary>
    public override async Task BeforeSideTurnEnd(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (Owner == null || Owner.IsDead || side != CombatSide.Player)
        {
            return;
        }

        if (participants == null || !participants.Contains(Owner))
        {
            return;
        }

        Player DonQuixote_player = Owner.Player;
        if (DonQuixote_player == null)
        {
            return;
        }

        CardPile DonQuixote_hand = PileType.Hand.GetPile(DonQuixote_player);
        if (DonQuixote_hand != null)
        {
            // 联机同步：消耗哪几张手牌必须两端一致，否则敌方回合结束时状态对不上。
            Rng DonQuixote_rng = DonQuixote_player.RunState?.Rng?.CombatCardSelection;

            List<CardModel> DonQuixote_pool = DonQuixote_hand.Cards
                .Where(DonQuixote_card => DonQuixote_card != null)
                .ToList();

            for (int DonQuixote_i = 0;
                DonQuixote_i < DonQuixote_CardsPerTurn * DonQuixote_Arrows && DonQuixote_pool.Count > 0;
                DonQuixote_i++)
            {
                int DonQuixote_index = DonQuixote_rng != null
                    ? DonQuixote_rng.NextInt(DonQuixote_pool.Count)
                    : 0;

                CardModel DonQuixote_pick = DonQuixote_pool[DonQuixote_index];
                DonQuixote_pool.RemoveAt(DonQuixote_index);
                await CardCmd.Exhaust(choiceContext, DonQuixote_pick, false);
            }
        }

        await DonQuixoteWhiteMoonMind.DonQuixote_Add(
            choiceContext, Owner, DonQuixote_MindDamage * DonQuixote_Arrows);
    }
}

/// <summary>
/// 扎穿_箭矢_蓝：每次掉血降低 10 点最大生命。
/// </summary>
public sealed class DonQuixotePowerImpaledBlue : DonQuixotePowerImpaledBase
{
    public const int DonQuixote_MaxHpLoss = 10;

    protected override DonQuixoteArrowColor DonQuixote_Color => DonQuixoteArrowColor.Blue;

    /// <summary>
    /// <c>CreatureCmd.LoseMaxHp</c> 在「当前生命 &gt; 新上限」时会顺带扣一次血，
    /// 那一段伤害又会走回本方法，不挡住就会自己套自己直到把玩家磨死。
    /// </summary>
    private static readonly HashSet<Creature> DonQuixote_InFlight = new HashSet<Creature>();

    public override string CustomIconPath => "res://DonQuixote/images/powers/impaled_blue.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/impaled_blue_big.png";

    public override async Task AfterDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature dealer,
        CardModel source)
    {
        if (Owner == null || Owner.IsDead || target == null || !ReferenceEquals(target, Owner))
        {
            return;
        }

        // 流血造成的那一段伤害不触发箭矢效果。
        if (DonQuixote_IsBleedHit || DonQuixote_IsFreshImpale)
        {
            return;
        }

        // 红箭追打出来的那一段也不扣生命上限（那一下不算玩家新受到的伤害）。
        if (DonQuixoteArrowHitState.DonQuixote_IsArrowHit(Owner))
        {
            return;
        }

        if (result == null || result.UnblockedDamage <= 0)
        {
            return;
        }

        // 由「掉上限」带出来的那一段伤害不再连锁。
        if (!DonQuixote_InFlight.Add(Owner))
        {
            return;
        }

        try
        {
            // 每支箭各扣一次上限：插着 2 支蓝箭就是 -20。
            await CreatureCmd.LoseMaxHp(
                choiceContext, Owner, DonQuixote_MaxHpLoss * DonQuixote_Arrows, null);
        }
        catch (Exception DonQuixote_Exception)
        {
            // 钩子里抛异常会让整段回合循环中断（战斗卡死），这里只记日志。
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] impaled_blue lose max hp failed: " + DonQuixote_Exception.Message, 0);
        }
        finally
        {
            DonQuixote_InFlight.Remove(Owner);
        }
    }
}

/// <summary>
/// 情感等级：本场战斗里累计造成 / 受到 50 点伤害提升 1 级，最高 5 级。
/// 每级让能量上限与回合开始抽牌数 +1、受到的伤害 +10%。
/// </summary>
public sealed class DonQuixotePowerEmotionLevel : ModPowerTemplate, DonQuixote_IAmountIconPower
{
    public const int DonQuixote_MaxLevel = 5;

    public const int DonQuixote_DamagePerLevel = 50;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>
    /// 图标按层数换：0~5 级各有一张（0 级是战斗开始的初始状态，1~5 级带罗马数字）。
    /// </summary>
    private int DonQuixote_IconLevel => Math.Clamp(Amount, 0, DonQuixote_MaxLevel);

    private string DonQuixote_IconKey => "emotion_level_" + DonQuixote_IconLevel;

    public override string CustomIconPath =>
        "res://DonQuixote/images/powers/" + DonQuixote_IconKey + ".png";

    public override string CustomBigIconPath =>
        "res://DonQuixote/images/powers/" + DonQuixote_IconKey + "_big.png";

    /// <summary>
    /// 硬上限 5 级：噩梦的拉曼却领的翻倍、其它叠加都不能把它顶到 6 级以上
    ///（超出上限后 <c>Math.Min(Amount, MaxLevel)</c> 之外的地方还会按真实层数出图 / 出效果）。
    /// 只拦「加」，精神裂痕的降级是减法，原样放过。
    /// </summary>
    public override bool TryModifyPowerAmountReceived(
        PowerModel DonQuixote_canonicalPower,
        Creature DonQuixote_target,
        decimal DonQuixote_amount,
        Creature? DonQuixote_applier,
        out decimal DonQuixote_modifiedAmount)
    {
        DonQuixote_modifiedAmount = DonQuixote_amount;

        if (DonQuixote_amount <= 0m || DonQuixote_canonicalPower is not DonQuixotePowerEmotionLevel)
        {
            return false;
        }

        decimal DonQuixote_room = DonQuixote_MaxLevel - Amount;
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

    public Texture2D DonQuixote_AmountIcon =>
        ResourceLoader.Load<Texture2D>(CustomIconPath, null, ResourceLoader.CacheMode.Reuse);

    public Texture2D DonQuixote_AmountBigIcon =>
        ResourceLoader.Load<Texture2D>(CustomBigIconPath, null, ResourceLoader.CacheMode.Reuse);

    /// <summary>
    /// 距离下一级还差多少伤害。
    /// </summary>
    private decimal DonQuixote_Progress;

    /// <summary>
    /// 本回合是否已经升过级。每回合最多只能提升 1 级，超出的伤害累到下回合。
    /// </summary>
    private bool DonQuixote_LeveledThisTurn;

    private decimal DonQuixote_DamageBonusPerLevel => 0.10m;

    /// <summary>
    /// 玩家回合开始时清掉「本回合已升级」的标记。
    /// </summary>
    public override Task BeforeSideTurnStart(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (side == CombatSide.Player && participants != null && participants.Contains(Owner))
        {
            DonQuixote_LeveledThisTurn = false;
        }

        return Task.CompletedTask;
    }

    private async Task DonQuixote_Accumulate(PlayerChoiceContext DonQuixote_ctx, decimal DonQuixote_amount)
    {
        if (Owner == null || Owner.IsDead || DonQuixote_amount <= 0m || Amount >= DonQuixote_MaxLevel)
        {
            return;
        }

        DonQuixote_Progress += DonQuixote_amount;

        while (DonQuixote_Progress >= DonQuixote_DamagePerLevel && Amount < DonQuixote_MaxLevel)
        {
            // 一回合最多升 1 级：进度留着不动，下回合开局后再继续结算。
            if (DonQuixote_LeveledThisTurn)
            {
                break;
            }

            DonQuixote_Progress -= DonQuixote_DamagePerLevel;
            DonQuixote_LeveledThisTurn = true;

            await PowerCmd.Apply<DonQuixotePowerEmotionLevel>(
                DonQuixote_ctx, Owner, 1m, Owner, null, true);
        }
    }

    public override async Task AfterDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature dealer,
        CardModel source)
    {
        if (result == null || target == null || Owner == null || !ReferenceEquals(target, Owner))
        {
            return;
        }

        await DonQuixote_Accumulate(choiceContext, result.TotalDamage);
    }

    public override async Task AfterDamageGiven(
        PlayerChoiceContext choiceContext,
        Creature dealer,
        DamageResult result,
        ValueProp props,
        Creature target,
        CardModel source)
    {
        if (result == null || dealer == null || Owner == null || !ReferenceEquals(dealer, Owner))
        {
            return;
        }

        await DonQuixote_Accumulate(choiceContext, result.TotalDamage);
    }

    /// <summary>
    /// 每级让「能量上限」+1。
    /// 不要用 ModifyEnergyGain —— 那改的是「每次获得能量时 +N」，
    /// 药水 / 遗物 / 额外回能也会被一起放大，和文档的「能量上限」不是一回事。
    /// </summary>
    public override decimal ModifyMaxEnergy(Player player, decimal amount)
    {
        if (player == null || Owner == null || Owner.Player != player)
        {
            return amount;
        }

        return amount + Math.Min(Amount, DonQuixote_MaxLevel);
    }

    public override decimal ModifyHandDraw(Player player, decimal count)
    {
        if (player == null || Owner == null || Owner.Player != player)
        {
            return count;
        }

        return count + Math.Min(Amount, DonQuixote_MaxLevel);
    }

    public override decimal ModifyDamageMultiplicative(
        Creature target,
        decimal amount,
        ValueProp props,
        Creature dealer,
        CardModel cardSource,
        CardPlay cardPlay)
    {
        if (target == null || Owner == null || !ReferenceEquals(target, Owner))
        {
            return 1m;
        }

        // 只放大「受到伤害」，自伤（流血之类打自己）不在这里翻倍。
        if (dealer != null && ReferenceEquals(dealer, Owner))
        {
            return 1m;
        }

        decimal DonQuixote_level = Math.Min(Amount, DonQuixote_MaxLevel);
        return 1m + DonQuixote_DamageBonusPerLevel * DonQuixote_level;
    }
}

/// <summary>
/// 精神裂痕：精神损伤的容器，最高 50 层。
/// 10 易损 / 20 虚弱 / 30 烟雾 / 40 临时力量 -5 / 50 眩晕并在回合结束清空。
/// </summary>
public sealed class DonQuixotePowerMindScar : ModPowerTemplate
{
    public const int DonQuixote_Max = 50;

    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    public override string CustomIconPath => "res://DonQuixote/images/powers/mind_scar.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/mind_scar_big.png";

    public override async Task BeforeSideTurnStart(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner == null || Owner.IsDead || side != CombatSide.Player)
        {
            return;
        }

        if (participants == null || !participants.Contains(Owner))
        {
            return;
        }

        if (Amount >= 10)
        {
            await PowerCmd.Apply<VulnerablePower>(choiceContext, Owner, 1m, Owner, null, false);
        }

        if (Amount >= 20)
        {
            await PowerCmd.Apply<WeakPower>(choiceContext, Owner, 1m, Owner, null, false);
        }

        if (Amount >= 30)
        {
            // 用自家的「烟雾弥漫」而不是原版 SmoggyPower：原版那个只会清手牌附魔，
            // 自己永远不会消失（精神裂痕没了还挂着，一直限制出技能牌）。
            await PowerCmd.Apply<DonQuixotePowerMindSmog>(choiceContext, Owner, 1m, Owner, null, false);
        }

        if (Amount >= 40)
        {
            // 「临时力量 -5」：原版 TemporaryStrengthPower 是抽象基类，ModelDb 里没有它的实例
            // （直接 Apply 会抛 KeyNotFoundException: POWER.TEMPORARY_STRENGTH_POWER），
            // 所以用自己的回合结束自动恢复实现。
            await PowerCmd.Apply<DonQuixotePowerMindStrengthDown>(
                choiceContext, Owner, DonQuixotePowerMindStrengthDown.DonQuixote_StrengthLoss,
                Owner, null, false);
        }

        if (Amount >= DonQuixote_Max)
        {
            // 文档里的「眩晕」= 仪式兽（CeremonialBeast）给的那一层 RingingPower：
            // 它给手牌挂 Ringing 附魔、限制出牌，并在回合结束时自己移除。
            await PowerCmd.Apply<RingingPower>(choiceContext, Owner, 1m, Owner, null, false);
        }
    }

    public override async Task AfterSideTurnEnd(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (Owner == null || side != CombatSide.Player || Amount < DonQuixote_Max)
        {
            return;
        }

        if (participants != null && !participants.Contains(Owner))
        {
            return;
        }

        // 满 50 层：回合结束清空精神损伤，并掉 1 级情感等级（可以掉到 0 级）。
        DonQuixotePowerEmotionLevel DonQuixote_emotion =
            DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerEmotionLevel>(Owner);

        if (DonQuixote_emotion != null && DonQuixote_emotion.Amount > 0)
        {
            await PowerCmd.Decrement(DonQuixote_emotion);
        }

        await PowerCmd.Remove(this);
    }
}

/// <summary>
/// 精神裂痕 30 层给的「烟雾弥漫」（同名同效果，但会自己到期）。
///
/// 为什么不用原版 <c>SmoggyPower</c>：它只在玩家回合结束时清掉手牌上的 Smog 附魔，
/// **自己永远不消失**。于是精神裂痕掉到 30 层以下、或者满 50 层被清空之后，
/// 烟雾还挂在身上，玩家会一直以为「没精神裂痕了还在限制出技能牌」。
/// 所以这里用自家实现：效果照抄原版（打技能牌 → 给其余技能挂 Smog 附魔，
/// 附魔牌不可打出，回合结束清附魔），另外加一条「回合开始检查精神裂痕，不达标就自我移除」。
/// </summary>
public sealed class DonQuixotePowerMindSmog : ModPowerTemplate
{
    /// <summary>
    /// 精神裂痕达到这个层数才允许本状态存在（与施加阈值一致）。
    /// </summary>
    public const int DonQuixote_Threshold = 30;

    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Single;

    // 图标沿用原版烟雾弥漫的那张，视觉上和以前完全一致。
    public override string CustomIconPath => "res://images/powers/smoggy_power.png";

    public override string CustomBigIconPath => "res://images/powers/smoggy_power.png";

    /// <summary>
    /// 回合开始时检查：精神裂痕不存在、或层数低于阈值，就自己消失。
    /// </summary>
    public override async Task BeforeSideTurnStart(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner == null || Owner.IsDead || side != CombatSide.Player)
        {
            return;
        }

        if (participants == null || !participants.Contains(Owner))
        {
            return;
        }

        DonQuixotePowerMindScar DonQuixote_scar =
            DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerMindScar>(Owner);

        if (DonQuixote_scar != null && DonQuixote_scar.Amount >= DonQuixote_Threshold)
        {
            return;
        }

        await PowerCmd.Remove(this);
    }

    /// <summary>
    /// 打出一张技能牌后，给其余所有技能牌挂 1 层 Smog（不可打出）。
    /// </summary>
    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner == null || cardPlay == null || cardPlay.Card == null || cardPlay.Card.Owner == null)
        {
            return;
        }

        if (cardPlay.Card.Owner.Creature != Owner || cardPlay.Card.Type != CardType.Skill)
        {
            return;
        }

        Player DonQuixote_player = Owner.Player;
        if (DonQuixote_player == null || DonQuixote_player.PlayerCombatState == null)
        {
            return;
        }

        Flash();

        foreach (CardModel DonQuixote_card in DonQuixote_player.PlayerCombatState.AllCards)
        {
            if (DonQuixote_card.Type == CardType.Skill && DonQuixote_card.Affliction == null)
            {
                await CardCmd.Afflict<Smog>(DonQuixote_card, 1m);
            }
        }
    }

    /// <summary>
    /// 本回合已经打过技能牌时，新进场的技能牌同样挂 Smog。
    /// </summary>
    public override async Task AfterCardEnteredCombat(CardModel card)
    {
        if (Owner == null || Owner.Player == null || card == null || card.Owner != Owner.Player)
        {
            return;
        }

        if (card.Affliction != null || card.Type != CardType.Skill)
        {
            return;
        }

        bool DonQuixote_playedSkill = CombatManager.Instance.History.CardPlaysStarted.Any(
            DonQuixote_entry => DonQuixote_entry.HappenedThisTurn(CombatState)
                && DonQuixote_entry.CardPlay.Card.Type == CardType.Skill
                && DonQuixote_entry.CardPlay.Player == Owner.Player);

        if (DonQuixote_playedSkill)
        {
            await CardCmd.Afflict<Smog>(card, 1m);
        }
    }

    /// <summary>
    /// 玩家回合结束：把手牌上的 Smog 附魔清掉（与原版一致）。
    /// </summary>
    public override Task AfterSideTurnEnd(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IEnumerable<Creature> participants)
    {
        DonQuixote_ClearSmog();
        return Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        DonQuixote_ClearSmog(oldOwner);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 挂着 Smog 附魔的牌不能打出（原版 SmoggyPower 的核心效果）。
    /// </summary>
    public override bool ShouldPlay(CardModel card, AutoPlayType autoPlayType)
    {
        if (card == null || Owner == null || Owner.Player == null || card.Owner != Owner.Player)
        {
            return true;
        }

        return card.Affliction is not Smog;
    }

    private void DonQuixote_ClearSmog(Creature DonQuixote_who = null)
    {
        try
        {
            Player DonQuixote_player = (DonQuixote_who ?? Owner)?.Player;
            IEnumerable<CardModel> DonQuixote_cards =
                DonQuixote_player?.PlayerCombatState?.AllCards ?? Array.Empty<CardModel>();

            foreach (CardModel DonQuixote_card in DonQuixote_cards)
            {
                if (DonQuixote_card.Affliction is Smog)
                {
                    CardCmd.ClearAffliction(DonQuixote_card);
                }
            }
        }
        catch (Exception)
        {
        }
    }
}

/// <summary>
/// 精神裂痕 40 层：回合开始时 −5 力量，回合结束时原数还回去（等价原版的「临时力量」）。
///
/// 为什么不用原版 <c>TemporaryStrengthPower</c>：它是抽象基类，ModelDb 里没有对应实例，
/// 直接 <c>PowerCmd.Apply&lt;TemporaryStrengthPower&gt;</c> 会抛
/// <c>KeyNotFoundException: POWER.TEMPORARY_STRENGTH_POWER</c>（整个回合循环会因此死掉）；
/// 而它的具体子类都把标题绑死在某张卡 / 药水上。
/// </summary>
public sealed class DonQuixotePowerMindStrengthDown : ModPowerTemplate
{
    public const int DonQuixote_StrengthLoss = 5;

    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override string CustomIconPath => "res://DonQuixote/images/powers/mind_scar.png";

    public override string CustomBigIconPath => "res://DonQuixote/images/powers/mind_scar_big.png";

    /// <summary>
    /// 挂上时立刻扣力量（Amount = 要扣的点数）。
    /// </summary>
    public override async Task AfterApplied(Creature applier, CardModel cardSource)
    {
        if (Owner == null || Owner.IsDead || Amount <= 0m)
        {
            return;
        }

        await PowerCmd.Apply<StrengthPower>(
            new ThrowingPlayerChoiceContext(), Owner, -Amount, Owner, null, true);
    }

    /// <summary>
    /// 玩家回合结束：把扣掉的力量原数还回去，然后自己消失。
    /// </summary>
    public override async Task AfterSideTurnEnd(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (Owner == null || Owner.IsDead)
        {
            return;
        }

        if (participants != null && !participants.Contains(Owner))
        {
            return;
        }

        await PowerCmd.Apply<StrengthPower>(choiceContext, Owner, Amount, Owner, null, true);
        await PowerCmd.Remove(this);
    }
}

/// <summary>
/// 精神损伤的入口：没有「精神裂痕」就挂一个，然后加层（上限 50）。
/// </summary>
public static class DonQuixoteWhiteMoonMind
{
    public static async Task DonQuixote_Add(
        PlayerChoiceContext DonQuixote_ctx,
        Creature DonQuixote_target,
        int DonQuixote_amount)
    {
        if (DonQuixote_target == null || DonQuixote_target.IsDead || DonQuixote_amount <= 0)
        {
            return;
        }

        DonQuixotePowerMindScar DonQuixote_scar =
            DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerMindScar>(DonQuixote_target);

        if (DonQuixote_scar == null)
        {
            int DonQuixote_initial = Math.Min(DonQuixote_amount, DonQuixotePowerMindScar.DonQuixote_Max);
            await PowerCmd.Apply<DonQuixotePowerMindScar>(
                DonQuixote_ctx, DonQuixote_target, DonQuixote_initial, DonQuixote_target, null, false);
            return;
        }

        int DonQuixote_room = DonQuixotePowerMindScar.DonQuixote_Max - DonQuixote_scar.Amount;
        if (DonQuixote_room <= 0)
        {
            return;
        }

        await PowerCmd.Apply<DonQuixotePowerMindScar>(
            DonQuixote_ctx, DonQuixote_target, Math.Min(DonQuixote_amount, DonQuixote_room),
            DonQuixote_target, null, false);
    }
}

/// <summary>
/// 「情感等级」允许停在 0 级。
///
/// 原版 <see cref="PowerModel.ShouldRemoveDueToAmount"/> 会把层数归零的状态直接移除，
/// 但情感等级**从 0 级开始**（0 级没有任何加成），所以 0 层必须也是一个合法状态。
/// 精神裂痕满 50 层降级时同样可能把它降到 0。
/// </summary>
[HarmonyPatch(typeof(PowerModel), nameof(PowerModel.ShouldRemoveDueToAmount))]
internal static class DonQuixoteEmotionLevelKeepZeroPatch
{
    [HarmonyPostfix]
    private static void Postfix(PowerModel __instance, ref bool __result)
    {
        if (__result && __instance is DonQuixotePowerEmotionLevel)
        {
            __result = false;
        }
    }
}
