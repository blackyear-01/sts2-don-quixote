using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using DonQuixote.Cards;

namespace DonQuixote;

/// <summary>
/// 跨模组联动（只改本模组、不改对方任何文件，全部靠运行时反射 + Harmony 接入）。
///
/// 1. 桑丘联动：创意工坊 3764112372（模组 id <c>Donquixote</c>）的角色
///    <c>DonquixoteMod.Donquixote</c> 在队时，战斗开始时给该角色发「二代眷属-桑丘」。
///    可用模组设置关闭（默认开启）。
/// 2. 乙骨忧太联动：创意工坊 3822270755（<c>YutaMod</c>）的仙台结界 Boss 战里，
///    石流龙喊出「领域展开」（对方在 <c>SendaiBattleBackground.EnterDomain</c> 里接演出）
///    之后，给堂吉诃德手中加入一张升级后的「幸福笑容如鲜花般绽放之地」。
/// </summary>
internal static class DonQuixoteCrossover
{
    /// <summary>
    /// 乙骨模组里「进入领域」的静态方法所在类型（反射查找，找不到说明没装）。
    /// </summary>
    private const string DonQuixote_YutaBackgroundType = "YutaMod.Acts.SendaiBattleBackground";

    /// <summary>
    /// 3764112372 那个模组的角色类全名（不是本模组的 <see cref="DonQuixoteCharacter"/>）。
    /// </summary>
    private const string DonQuixote_SanchoCharacterType = "DonquixoteMod.Donquixote";

    private const string DonQuixote_HarmonyId = "sts2.donquixote.crossover";

    private static readonly HarmonyLib.Harmony DonQuixote_Harmony = new(DonQuixote_HarmonyId);

    private static bool DonQuixote_YutaInstalled;

    private static bool DonQuixote_YutaMissingLogged;

    /// <summary>
    /// 已经发过领域牌的这场战斗（同一场只发一次，读档重进也不重复刷）。
    /// </summary>
    private static object? DonQuixote_DomainCardCombat;

    /// <summary>
    /// 战斗开始时的联动入口：顺手补装乙骨模组的补丁（对方可能比我们后加载）。
    /// </summary>
    internal static void DonQuixote_OnCombatStart(IRunState? DonQuixote_runState, ICombatState? DonQuixote_combatState)
    {
        DonQuixote_TryInstallYuta();
        DonQuixote_QueueSanchoRelic(DonQuixote_runState, DonQuixote_combatState);
    }

    // ───────────────────────── 桑丘联动 ─────────────────────────

