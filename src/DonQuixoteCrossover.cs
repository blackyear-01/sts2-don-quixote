using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using DonQuixote.Cards;
using DonQuixote.Powers;

namespace DonQuixote;

/// <summary>
/// 跨模组联动（只改本模组、不改对方任何文件，全部靠运行时反射 + Harmony 接入）。
///
/// 1. 桑丘联动：创意工坊 3764112372（模组 id <c>Donquixote</c>）的角色
///    <c>DonquixoteMod.Donquixote</c> 在队时，战斗开始时给该角色施加效果「二代眷属-桑丘」
///    （<see cref="Powers.DonQuixotePowerSanchoKindred"/>；同名遗物保持原样，不做任何改动）。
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

    /// <summary>
    /// 桑丘模组里的「梦想」效果（每 10 层让卡牌多打出一次），靠反射施加。
    /// </summary>
    private const string DonQuixote_SanchoDreamType = "MegaCrit.Sts2.Core.Models.Powers.DonquixoteDreamPower";

    private const string DonQuixote_HarmonyId = "sts2.donquixote.crossover";

    private static readonly HarmonyLib.Harmony DonQuixote_Harmony = new(DonQuixote_HarmonyId);

    private static bool DonQuixote_YutaInstalled;

    private static bool DonQuixote_YutaMissingLogged;

    /// <summary>
    /// 还能在战斗开始时再找一次（模组可能比我们后加载）；只补一次，之后不再扫程序集。
    /// </summary>
    private static bool DonQuixote_YutaRetryAllowed = true;

    /// <summary>
    /// 已经发过领域牌的这场战斗（同一场只发一次，读档重进也不重复刷）。
    /// </summary>
    private static object? DonQuixote_DomainCardCombat;

    /// <summary>
    /// 「梦想」找不到类型只提示一次（没装桑丘模组时每场战斗都提示太吵）。
    /// </summary>
    private static bool DonQuixote_SanchoDreamMissingLogged;

    /// <summary>
    /// 联动可用性探针只打一次（第一次战斗开始时，此时 ModelDb 一定已经建好）。
    /// </summary>
    private static bool DonQuixote_ProbeLogged;

    /// <summary>
    /// 战斗开始时的联动入口：顺手补装乙骨模组的补丁（对方可能比我们后加载）。
    /// </summary>
    internal static void DonQuixote_OnCombatStart(IRunState? DonQuixote_runState, ICombatState? DonQuixote_combatState)
    {
        // 进战斗时所有模组都已经加载完，这里再找一次就够了；之后不再重复扫程序集。
        if (!DonQuixote_YutaInstalled && DonQuixote_YutaRetryAllowed)
        {
            DonQuixote_YutaRetryAllowed = false;
            DonQuixote_TryInstallYuta();
        }

        DonQuixote_QueueSanchoKindred(DonQuixote_runState, DonQuixote_combatState);

        if (!DonQuixote_ProbeLogged)
        {
            DonQuixote_ProbeLogged = true;

            bool DonQuixote_kindredRegistered = false;
            try
            {
                DonQuixote_kindredRegistered = ModelDb.AllPowers
                    .Any(DonQuixote_candidate => DonQuixote_candidate is DonQuixotePowerSanchoKindred);
            }
            catch (Exception)
            {
            }

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] crossover probe: sancho_character="
                + (AccessTools.TypeByName(DonQuixote_SanchoCharacterType) != null)
                + " dream_power=" + (AccessTools.TypeByName(DonQuixote_SanchoDreamType) != null)
                + " sancho_kindred_registered=" + DonQuixote_kindredRegistered, 0);
        }
    }

    // ───────────────────────── 桑丘联动 ─────────────────────────

    private static void DonQuixote_QueueSanchoKindred(IRunState? DonQuixote_runState, ICombatState? DonQuixote_combatState)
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

            // 和情感等级一样：本地延时再改状态在联机里必然错拍（checksum 按步比对），
            // 施加统一放到 BeforeCombatStart 钩子尾部（两端同一步、且在第一个 checksum 之前）。
            DonQuixote_pendingSanchoRun = DonQuixote_runState;
            DonQuixote_pendingSanchoCombat = DonQuixote_combatState;
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] sancho crossover check failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 还等着在战斗开始钩子尾部挂桑丘眷属的那场战斗（null = 没有待办）。
    /// </summary>
    private static IRunState? DonQuixote_pendingSanchoRun;

    private static ICombatState? DonQuixote_pendingSanchoCombat;

    /// <summary>
    /// 战斗开始：把登记过的桑丘眷属施加接到 <see cref="Hook.BeforeCombatStart"/> 钩子尾部。
    ///
    /// 这里和情感等级用同一个挂点，原因也一样：`AfterPlayerTurnStart` 那一层是「暂停或完成」语义，
    /// checksum 却在整段玩家循环之后立刻打，施加有时落在比对前、有时落在比对后 → StateDivergence。
    /// </summary>
    internal static Task DonQuixote_WrapCombatStart(Task DonQuixote_task, ICombatState? DonQuixote_combatState)
    {
        if (DonQuixote_task == null
            || DonQuixote_combatState == null
            || DonQuixote_pendingSanchoRun == null
            || !ReferenceEquals(DonQuixote_pendingSanchoCombat, DonQuixote_combatState))
        {
            return DonQuixote_task;
        }

        IRunState DonQuixote_runState = DonQuixote_pendingSanchoRun;
        DonQuixote_pendingSanchoRun = null;
        DonQuixote_pendingSanchoCombat = null;

        return DonQuixote_GrantSanchoAfterCombatStart(DonQuixote_task, DonQuixote_runState);
    }

    private static async Task DonQuixote_GrantSanchoAfterCombatStart(
        Task DonQuixote_task,
        IRunState DonQuixote_runState)
    {
        await DonQuixote_task;
        await DonQuixote_GrantSanchoKindredAsync(DonQuixote_runState);
    }

    private static async Task DonQuixote_GrantSanchoKindredAsync(IRunState DonQuixote_runState)
    {
        try
        {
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

                Creature? DonQuixote_creature = DonQuixote_player.Creature;
                if (DonQuixote_creature == null || DonQuixote_creature.IsDead)
                {
                    continue;
                }

                if (DonQuixoteBloodMagic.DonQuixote_Find<DonQuixotePowerSanchoKindred>(DonQuixote_creature) != null)
                {
                    continue;
                }

                // 效果版本（不是遗物）：同名遗物保持原样，两套互不影响。
                // 梦想会在 AfterApplied 里由本效果自己反射挂上。
                await PowerCmd.Apply<DonQuixotePowerSanchoKindred>(
                    new ThrowingPlayerChoiceContext(),
                    DonQuixote_creature,
                    1m,
                    DonQuixote_creature,
                    null,
                    false);

                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] sancho crossover: applied sancho_kindred power to net "
                    + DonQuixote_player.NetId, 0);
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] sancho crossover failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 反射给目标挂一层「梦想」（桑丘模组的 <c>DonquixoteDreamPower</c>）。
    /// 对方模组没装、没加载或 ModelDb 里找不到这个 Power 时静默跳过。
    /// </summary>
    internal static async Task DonQuixote_ApplyDream(
        Creature DonQuixote_target,
        int DonQuixote_amount,
        object DonQuixote_source)
    {
        if (DonQuixote_target == null || DonQuixote_target.IsDead || DonQuixote_amount <= 0)
        {
            return;
        }

        try
        {
            Type? DonQuixote_type = AccessTools.TypeByName(DonQuixote_SanchoDreamType);
            if (DonQuixote_type == null)
            {
                if (!DonQuixote_SanchoDreamMissingLogged)
                {
                    DonQuixote_SanchoDreamMissingLogged = true;
                    DonQuixoteModEntry.DonQuixote_Logger?.Info(
                        "[DonQuixote] sancho crossover: DonquixoteDreamPower not loaded, skip dream", 0);
                }
                return;
            }

            // 幂等：联机时两端都会跑一遍战斗开始，已经有梦想就不再叠。
            bool DonQuixote_already = DonQuixote_target.Powers != null
                && DonQuixote_target.Powers.Any(
                    DonQuixote_existing => DonQuixote_existing != null
                        && DonQuixote_existing.GetType() == DonQuixote_type);
            if (DonQuixote_already)
            {
                return;
            }

            // ModelDb 里的 canonical 实例（PowerCmd.Apply 需要未绑定的母本）。
            PowerModel? DonQuixote_power = ModelDb.AllPowers
                .FirstOrDefault(DonQuixote_candidate => DonQuixote_candidate?.GetType() == DonQuixote_type);
            if (DonQuixote_power == null)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] sancho crossover: DonquixoteDreamPower has no ModelDb instance", 0);
                return;
            }

            await PowerCmd.Apply(
                new ThrowingPlayerChoiceContext(),
                DonQuixote_power.ToMutable(),
                DonQuixote_target,
                DonQuixote_amount,
                DonQuixote_target,
                null,
                false);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] sancho crossover: dream +" + DonQuixote_amount + " from " + DonQuixote_source, 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] sancho crossover dream failed: " + DonQuixote_Exception.Message, 0);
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
/// 每次战斗开始都过一遍联动判定（桑丘施加「二代眷属-桑丘」效果；顺带补装乙骨模组的领域补丁）。
///
/// 注意：Harmony 是按**参数名**注入的，把参数写成 <c>DonQuixote_runState</c> 会报
/// "Parameter not found" 让整个补丁应用失败（曾经因此让联动整轮没生效）。
/// 所以这里用位置注入 <c>__0</c>/<c>__1</c>，再在体内改成带前缀的局部变量。
///
/// 用 Postfix 而不是 Prefix：桑丘眷属的施加要等所有 <c>BeforeCombatStart</c> 监听器跑完
/// （不在遍历监听者时改状态），同时仍在第一个 checksum 之前，联机两端才不会错拍。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class DonQuixoteCrossoverCombatStartPatch
{
    private static void Prefix(IRunState __0, ICombatState __1)
    {
        IRunState DonQuixote_runState = __0;
        ICombatState DonQuixote_combatState = __1;

        DonQuixoteCrossover.DonQuixote_OnCombatStart(DonQuixote_runState, DonQuixote_combatState);
    }

    private static void Postfix(ICombatState __1, ref Task __result)
    {
        if (__result == null)
        {
            return;
        }

        __result = DonQuixoteCrossover.DonQuixote_WrapCombatStart(__result, __1);
    }
}
