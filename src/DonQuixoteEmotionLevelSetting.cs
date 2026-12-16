using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using DonQuixote.Encounters;
using DonQuixote.Monsters;
using DonQuixote.Powers;

namespace DonQuixote;

/// <summary>
/// 设置「非巴里战启用情感等级」的实现（默认关闭，击败过一次巴里后才允许开启）。
///
/// 1. 战斗开始：开关打开且这一场不是白月骑士（巴里）的战斗时，给每位玩家挂上情感等级并归零
///    （原本只有巴里战由 <see cref="DonQuixoteWhiteMoonKnight"/> 自己挂）。
/// 2. 战斗胜利：这一场有白月骑士且它已倒下时，把「已击败巴里」记进模组设置，永久解锁那个开关。
///
/// 归零的写法与巴里战一致：<c>PowerCmd.Apply</c> 遇到 amount == 0 会直接返回、状态挂不上，
/// 所以先挂 1 层再 SetAmount(0,true)；0 层不会被移除（见 <c>DonQuixoteEmotionLevelKeepZeroPatch</c>）。
/// </summary>
internal static class DonQuixoteEmotionLevelSetting
{
    /// <summary>
    /// 战斗开始：把「挂情感等级」接在 <see cref="Hook.BeforeCombatStart"/> 的尾部（钩子本体跑完之后）。
    ///
    /// 为什么必须挂在这里：
    /// 1. 这个 Task 会被 <c>CombatManager.StartCombatInternal</c> 直接 <c>await</c>，而且整段战斗流程里
    ///    第一个 checksum 是在**第一个玩家回合开始之后**才打（`After player turn start`）；
    ///    所以在钩子尾巴上挂出来的状态，一定包含在第一次比对里，两端不会错拍。
    /// 2. 反过来，之前挂在 `AfterPlayerTurnStart` 尾部是**会错拍**的：那一段的 setup Task 是
    ///    「暂停或完成」语义（玩家停下来选择时提前返回），checksum 却是在整个玩家循环之后立刻打的，
    ///    于是「施加」有时落在 checksum 之前、有时之后 —— 表现为这一局主机缺 0 层情感等级、
    ///    下一局客机缺，方向随机但每次都被判 StateDivergence。
    /// 3. 不直接在前缀里改状态：那一刻还在遍历钩子监听者。
    /// </summary>
    internal static Task DonQuixote_WrapCombatStart(Task DonQuixote_task, ICombatState? DonQuixote_combatState)
    {
        if (DonQuixote_task == null || DonQuixote_combatState == null)
        {
            return DonQuixote_task;
        }

        bool DonQuixote_enabled = DonQuixoteSettingsPage.DonQuixote_EmotionLevelAnywhereEnabled;
        DonQuixoteRunSettings DonQuixote_run = DonQuixoteRunSettingsSync.DonQuixote_Current;
        bool DonQuixote_hasSnapshot = DonQuixote_run != null;

        // 日志特意把「开关值 / 有没有本局快照 / 快照里那份值」一起打出来：
        // 联机时两端如果这三个值不一致，就一定会一边挂状态、一边不挂 → StateDivergence。
        // 以前只打前两个，客机出现 `enabled=False snapshot=True` 时分不清是「快照没同步过来」
        // 还是「快照同步过来了但值是 false」；现在补上 run=…（run=none 就是没拿到快照）。
        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] emotion gate: enabled=" + DonQuixote_enabled
            + " snapshot=" + DonQuixote_hasSnapshot
            + " run=" + (DonQuixote_hasSnapshot ? DonQuixote_run.EmotionLevelAnywhere.ToString() : "none"), 0);

        if (!DonQuixote_enabled)
        {
            return DonQuixote_task;
        }

        // 巴里战本来就会挂情感等级（而且是从 0 级开始的那套剧情演出），这里不重复插手。
        if (DonQuixote_HasBarry(DonQuixote_combatState))
        {
            return DonQuixote_task;
        }

        return DonQuixote_ApplyAtCombatStart(DonQuixote_task, DonQuixote_combatState);
    }

    private static async Task DonQuixote_ApplyAtCombatStart(Task DonQuixote_task, ICombatState DonQuixote_combatState)
    {
        await DonQuixote_task;
        await DonQuixote_ApplyEmotionAsync(DonQuixote_combatState);
    }

    /// <summary>
    /// 战斗胜利时的入口（由 <see cref="Hook.AfterCombatVictory"/> 的前缀调用）：
    /// 这一场是白月骑士（巴里）的战斗，就记下「击败过一次巴里」。
    ///
    /// 判定**优先看遭遇（Encounter）**：战斗结束时怪物生物可能已经从场上消失/被替换，
    /// 只扫 <c>Creatures</c> 会漏（之前就是漏在这里，开关一直锁着）。遭遇在房间里最稳。
    /// </summary>
    internal static void DonQuixote_OnCombatVictory(
        IRunState? DonQuixote_runState, ICombatState? DonQuixote_combatState, CombatRoom? DonQuixote_room)
    {
        bool DonQuixote_byEncounter =
            DonQuixote_IsBarryEncounter(DonQuixote_room?.Encounter)
            || DonQuixote_IsBarryEncounter(DonQuixote_combatState?.Encounter);

        bool DonQuixote_byCreature = DonQuixote_HasBarry(DonQuixote_combatState);

        int DonQuixote_count = 0;
        try
        {
            DonQuixote_count = DonQuixote_combatState?.Creatures?.Count ?? 0;
        }
        catch (System.Exception)
        {
        }

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] combat victory: barry=" + (DonQuixote_byEncounter || DonQuixote_byCreature)
            + " encounter=" + (DonQuixote_room?.Encounter?.GetType().Name ?? "null")
            + " creatures=" + DonQuixote_count, 0);

        if (DonQuixote_byEncounter || DonQuixote_byCreature)
        {
            DonQuixoteSettingsPage.DonQuixote_MarkBarryDefeated();
        }
    }

    /// <summary>
    /// 这个遭遇是不是白月骑士（巴里）那场。
    /// </summary>
    private static bool DonQuixote_IsBarryEncounter(MegaCrit.Sts2.Core.Models.EncounterModel? DonQuixote_encounter)
    {
        return DonQuixote_encounter is DonQuixoteWhiteMoonKnightEncounter;
    }

    /// <summary>
    /// 场上（或这场遭遇里）是否有白月骑士（巴里）。
    /// </summary>
    private static bool DonQuixote_HasBarry(ICombatState? DonQuixote_combatState)
    {
        try
        {
            if (DonQuixote_combatState == null)
            {
                return false;
            }

            if (DonQuixote_IsBarryEncounter(DonQuixote_combatState.Encounter))
            {
                return true;
            }

            if (DonQuixote_combatState.Creatures == null)
            {
                return false;
            }

            foreach (Creature DonQuixote_creature in DonQuixote_combatState.Creatures)
            {
                if (DonQuixote_creature?.Monster is DonQuixoteWhiteMoonKnight)
                {
                    return true;
                }
            }
        }
        catch (System.Exception)
        {
        }

        return false;
    }

    /// <summary>
    /// 这个角色是不是堂吉诃德。
    ///
    /// 不能只靠类型判定：联机客机上，主机玩家（堂吉诃德）的角色实例有可能是代理/占位类型，
    /// <c>is DonQuixoteCharacter</c> 会返回 false —— 于是主机挂了 0 层情感等级、客机没挂，
    /// 直接判 StateDivergence。所以补一条按角色 Id 的判断（Id 是随存档同步的字符串，跨端稳定）。
    /// </summary>
    private static bool DonQuixote_IsDonQuixoteCharacter(MegaCrit.Sts2.Core.Models.CharacterModel? DonQuixote_character)
    {
        if (DonQuixote_character == null)
        {
            return false;
        }

        if (DonQuixote_character is DonQuixoteCharacter)
        {
            return true;
        }

        try
        {
            string? DonQuixote_entry = DonQuixote_character.Id?.Entry;
            return DonQuixote_entry != null
                && DonQuixote_entry.IndexOf("DON_QUIXOTE_CHARACTER", System.StringComparison.Ordinal) >= 0;
        }
        catch (System.Exception)
        {
            return false;
        }
    }

    private static async Task DonQuixote_ApplyEmotionAsync(ICombatState DonQuixote_combatState)
    {
        try
        {
            if (DonQuixote_combatState?.Creatures == null
                || !DonQuixoteSettingsPage.DonQuixote_EmotionLevelAnywhereEnabled
                || DonQuixote_HasBarry(DonQuixote_combatState))
            {
                return;
            }

            List<Creature> DonQuixote_players = new List<Creature>();
            foreach (Creature DonQuixote_creature in DonQuixote_combatState.Creatures)
            {
                // 多人局里只给堂吉诃德角色挂：别人的角色没有这套情感等级/堕落体系，
                // 硬挂上去既没界面意义，也会让对方的伤害结算被我们的状态影响。
                if (DonQuixote_creature != null && DonQuixote_creature.IsAlive && DonQuixote_creature.IsPlayer
                    && DonQuixote_IsDonQuixoteCharacter(DonQuixote_creature.Player?.Character))
                {
                    DonQuixote_players.Add(DonQuixote_creature);
                }
                else if (DonQuixote_creature != null && DonQuixote_creature.IsPlayer)
                {
                    // 不是堂吉诃德（或者已经被判定成别的角色类型）就跳过，
                    // 打一行便于联机排查「客机为什么少挂一个状态」。
                    DonQuixoteModEntry.DonQuixote_Logger?.Info(
                        "[DonQuixote] emotion scan skip: net=" + (DonQuixote_creature.Player?.NetId ?? 0)
                        + " alive=" + DonQuixote_creature.IsAlive
                        + " char=" + (DonQuixote_creature.Player?.Character?.GetType().FullName ?? "null"), 0);
                }
            }

            if (DonQuixote_players.Count == 0)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] emotion scan: no don quixote player in combat, nothing applied", 0);
            }

            PlayerChoiceContext DonQuixote_ctx = new ThrowingPlayerChoiceContext();

            foreach (Creature DonQuixote_player in DonQuixote_players)
            {
                if (DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerEmotionLevel>(DonQuixote_player) != null)
                {
                    continue;
                }

                await PowerCmd.Apply<DonQuixotePowerEmotionLevel>(
                    DonQuixote_ctx, DonQuixote_player, 1m, DonQuixote_player, null, false);

                // 情感等级从 0 级开始（0 级没有任何加成）。
                DonQuixotePowerEmotionLevel? DonQuixote_emotion =
                    DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerEmotionLevel>(DonQuixote_player);

                if (DonQuixote_emotion != null && DonQuixote_emotion.Amount != 0)
                {
                    DonQuixote_emotion.SetAmount(0, true);
                }

                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] emotion level (non-barry) applied to net " + DonQuixote_player.Player?.NetId, 0);
            }
        }
        catch (System.Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] emotion level (non-barry) apply failed: " + DonQuixote_Exception.Message, 0);
        }
    }
}

