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
    /// 战斗开始时的入口（由 <see cref="Hook.BeforeCombatStart"/> 的前缀调用）。
    /// </summary>
    internal static void DonQuixote_OnCombatStart(IRunState? DonQuixote_runState, ICombatState? DonQuixote_combatState)
    {
        if (DonQuixote_runState == null || DonQuixote_combatState == null)
        {
            return;
        }

        if (!DonQuixoteSettingsPage.DonQuixote_EmotionLevelAnywhereEnabled)
        {
            return;
        }

        // 巴里战本来就会挂情感等级（而且是从 0 级开始的那套剧情演出），这里不重复插手。
        if (DonQuixote_HasBarry(DonQuixote_combatState))
        {
            return;
        }

        _ = DonQuixote_ApplyEmotionAsync(DonQuixote_combatState);
    }

    /// <summary>
    /// 战斗胜利时的入口（由 <see cref="Hook.AfterCombatVictory"/> 的前缀调用）：
    /// 这一场有白月骑士且它已经死了，就记下「击败过一次巴里」。
    /// </summary>
    internal static void DonQuixote_OnCombatVictory(ICombatState? DonQuixote_combatState)
    {
        if (DonQuixote_combatState == null)
        {
            return;
        }

        bool DonQuixote_barryDown = false;

        try
        {
            if (DonQuixote_combatState.Creatures != null)
            {
                foreach (Creature DonQuixote_creature in DonQuixote_combatState.Creatures)
                {
                    if (DonQuixote_creature?.Monster is DonQuixoteWhiteMoonKnight)
                    {
                        DonQuixote_barryDown = true;
                        break;
                    }
                }
            }
        }
        catch (System.Exception)
        {
        }

        if (DonQuixote_barryDown)
        {
            DonQuixoteSettingsPage.DonQuixote_MarkBarryDefeated();
        }
    }

    /// <summary>
    /// 场上是否有白月骑士（巴里）。
    /// </summary>
    private static bool DonQuixote_HasBarry(ICombatState DonQuixote_combatState)
    {
        try
        {
            if (DonQuixote_combatState?.Creatures == null)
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

    private static async Task DonQuixote_ApplyEmotionAsync(ICombatState DonQuixote_combatState)
    {
        try
        {
            // 等战斗开始的那一轮钩子跑完，避免在遍历钩子监听者时改状态。
            await Task.Delay(250);

            if (DonQuixote_combatState?.Creatures == null
                || !DonQuixoteSettingsPage.DonQuixote_EmotionLevelAnywhereEnabled
                || DonQuixote_HasBarry(DonQuixote_combatState))
            {
                return;
            }

            List<Creature> DonQuixote_players = new List<Creature>();
            foreach (Creature DonQuixote_creature in DonQuixote_combatState.Creatures)
            {
                if (DonQuixote_creature != null && DonQuixote_creature.IsAlive && DonQuixote_creature.IsPlayer)
                {
                    DonQuixote_players.Add(DonQuixote_creature);
                }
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
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class DonQuixoteEmotionLevelCombatStartPatch
{
    private static void Prefix(IRunState __0, ICombatState __1)
    {
        IRunState DonQuixote_runState = __0;
        ICombatState DonQuixote_combatState = __1;

        DonQuixoteEmotionLevelSetting.DonQuixote_OnCombatStart(DonQuixote_runState, DonQuixote_combatState);
    }
}

/// <summary>
/// 战斗胜利：击败白月骑士（巴里）后永久解锁那个开关。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatVictory))]
internal static class DonQuixoteBarryDefeatPatch
{
    private static void Prefix(IRunState __0, ICombatState __1, CombatRoom __2)
    {
        ICombatState DonQuixote_combatState = __1;

        DonQuixoteEmotionLevelSetting.DonQuixote_OnCombatVictory(DonQuixote_combatState);
    }
}
