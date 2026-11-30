using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace DonQuixote.Acts;

/// <summary>
/// 关掉第四层后，第三层就变成本局最后一层，原版会给最后一层的 Boss 发空奖励
/// （<see cref="RewardsSet.WithRewardsFromRoom"/> 里「Boss + 最后一层」直接跳过）。
/// 进阶 10 / 恐惧模式下最后一层有两个 Boss，倒数第二个（先打的）本来应该有掉落，
/// 这里把它的金币/药水/卡牌按普通 Boss 房补回来；真正的最终 Boss 保持原版无掉落。
/// </summary>
[HarmonyPatch(typeof(RewardsSet), nameof(RewardsSet.WithRewardsFromRoom))]
internal static class DonQuixoteLastActBossRewardPatch
{
    private static MethodInfo DonQuixote_GenerateRewardsFor;

    private static bool DonQuixote_Warned;

    [HarmonyPostfix]
    private static void Postfix(RewardsSet __instance, AbstractRoom room)
    {
        try
        {
            if (__instance == null || room == null || room.RoomType != RoomType.Boss)
            {
                return;
            }

            // 第四层开着时最后一层是我们那层，第三层本来就不是最后一层，原版会正常给奖励。
            if (DonQuixoteSettingsPage.DonQuixote_RailEnabled)
            {
                return;
            }

            if (room is not CombatRoom DonQuixote_combatRoom || DonQuixote_combatRoom.Encounter == null)
            {
                return;
            }

            Player DonQuixote_player = __instance.Player;
            IRunState DonQuixote_run = DonQuixote_player?.RunState;
            if (DonQuixote_run?.Acts == null || DonQuixote_run.Acts.Count == 0)
            {
                return;
            }

            if (DonQuixote_run.CurrentActIndex != DonQuixote_run.Acts.Count - 1)
            {
                return;
            }

            // 层列表里还有我们那层（例如运行时顺延进来的）说明不是「关了第四层」，交回原版。
            if (DonQuixote_run.Acts.Any(DonQuixote_act => DonQuixote_act is DonQuixoteRefractionRail))
            {
                return;
            }

            ActModel DonQuixote_actModel = DonQuixote_run.Act;
            if (DonQuixote_actModel?.SecondBossEncounter == null)
            {
                // 只有一个 Boss：它就是最终 Boss，原版不给奖励是对的。
                return;
            }

            // 只有「双 Boss 里先打的那个」要补；第二个打完就是真结局，保持无掉落。
            if (DonQuixote_combatRoom.Encounter.Id != DonQuixote_actModel.BossEncounter.Id)
            {
                return;
            }

            // 已经有人给过奖励（别的 mod 替换了房间奖励、或者有额外奖励）就不重复发。
            if (__instance.Rewards.Count > 0)
            {
                return;
            }

            DonQuixote_GenerateRewardsFor ??= AccessTools.Method(
                typeof(RewardsSet),
                "GenerateRewardsFor",
                new[] { typeof(Player), typeof(AbstractRoom) });

            if (DonQuixote_GenerateRewardsFor == null)
            {
                return;
            }

            if (DonQuixote_GenerateRewardsFor.Invoke(__instance, new object[] { DonQuixote_player, room })
                is IEnumerable<Reward> DonQuixote_rewards)
            {
                __instance.Rewards.AddRange(DonQuixote_rewards);
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] last-act first boss rewards restored (rail disabled, act "
                    + DonQuixote_run.CurrentActIndex + ", encounter=" + DonQuixote_combatRoom.Encounter.Id.Entry
                    + ", rewards=" + __instance.Rewards.Count + ")", 0);
            }
        }
        catch (Exception DonQuixote_ex)
        {
            if (DonQuixote_Warned)
            {
                return;
            }

            DonQuixote_Warned = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] last-act boss reward patch failed: " + DonQuixote_ex.Message, 0);
        }
    }
}