/// <summary>
/// 战斗开始：把「非巴里战启用情感等级」接进来。
/// 参数用位置注入 <c>__0</c>/<c>__1</c>（Harmony 按参数名注入，带前缀会找不到参数让整个补丁失效）。
///
/// 用 Postfix 把返回的 Task 包一层：施加发生在所有 <c>BeforeCombatStart</c> 监听器跑完之后，
/// 既不会在遍历监听者时改状态，也保证两端都在第一次 checksum 之前完成。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class DonQuixoteEmotionLevelCombatStartPatch
{
    private static void Postfix(IRunState __0, ICombatState __1, ref Task __result)
    {
        if (__result == null)
        {
            return;
        }

        __result = DonQuixoteEmotionLevelSetting.DonQuixote_WrapCombatStart(__result, __1);
    }
}

/// <summary>
/// 战斗胜利：击败白月骑士（巴里）后永久解锁那个开关。
/// <c>Hook.AfterCombatVictory(IRunState, ICombatState?, CombatRoom)</c> —— 三个参数都用位置注入。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatVictory))]
internal static class DonQuixoteBarryDefeatPatch
{
    private static void Prefix(IRunState __0, ICombatState __1, CombatRoom __2)
    {
        IRunState DonQuixote_runState = __0;
        ICombatState DonQuixote_combatState = __1;
        CombatRoom DonQuixote_room = __2;

        DonQuixoteEmotionLevelSetting.DonQuixote_OnCombatVictory(
            DonQuixote_runState, DonQuixote_combatState, DonQuixote_room);
    }
}
