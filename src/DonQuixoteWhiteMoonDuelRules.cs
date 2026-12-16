using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using DonQuixote.Powers;

namespace DonQuixote;

/// <summary>
/// 「白月骑士-决斗对象」的攻防隔离（效果.docx / powers.json 里那句 「场上有该状态时。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class DonQuixoteWhiteMoonDuelDamagePatch
{
    /// <summary>
    /// __2 = target，__3 = dealer，__4 = damage，__6 = cardSource，__7 = cardPlay。
    /// </summary>
    [HarmonyPrefix]
    private static void Prefix(Creature? __2, Creature? __3, ref decimal __4, CardModel? __6, CardPlay? __7)
    {
        if (__4 <= 0m)
        {
            return;
        }

        if (DonQuixoteWhiteMoonDuelRules.DonQuixote_Zeroed(__2, __3, __6, __7))
        {
            DonQuixoteWhiteMoonDuelRules.DonQuixote_Probe(
                "[DonQuixote] duel isolation: zeroed " + __4.ToString("0.#") + " from "
                + (__3 != null ? __3.GetType().Name : (__6 != null ? __6.GetType().Name : "unknown")));
            __4 = 0m;
        }
    }

    /// <summary>
    /// 收尾再兜一次：<see cref="Hook.ModifyDamage"/> 内部第一段会给「附魔」加 EnchantDamageAdditive。
    /// </summary>
    [HarmonyPostfix]
    private static void Postfix(
        Creature? __2, Creature? __3, CardModel? __6, CardPlay? __7, ref decimal __result)
    {
        if (__result <= 0m)
        {
            return;
        }

        if (DonQuixoteWhiteMoonDuelRules.DonQuixote_Zeroed(__2, __3, __6, __7))
        {
            __result = 0m;
        }
    }
}

/// <summary>
/// 「白月骑士」免疫眩晕（文档里写进了状态说明）：任何来源的眩晕都对巴里无效。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.CreatureCmd), nameof(MegaCrit.Sts2.Core.Commands.CreatureCmd.Stun),
    new[] { typeof(Creature), typeof(string) })]
internal static class DonQuixoteWhiteMoonStunPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Creature creature)
    {
        return !DonQuixoteWhiteMoonDuelRules.DonQuixote_IsWhiteMoonKnight(creature);
    }
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.CreatureCmd), nameof(MegaCrit.Sts2.Core.Commands.CreatureCmd.Stun),
    new[] { typeof(Creature), typeof(Func<IReadOnlyList<Creature>, Task>), typeof(string) })]
internal static class DonQuixoteWhiteMoonStunMovePatch
{
    [HarmonyPrefix]
    private static bool Prefix(Creature creature)
    {
        return !DonQuixoteWhiteMoonDuelRules.DonQuixote_IsWhiteMoonKnight(creature);
    }
}

/// <summary>
/// 判定：这一次伤害是不是应该被「白月骑士-决斗对象」压成 0。
/// </summary>
internal static class DonQuixoteWhiteMoonDuelRules
{
    /// <summary>
    /// 调试后门：为 true 时「白月骑士-决斗对象」的隔离规则整体失效。
    ///
    /// 只为控制台命令 <c>dq_damage</c> 服务（玩家没被点名时也能打出伤害，方便测锁血与回合截断），
    /// 用完必须还原。
    /// </summary>
    public static bool DonQuixote_BypassIsolation;

    public static bool DonQuixote_Zeroed(Creature? DonQuixote_target, Creature? DonQuixote_dealer)
    {
        return DonQuixote_Zeroed(DonQuixote_target, DonQuixote_dealer, null, null);
    }