    private static void DonQuixote_QueueSanchoRelic(IRunState? DonQuixote_runState, ICombatState? DonQuixote_combatState)
    {
        try
        {
            if (!DonQuixoteSettingsPage.DonQuixote_SanchoCrossoverEnabled)
            {
                return;
            }

            if (DonQuixote_runState?.Players == null || DonQuixote_runState.Players.Count == 0)
            {
                return;
            }

            // 只有「和堂吉诃德一起登场」才联动，单排桑丘不发。
            bool DonQuixote_hasDonQuixote = DonQuixote_runState.Players.Any(
                DonQuixote_player => DonQuixote_player?.Character is DonQuixoteCharacter);
            if (!DonQuixote_hasDonQuixote)
            {
                return;
            }

            bool DonQuixote_hasSancho = DonQuixote_runState.Players.Any(DonQuixote_IsSancho);
            if (!DonQuixote_hasSancho)
            {
                return;
            }

            _ = DonQuixote_GrantSanchoRelicAsync(DonQuixote_runState);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] sancho crossover check failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    private static async Task DonQuixote_GrantSanchoRelicAsync(IRunState DonQuixote_runState)
    {
        try
        {
            // 等战斗开始的其余钩子先跑完，避免在遍历钩子监听者的过程中改遗物表。
            await Task.Delay(250);

            if (!DonQuixoteSettingsPage.DonQuixote_SanchoCrossoverEnabled)
            {
                return;
            }

            foreach (Player DonQuixote_player in DonQuixote_runState.Players)
            {
                if (!DonQuixote_IsSancho(DonQuixote_player))
                {
                    continue;
                }

                if (DonQuixote_player.GetRelic<Relics.DonQuixoteSanchoFollower>() != null)
                {
                    continue;
                }

                await Events.DonQuixoteEventHelper.DonQuixote_GrantRelic<Relics.DonQuixoteSanchoFollower>(
                    DonQuixote_player);

                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] sancho crossover: granted sancho_follower to net " + DonQuixote_player.NetId, 0);
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] sancho crossover failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    private static bool DonQuixote_IsSancho(Player? DonQuixote_player)
    {
        CharacterModel? DonQuixote_character = DonQuixote_player?.Character;
        return DonQuixote_character != null
            && DonQuixote_character.GetType().FullName == DonQuixote_SanchoCharacterType;
    }

    // ───────────────────────── 乙骨忧太联动 ─────────────────────────

    /// <summary>
    /// 反射装补丁：<c>YutaMod.Acts.SendaiBattleBackground.EnterDomain()</c> 的后缀。
    /// 对方模组没装或还没加载完就静默跳过，下次战斗开始时再试。
    /// </summary>
    internal static void DonQuixote_TryInstallYuta()
    {
        if (DonQuixote_YutaInstalled)
        {
            return;
        }

        try
        {
            Type? DonQuixote_type = AccessTools.TypeByName(DonQuixote_YutaBackgroundType);
            if (DonQuixote_type == null)
            {
                if (!DonQuixote_YutaMissingLogged)
                {
                    DonQuixote_YutaMissingLogged = true;
                    DonQuixoteModEntry.DonQuixote_Logger?.Info(
                        "[DonQuixote] yuta crossover: YutaMod not loaded (will retry on combat start)", 0);
                }
                return;
            }

            MethodInfo? DonQuixote_target = AccessTools.Method(DonQuixote_type, "EnterDomain", Type.EmptyTypes);
            if (DonQuixote_target == null)
            {
                DonQuixote_YutaInstalled = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] yuta crossover: EnterDomain not found, crossover disabled", 0);
                return;
            }

            MethodInfo? DonQuixote_postfix = typeof(DonQuixoteCrossover).GetMethod(
                nameof(DonQuixote_OnSendaiDomainEntered),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (DonQuixote_postfix == null)
            {
                return;
            }

            DonQuixote_Harmony.Patch(
                DonQuixote_target,
                postfix: new HarmonyMethod(DonQuixote_postfix));

            DonQuixote_YutaInstalled = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] yuta crossover installed on SendaiBattleBackground.EnterDomain", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixote_YutaInstalled = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] yuta crossover install failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 仙台结界进入领域（石流龙喊完「领域展开」、镜头切进领域）之后：给堂吉诃德发一张升级场地卡。
    /// </summary>
    private static void DonQuixote_OnSendaiDomainEntered()
    {
        try
        {
            _ = DonQuixote_GrantDomainCardAsync();
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] yuta crossover trigger failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    private static async Task DonQuixote_GrantDomainCardAsync()
    {
        try
        {
            // 领域展开的台词与背景演出先走一段，卡片在这之后才落到手里。
            await Task.Delay(700);

            RunState? DonQuixote_runState = DonQuixoteRunSettingsSync.DonQuixote_TryGetRunState();
            if (DonQuixote_runState?.Players == null)
            {
                return;
            }

            foreach (Player DonQuixote_player in DonQuixote_runState.Players)
            {
                if (DonQuixote_player?.Character is not DonQuixoteCharacter
                    || DonQuixote_player.Creature?.CombatState == null)
                {
                    continue;
                }

                object DonQuixote_combat = DonQuixote_player.Creature.CombatState;

                // 同一场战斗只发一次。
                if (ReferenceEquals(DonQuixote_DomainCardCombat, DonQuixote_combat))
                {
                    continue;
                }

                if (DonQuixote_combat is not ICardScope DonQuixote_scope)
                {
                    continue;
                }

                CardModel? DonQuixote_canonical = ModelDb.Card<DonQuixoteHappySmileLand>();
                if (DonQuixote_canonical == null)
                {
                    continue;
                }

                CardModel? DonQuixote_card = DonQuixote_scope.CreateCard(DonQuixote_canonical, DonQuixote_player);
                if (DonQuixote_card == null)
                {
                    continue;
                }

                DonQuixote_card.UpgradeInternal();
                DonQuixote_card.FinalizeUpgradeInternal();

                var DonQuixote_result = await CardPileCmd.AddGeneratedCardToCombat(
                    DonQuixote_card, PileType.Hand, DonQuixote_player, CardPilePosition.Top);

                if (DonQuixote_result.cardAdded == null)
                {
                    DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                        "[DonQuixote] yuta crossover: add to hand rejected", 0);
                    continue;
                }

                DonQuixote_DomainCardCombat = DonQuixote_combat;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] yuta crossover: granted upgraded happy_smile_land to net "
                    + DonQuixote_player.NetId, 0);
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] yuta crossover grant failed: " + DonQuixote_Exception.Message, 0);
        }
    }
}

/// <summary>
/// 每次战斗开始都过一遍联动判定（桑丘发遗物；顺带补装乙骨模组的领域补丁）。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class DonQuixoteCrossoverCombatStartPatch
{
    private static void Prefix(IRunState DonQuixote_runState, ICombatState DonQuixote_combatState)
    {
        DonQuixoteCrossover.DonQuixote_OnCombatStart(DonQuixote_runState, DonQuixote_combatState);
    }
}