    /// <summary>
    /// 同 <see cref="DonQuixote_Zeroed(Creature?,Creature?)"/>.
    /// </summary>
    public static bool DonQuixote_Zeroed(
        Creature? DonQuixote_target,
        Creature? DonQuixote_dealer,
        CardModel? DonQuixote_cardSource,
        CardPlay? DonQuixote_cardPlay)
    {
        if (DonQuixote_BypassIsolation)
        {
            return false;
        }

        try
        {
            Creature? DonQuixote_source = DonQuixote_dealer;
            if (DonQuixote_source == null)
            {
                DonQuixote_source = DonQuixote_cardPlay?.Player?.Creature
                    ?? DonQuixote_cardSource?.Owner?.Creature;
            }

            // 自己打自己（自伤 / 反噬）不归这条规则管。
            if (DonQuixote_target != null && ReferenceEquals(DonQuixote_target, DonQuixote_source))
            {
                return false;
            }

            Creature? DonQuixote_barry = null;
            if (DonQuixote_target != null && DonQuixote_IsWhiteMoonKnight(DonQuixote_target))
            {
                DonQuixote_barry = DonQuixote_target;
            }
            else if (DonQuixote_source != null && DonQuixote_IsWhiteMoonKnight(DonQuixote_source))
            {
                DonQuixote_barry = DonQuixote_source;
            }

            if (DonQuixote_barry == null)
            {
                return false;
            }

            // 文档：「白月骑士受到并对不带有白月骑士-决斗对象的对象攻击伤害-100%」。
            // 这条规则是白月骑士自身的中立 buff，**不取决于场上有没有人挂着标记**。
            // 旧版在这里加过一个「至少有一名玩家挂着标记，否则放行」的闸门，结果是：
            // 标记一被收走（旧时机写成了敌方回合结束 = 玩家整个回合都没有标记），
            // 任何人打巴里都是全额伤害 —— 也就是「减伤代码根本没生效」。
            // 「决斗对象」按人算，不按个体算：召唤物（宠物）自己不带标记，
            // 只要它的主人挂着标记，宠物就视为同样有标记 —— 攻守两个方向都适用。
            // 否则玩家召唤出来的东西打巴里永远被压成 0，而巴里也永远打不动它。
            if (ReferenceEquals(DonQuixote_source, DonQuixote_barry))
            {
                // 巴里出手：只打得中挂了标记的人（含其召唤物）。
                return DonQuixote_target != null
                    && !DonQuixote_Marked(DonQuixote_MarkHolder(DonQuixote_target));
            }

            // 巴里挨打：没有标记的人（含其召唤物）伤不到它。
            return DonQuixote_source != null
                && !DonQuixote_Marked(DonQuixote_MarkHolder(DonQuixote_source));
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool DonQuixote_IsWhiteMoonKnight(Creature DonQuixote_creature)
    {
        try
        {
            if (DonQuixote_creature == null)
            {
                return false;
            }

            if (DonQuixote_creature.Monster is Monsters.DonQuixoteWhiteMoonKnight)
            {
                return true;
            }

            // 兜底：某些战况下 Creature.Monster 可能是包装过的模型，类型匹配不上。
            string? DonQuixote_monsterName = DonQuixote_creature.Monster?.GetType().Name;
            if (DonQuixote_monsterName != null
                && DonQuixote_monsterName.IndexOf("WhiteMoonKnight", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerWhiteMoonKnight>(DonQuixote_creature) != null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 判定「决斗对象」时该看谁：召唤物（宠物）身上没有标记，按它的主人算。
    /// 自己身上就挂着标记的，直接用自己（不打折扣）。
    /// </summary>
    public static Creature? DonQuixote_MarkHolder(Creature? DonQuixote_creature)
    {
        if (DonQuixote_creature == null)
        {
            return null;
        }

        try
        {
            if (DonQuixote_Marked(DonQuixote_creature))
            {
                return DonQuixote_creature;
            }

            if (DonQuixote_creature.IsPet)
            {
                Creature? DonQuixote_owner = DonQuixote_creature.PetOwner?.Creature;
                if (DonQuixote_owner != null)
                {
                    return DonQuixote_owner;
                }
            }
        }
        catch (Exception)
        {
        }

        return DonQuixote_creature;
    }

    public static bool DonQuixote_Marked(Creature? DonQuixote_creature)
    {
        try
        {
            if (DonQuixote_creature == null)
            {
                return false;
            }

            return DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerWhiteMoonDuel>(DonQuixote_creature) != null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 场上（玩家侧）还有没有人挂着这个状态。
    /// </summary>
    public static bool DonQuixote_AnyMarked(Creature DonQuixote_context)
    {
        try
        {
            MegaCrit.Sts2.Core.Combat.ICombatState? DonQuixote_state = DonQuixote_context?.CombatState;
            if (DonQuixote_state?.Creatures == null)
            {
                return false;
            }

            foreach (Creature DonQuixote_player in DonQuixote_state.Creatures)
            {
                if (DonQuixote_player == null || !DonQuixote_player.IsAlive || !DonQuixote_player.IsPlayer)
                {
                    continue;
                }

                if (DonQuixote_Marked(DonQuixote_player))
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

    private static int DonQuixote_probeBudget = 40;

    /// <summary>
    /// 限流的诊断输出（每局最多 40 条），用于定位「隔离没生效」是哪一段没命中。
    /// </summary>
    public static void DonQuixote_Probe(string DonQuixote_message)
    {
        if (DonQuixote_probeBudget <= 0)
        {
            return;
        }

        DonQuixote_probeBudget--;
        try
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Info(DonQuixote_message, 0);
        }
        catch (Exception)
        {
        }
    }
}
