using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace DonQuixote.Acts;

/// <summary>
/// 「折射轨道线」的层位安排：**永不插队，一律压在末尾**。
///
/// 规则（2026-12-08 起）：
/// - 原版三层（建筑师三层，index 0~2）之后
/// - **所有其它 mod 新增的层之后** —— 它永远是整条章节线的压轴
/// - 只有一个原版三层时，它自然就是「第 4 层」
///
/// 以前是「固定占第 4 槽、把别的 mod 挤到第 5 开始」；现在反过来，把它排到最后，
/// 这样别的 mod 的加时层不会被挤到我们后面，顺序对玩家来说更可预期。
/// </summary>
internal static class DonQuixoteRailSlot
{
    /// <summary>
    /// 原版章节层数（建筑师三层）。折射轨道线要排在这之后。
    /// </summary>
    public const int DonQuixote_VanillaActs = 3;

    /// <summary>
    /// 这一层是不是「折射轨道线」（按类型或 Id 判，兼容 mutable 副本）。
    /// </summary>
    public static bool DonQuixote_IsRail(ActModel? DonQuixote_act, ActModel? DonQuixote_rail)
    {
        if (DonQuixote_act == null)
        {
            return false;
        }

        if (DonQuixote_act is DonQuixoteRefractionRail)
        {
            return true;
        }

        return DonQuixote_rail != null && DonQuixote_act.Id == DonQuixote_rail.Id;
    }

    public static bool DonQuixote_Contains(IEnumerable<ActModel> DonQuixote_acts)
    {
        if (DonQuixote_acts == null)
        {
            return false;
        }

        ActModel? DonQuixote_rail = ModelDb.Act<DonQuixoteRefractionRail>();
        foreach (ActModel DonQuixote_act in DonQuixote_acts)
        {
            if (DonQuixote_IsRail(DonQuixote_act, DonQuixote_rail))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 折射轨道线在列表里的实际下标；还不在列表里返回 -1。
    /// </summary>
    public static int DonQuixote_Find(IReadOnlyList<ActModel> DonQuixote_acts)
    {
        if (DonQuixote_acts == null)
        {
            return -1;
        }

        ActModel? DonQuixote_rail = ModelDb.Act<DonQuixoteRefractionRail>();
        for (int DonQuixote_i = 0; DonQuixote_i < DonQuixote_acts.Count; DonQuixote_i++)
        {
            if (DonQuixote_IsRail(DonQuixote_acts[DonQuixote_i], DonQuixote_rail))
            {
                return DonQuixote_i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 把折射轨道线压到末尾（其它 mod 的层之后）。已经压轴时什么也不做（返回 false）。
    /// </summary>
    /// <param name="DonQuixote_mutable">
    /// true = 插 mutable 副本（写进 RunState.Acts 的场景：运行时补层、读档修正）；
    /// false = 插 ModelDb 里的 canonical 实例（开新档的章节表，游戏随后会自己 ToMutable，
    /// 这里若插 mutable，NGame.StartNewSingleplayerRun 会抛 MutableModelException 直接黑屏）。
    /// </param>
    public static bool DonQuixote_Insert(
        List<ActModel> DonQuixote_acts, bool DonQuixote_mutable, out string DonQuixote_note)
    {
        DonQuixote_note = string.Empty;

        if (DonQuixote_acts == null)
        {
            return false;
        }

        int DonQuixote_existing = DonQuixote_Find(DonQuixote_acts);

        // 已经在最后一位 → 压轴达成，不用动。
        if (DonQuixote_existing >= 0 && DonQuixote_existing == DonQuixote_acts.Count - 1)
        {
            return false;
        }

        if (DonQuixote_existing >= 0)
        {
            // 已经有实例在列表里（可能是已经生成过房间的 mutable）：**原地搬**，不重造。
            // 重新 ToMutable 会丢掉已生成的房间，玩家可能直接进到空层。
            ActModel DonQuixote_keep = DonQuixote_acts[DonQuixote_existing];
            DonQuixote_acts.RemoveAt(DonQuixote_existing);
            DonQuixote_acts.Add(DonQuixote_keep);

            DonQuixote_note = "moved from act " + (DonQuixote_existing + 1)
                + " to act " + DonQuixote_acts.Count;

            return true;
        }

        DonQuixoteRefractionRail? DonQuixote_rail = ModelDb.Act<DonQuixoteRefractionRail>();
        if (DonQuixote_rail == null)
        {
            return false;
        }

        if (DonQuixote_acts.Count < DonQuixote_VanillaActs)
        {
            // 层数还没凑齐原版三层（异常情况）：先不插，等 SetActInternal 那边再补。
            return false;
        }

        ActModel DonQuixote_entry = DonQuixote_mutable
            ? DonQuixote_rail.ToMutable()
            : (ActModel)DonQuixote_rail;

        DonQuixote_acts.Add(DonQuixote_entry);

        DonQuixote_note = "appended after [" + string.Join(",",
            DonQuixote_acts.Take(DonQuixote_acts.Count - 1)
                .Select(DonQuixote_act => DonQuixote_act?.GetType().Name ?? "null"))
            + "] as act " + DonQuixote_acts.Count;

        return true;
    }
}

/// <summary>
/// 开新档时的章节表：折射轨道线压在**所有层之后**（其它 mod 新增的层也在它前面）。
/// </summary>
[HarmonyPatch(typeof(ActModel), nameof(ActModel.GetRandomList))]
internal static class DonQuixoteActListPatch
{
    private static bool DonQuixote_Warned;

    private static bool DonQuixote_Logged;

    /// <summary>
    /// 别的 mod 也在同一个 postfix 里往章节表追加层时，谁后追加谁就在后面。
    /// Harmony 的 postfix 按优先级升序执行（高优先级在外层、最后才返回），
    /// 所以这里用 First，保证我们**最后一个**追加 —— 压轴。
    /// </summary>
    [HarmonyPriority(Priority.First)]
    [HarmonyPostfix]
    private static void Postfix(ref IEnumerable<ActModel> __result)
    {
        try
        {
            // 注意：这里**不能**用 DonQuixote_RailEnabled。
            // GetRandomList 在 RunState 建好之前就跑，那时 RunManager.State 还是上一局，
            // 读本局快照会拿到上一局的值（上一局关过 → 新局永远开不出第四层）。
            if (!DonQuixoteSettingsPage.DonQuixote_RailEnabledForNewRun)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] refraction rail skipped: disabled by settings", 0);
                return;
            }

            // 别家 mod（BaseLib 等）也可能在同一处换掉 __result 的具体类型，
            // 所以不要求一定是 List<ActModel>：取一份可变副本，改完再塞回去。
            if (__result == null)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] refraction rail skipped: act list is null", 0);
                return;
            }

            List<ActModel> DonQuixote_List = __result as List<ActModel> ?? __result.ToList();

            bool DonQuixote_rewrapped = !ReferenceEquals(__result, DonQuixote_List);

            if (DonQuixote_List.Count < DonQuixoteRailSlot.DonQuixote_VanillaActs)
            {
                // 原版至少三层；不足三层说明章节表还没拼好，留给 SetActInternal 兜底。
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] refraction rail skipped: act list too short (" + DonQuixote_List.Count + ")", 0);
                return;
            }

            bool DonQuixote_added = DonQuixoteRailSlot.DonQuixote_Insert(
                DonQuixote_List, false, out string DonQuixote_note);

            if (DonQuixote_added && DonQuixote_rewrapped)
            {
                __result = DonQuixote_List;
            }

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] refraction rail list patch: added=" + DonQuixote_added
                + " acts=" + DonQuixote_List.Count
                + " type=" + __result.GetType().Name
                + (DonQuixote_added ? " note=" + DonQuixote_note : string.Empty), 0);

            if (!DonQuixote_added)
            {
                return;
            }

            if (!DonQuixote_Logged)
            {
                DonQuixote_Logged = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] refraction rail pinned to the tail (" + DonQuixote_note
                    + ", acts=" + DonQuixote_List.Count + ")", 0);
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            if (DonQuixote_Warned)
            {
                return;
            }

            DonQuixote_Warned = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] act list patch failed: " + DonQuixote_Exception.Message, 0);
        }
    }
}

/// <summary>
/// 运行时兜底与校正：
/// 1. 进原版最后一层（荣耀）时，把已经放进列表的我们那一层**校正到末尾**（防别的 mod 后追加挤到我们后面）；
/// 2. 第一次离开原版三层时，如果前面都没补上，就地压到末尾并把房间生成出来。
/// </summary>
[HarmonyPatch(typeof(RunManager), nameof(RunManager.SetActInternal))]
internal static class DonQuixoteRailDeferPatch
{
    private static bool DonQuixote_Warned;

    private static bool DonQuixote_Logged;

    /// <summary>
    /// 参数走 __args 而不是按名字绑 int actIndex：SetActInternal 是 async 方法。
    /// </summary>
    [HarmonyPrefix]
    private static void Prefix(RunManager __instance, object[] __args)
    {
        try
        {
            if (!DonQuixoteSettingsPage.DonQuixote_RailEnabled)
            {
                return;
            }

            int actIndex = __args != null && __args.Length > 0 && __args[0] is int DonQuixote_Index
                ? DonQuixote_Index
                : -1;

            int DonQuixote_lastVanilla = DonQuixoteRailSlot.DonQuixote_VanillaActs - 1;

            // 只关心两个时机：
            //   actIndex == 2  进原版最后一层（荣耀）—— 章节表已定型，把我们的层校正到末尾；
            //   actIndex == 3  第一次离开原版三层 —— 万一前面都没补上，在这里补到末尾。
            if (actIndex != DonQuixote_lastVanilla
                && actIndex != DonQuixoteRailSlot.DonQuixote_VanillaActs)
            {
                return;
            }

            RunState? DonQuixote_State = __instance?.DebugOnlyGetState();
            if (DonQuixote_State == null)
            {
                return;
            }

            IReadOnlyList<ActModel> DonQuixote_Acts = DonQuixote_State.Acts;
            if (DonQuixote_Acts == null)
            {
                return;
            }

            int DonQuixote_existing = DonQuixoteRailSlot.DonQuixote_Find(DonQuixote_Acts);

            if (actIndex == DonQuixote_lastVanilla)
            {
                // 已经压轴 → 不必动。
                if (DonQuixote_existing == DonQuixote_Acts.Count - 1)
                {
                    return;
                }

                // 还没进列表（开新档的 postfix 因某种原因没跑到，比如设置是在开局后才打开的）
                // 也在这里补上：进第 3 层是**最后一个**能补的时机 ——
                // Acts 只有 3 层时永远不会发生 SetActInternal(3)，第 3 层打完就直接通关。
            }
            else
            {
                // 已经有我们那一层了就别重复加。
                if (DonQuixote_existing >= 0)
                {
                    return;
                }
            }

            List<ActModel> DonQuixote_Next = DonQuixote_Acts.ToList();
            bool DonQuixote_isNew = DonQuixote_existing < 0;

            if (!DonQuixoteRailSlot.DonQuixote_Insert(
                    DonQuixote_Next, true, out string DonQuixote_note))
            {
                return;
            }

            int DonQuixote_placed = DonQuixoteRailSlot.DonQuixote_Find(DonQuixote_Next);
            if (DonQuixote_placed < 0)
            {
                return;
            }

            AccessTools.PropertySetter(typeof(RunState), "Acts")
                .Invoke(DonQuixote_State, new object[] { DonQuixote_Next });

            if (DonQuixote_isNew)
            {
                // 新插进来的那一层要自己生成房间（别的层已经有房间了）。
                DonQuixote_Next[DonQuixote_placed].GenerateRooms(DonQuixote_State);
            }

            if (!DonQuixote_Logged)
            {
                DonQuixote_Logged = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] refraction rail pinned to the tail at runtime (" + DonQuixote_note
                    + "; entering act " + (actIndex + 1) + ", acts=" + DonQuixote_Next.Count + ")", 0);
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            if (DonQuixote_Warned)
            {
                return;
            }

            DonQuixote_Warned = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] act defer patch failed: " + DonQuixote_Exception.Message, 0);
        }
    }
}

/// <summary>
/// 让「折射轨道线」用自己的线性地图。
/// </summary>
[HarmonyPatch(typeof(ActModel), nameof(ActModel.CreateMap))]
internal static class DonQuixoteRailMapPatch
{
    /// <summary>
    /// Harmony 只认两类补丁方法：方法名恰好是 Prefix/Postfix。
    /// </summary>
    [HarmonyPrefix]
    private static bool DonQuixote_Prefix(ActModel __instance, RunState runState, ref ActMap __result)
    {
        if (__instance == null)
        {
            return true;
        }

        // 按类型判断，不依赖 Id 字符串（mutable 副本的 Id 也一致，但类型更保险）。
        if (__instance is not DonQuixoteRefractionRail)
        {
            return true;
        }

        __result = new DonQuixoteRefractionRailMap(runState);
        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] refraction rail map created: rows=" + __result.GetRowCount()
            + " cols=" + __result.GetColumnCount(), 0);
        return false;
    }
}

/// <summary>
/// 让「折射轨道线」直接复用荣耀的美术资源。
/// </summary>
[HarmonyPatch(typeof(ActModel), "get_FilePathIdentifier")]
internal static class DonQuixoteRailActPathPatch
{
    private const string DonQuixote_RailEntry = "DON_QUIXOTE_REFRACTION_RAIL";

    private const string DonQuixote_GloryId = "glory";

    [HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref string __result)
    {
        try
        {
            if (__instance == null)
            {
                return;
            }

            if (string.Equals(__instance.Id.Entry, DonQuixote_RailEntry, StringComparison.OrdinalIgnoreCase))
            {
                __result = DonQuixote_GloryId;
            }
        }
        catch (Exception)
        {
            // 拿不到 Id 时保持原值即可。
        }
    }
}

/// <summary>
/// 第四层只允许出参孙这一个先古。
/// </summary>
[HarmonyPatch(typeof(ActModel), nameof(ActModel.PullAncient))]
internal static class DonQuixoteRailAncientPatch
{
    private static bool DonQuixote_Logged;

    [HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref EventModel __result)
    {
        if (__instance is not DonQuixoteRefractionRail)
        {
            return;
        }

        AncientEventModel? DonQuixote_samson = ModelDb.AncientEvent<Events.DonQuixoteAncientSamson>();
        if (DonQuixote_samson == null)
        {
            return;
        }

        if (!ReferenceEquals(__result, DonQuixote_samson))
        {
            if (!DonQuixote_Logged)
            {
                DonQuixote_Logged = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] refraction rail ancient forced to Samson (was "
                    + (__result?.Id.Entry ?? "?") + ")", 0);
            }

            __result = DonQuixote_samson;
        }
    }
}

/// <summary>
/// 同一件事的展示面：地图上的先古节点也读 ActModel.Ancient。
/// </summary>
[HarmonyPatch(typeof(ActModel), "get_Ancient")]
internal static class DonQuixoteRailAncientGetterPatch
{
    [HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref AncientEventModel __result)
    {
        if (__instance is not DonQuixoteRefractionRail)
        {
            return;
        }

        AncientEventModel? DonQuixote_samson = ModelDb.AncientEvent<Events.DonQuixoteAncientSamson>();
        if (DonQuixote_samson != null)
        {
            __result = DonQuixote_samson;
        }
    }
}

/// <summary>
/// 读档时的空列表兜底：修「点继续游戏报错、进不去」。
/// </summary>
[HarmonyPatch(typeof(RoomSet), nameof(RoomSet.FromSave))]
internal static class DonQuixoteRoomSetSavePatch
{
    [HarmonyPrefix]
    private static void Prefix(SerializableRoomSet save)
    {
        if (save == null)
        {
            return;
        }

        if (save.EventIds == null)
        {
            save.EventIds = new List<ModelId>();
        }

        if (save.NormalEncounterIds == null)
        {
            save.NormalEncounterIds = new List<ModelId>();
        }

        if (save.EliteEncounterIds == null)
        {
            save.EliteEncounterIds = new List<ModelId>();
        }
    }
}

/// <summary>
/// 第四层（index 3）点宝箱节点会黑屏。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Rooms.TreasureRoom), MethodType.Constructor, new[] { typeof(int) })]
internal static class DonQuixoteTreasureRoomPatch
{
    /// <summary>
    /// true = 走原构造函数；false = 跳过（只跳过那一句越界校验）。
    /// </summary>
    [HarmonyPrefix]
    private static bool Prefix(int actIndex)
    {
        return actIndex >= 0 && actIndex <= 2;
    }
}

/// <summary>
/// 进阶 10（双重 Boss）与恐惧模式下的「第三层双 Boss」补回。
/// </summary>
[HarmonyPatch(typeof(ActModel), nameof(ActModel.CreateMap),
    new[] { typeof(RunState), typeof(bool) })]
internal static class DonQuixoteAct3DoubleBossPatch
{
    private static bool DonQuixote_Logged;

    [HarmonyPrefix]
    private static void Prefix(ActModel __instance, RunState runState)
    {
        try
        {
            if (__instance == null || __instance.Index != 2)
            {
                return;
            }

            if (__instance.SecondBossEncounter != null)
            {
                return;
            }

            RunManager? DonQuixote_run = RunManager.Instance;
            RunState? DonQuixote_state = runState ?? DonQuixote_run?.DebugOnlyGetState();
            if (DonQuixote_run == null || DonQuixote_state == null)
            {
                return;
            }

            IReadOnlyList<ActModel> DonQuixote_acts = DonQuixote_state.Acts;
            int DonQuixote_railIndex = DonQuixote_acts != null
                ? DonQuixoteRailSlot.DonQuixote_Find(DonQuixote_acts)
                : -1;

            // 我们的层必须确实排在原版三层之后：只有那样第 3 层才不再是「最后一层」，
            // 原版才会跳过双 Boss 的生成，这里才需要补。
            // 旧版判据是「我们的层在 index 3」；现在它可能被别的 mod 顶到更后面，所以按「在我们层之前」判。
            bool DonQuixote_railAfter =
                DonQuixote_railIndex > DonQuixoteRailSlot.DonQuixote_VanillaActs - 1;

            // 双重 Boss 的判据。
            bool DonQuixote_doubleBoss =
                DonQuixote_run.AscensionManager.HasLevel(AscensionLevel.DoubleBoss)
                || DonQuixote_state.AscensionLevel >= (int)AscensionLevel.DoubleBoss
                || DonQuixote_state.GameMode.ToString()
                    .IndexOf("dread", StringComparison.OrdinalIgnoreCase) >= 0;

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] act3 boss check: double=" + DonQuixote_doubleBoss
                + " railAfter=" + DonQuixote_railAfter + "(index " + DonQuixote_railIndex + ")"
                + " second=" + (__instance.SecondBossEncounter?.Id.Entry ?? "none")
                + " asc=" + DonQuixote_state.AscensionLevel
                + " mode=" + DonQuixote_state.GameMode, 0);

            if (!DonQuixote_railAfter)
            {
                // 我们没在它后面加层：这一层就是最后一层，原版自己会处理双 Boss，不插手。
                return;
            }

            if (!DonQuixote_doubleBoss)
            {
                return;
            }

            List<EncounterModel> DonQuixote_candidates = __instance.AllBossEncounters
                .Where(DonQuixote_encounter => DonQuixote_encounter != null
                    && DonQuixote_encounter.Id != __instance.BossEncounter.Id)
                .ToList();

            if (DonQuixote_candidates.Count == 0)
            {
                return;
            }

            EncounterModel? DonQuixote_second = DonQuixote_state.Rng.UpFront.NextItem(DonQuixote_candidates);
            if (DonQuixote_second == null)
            {
                return;
            }

            __instance.SetSecondBossEncounter(DonQuixote_second);

            if (!DonQuixote_Logged)
            {
                DonQuixote_Logged = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] act3 double boss restored: boss="
                    + __instance.BossEncounter.Id.Entry + " second=" + DonQuixote_second.Id.Entry
                    + " asc=" + DonQuixote_state.AscensionLevel
                    + " mode=" + DonQuixote_state.GameMode, 0);
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] act3 double boss patch failed: " + DonQuixote_Exception.Message, 0);
        }
    }
}

/// <summary>
/// 读档时的两种历史遗留修正（都在 <see cref="RunState.FromSerializable"/> 之后）。
/// </summary>
[HarmonyPatch(typeof(RunState), nameof(RunState.FromSerializable))]
internal static class DonQuixoteRailLegacySavePatch
{
    private static bool DonQuixote_Warned;

    private static bool DonQuixote_Logged;

    [HarmonyPostfix]
    private static void Postfix(RunState __result)
    {
        try
        {
            if (__result == null)
            {
                return;
            }

            IReadOnlyList<ActModel> DonQuixote_Acts = __result.Acts;
            if (DonQuixote_Acts == null || DonQuixote_Acts.Count == 0)
            {
                return;
            }

            List<ActModel> DonQuixote_Next = DonQuixote_Acts.ToList();
            int DonQuixote_existing = DonQuixoteRailSlot.DonQuixote_Find(DonQuixote_Next);

            // 情况一：存档里已经有我们那一层 → **一律保持原顺序，不动**。
            //
            // 以前是「搬回第 4 槽」；现在压轴规则下，把中间的一层挪到末尾会让
            // CurrentActIndex 指向别的层，玩家读档后直接跳层。
            // 所以老存档（我们在第 4、别的 mod 层跟在后面）就按老顺序走完，
            // 只有新开的档才保证「我们在最后」。
            if (DonQuixote_existing >= 0)
            {
                if (!DonQuixote_Logged)
                {
                    DonQuixote_Logged = true;
                    DonQuixoteModEntry.DonQuixote_Logger?.Info(
                        "[DonQuixote] legacy save: refraction rail kept at act "
                        + (DonQuixote_existing + 1) + " of " + DonQuixote_Next.Count
                        + " (current act " + __result.CurrentActIndex + ", left untouched)", 0);
                }

                return;
            }

            // 情况二：老存档根本没记我们那一层，而玩家已经打到原版三层之后 → 压到末尾补回去。
            if (__result.CurrentActIndex < DonQuixoteRailSlot.DonQuixote_VanillaActs)
            {
                return;
            }

            if (!DonQuixoteRailSlot.DonQuixote_Insert(
                    DonQuixote_Next, true, out string DonQuixote_note))
            {
                return;
            }

            int DonQuixote_placed = DonQuixoteRailSlot.DonQuixote_Find(DonQuixote_Next);
            if (DonQuixote_placed < 0)
            {
                return;
            }

            AccessTools.PropertySetter(typeof(RunState), "Acts")
                .Invoke(__result, new object[] { DonQuixote_Next });

            DonQuixote_Next[DonQuixote_placed].GenerateRooms(__result);

            if (!DonQuixote_Logged)
            {
                DonQuixote_Logged = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] legacy save: refraction rail restored to the tail ("
                    + DonQuixote_note + ", current act " + __result.CurrentActIndex + ")", 0);
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            if (DonQuixote_Warned)
            {
                return;
            }

            DonQuixote_Warned = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] legacy act fix failed: " + DonQuixote_Exception.Message, 0);
        }
    }
}

/// <summary>
/// 从「有第二 Boss 的一层」切到「只有单 Boss 的一层」时黑屏的修复。
/// </summary>
[HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.SetMap))]
internal static class DonQuixoteMapScreenStaleNodePatch
{
    private static readonly FieldInfo? DonQuixote_BossField =
        AccessTools.Field(typeof(NMapScreen), "_bossPointNode");

    private static readonly FieldInfo? DonQuixote_SecondBossField =
        AccessTools.Field(typeof(NMapScreen), "_secondBossPointNode");

    private static readonly FieldInfo? DonQuixote_StartingField =
        AccessTools.Field(typeof(NMapScreen), "_startingPointNode");

    private static readonly FieldInfo? DonQuixote_DictField =
        AccessTools.Field(typeof(NMapScreen), "_mapPointDictionary");

    private static bool DonQuixote_Logged;

    [HarmonyPrefix]
    private static void Prefix(NMapScreen __instance, ActMap map)
    {
        try
        {
            if (__instance == null || map == null)
            {
                return;
            }

            bool DonQuixote_HadStale = false;

            DonQuixote_HadStale |= DonQuixote_Release(__instance, DonQuixote_BossField, "_bossPointNode");
            DonQuixote_HadStale |= DonQuixote_Release(__instance, DonQuixote_SecondBossField, "_secondBossPointNode");
            DonQuixote_HadStale |= DonQuixote_Release(__instance, DonQuixote_StartingField, "_startingPointNode");
            DonQuixote_HadStale |= DonQuixote_PruneDictionary(__instance);

            if (DonQuixote_HadStale && !DonQuixote_Logged)
            {
                DonQuixote_Logged = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] map screen: cleared stale point nodes before switching to "
                    + (map.GetType().Name) + " (" + map.GetRowCount() + "x" + map.GetColumnCount()
                    + ", secondBoss=" + (map.SecondBossMapPoint != null) + ")", 0);
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] map screen prefix failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 异常兜底：SetMap 真的抛了就在清理完的状态上重试一次。
    /// </summary>
    [HarmonyFinalizer]
    private static Exception? Finalizer(NMapScreen __instance, ActMap map, ulong seed, bool clearDrawings,
        Exception? __exception)
    {
        if (__exception == null)
        {
            return null;
        }

        DonQuixoteModEntry.DonQuixote_Logger?.Warn(
            "[DonQuixote] map screen SetMap threw (" + __exception.GetType().Name + ": "
            + __exception.Message + "), retrying once", 0);

        try
        {
            __instance.SetMap(map, seed, clearDrawings);
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] map screen SetMap retry succeeded", 0);
            return null;
        }
        catch (Exception DonQuixote_RetryException)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] map screen SetMap retry failed: "
                + DonQuixote_RetryException.GetType().Name + ": " + DonQuixote_RetryException.Message, 0);
            return __exception;
        }
    }

    private static bool DonQuixote_Release(NMapScreen screen, FieldInfo? field, string name)
    {
        if (field == null)
        {
            return false;
        }

        object? DonQuixote_Value = field.GetValue(screen);
        if (DonQuixote_Value == null)
        {
            return false;
        }

        if (DonQuixote_Value is not Node DonQuixote_Node)
        {
            field.SetValue(screen, null);
            return true;
        }

        bool DonQuixote_Valid = GodotObject.IsInstanceValid(DonQuixote_Node);
        if (DonQuixote_Valid)
        {
            DonQuixote_Node.QueueFreeSafely();
        }
        else
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] map screen: " + name + " was already disposed", 0);
        }

        field.SetValue(screen, null);
        return true;
    }

    private static bool DonQuixote_PruneDictionary(NMapScreen screen)
    {
        if (DonQuixote_DictField?.GetValue(screen) is not IDictionary DonQuixote_Dict
            || DonQuixote_Dict.Count == 0)
        {
            return false;
        }

        // 整张表都清掉：SetMap 自己开头也会 Clear。
        int DonQuixote_Count = DonQuixote_Dict.Count;
        DonQuixote_Dict.Clear();
        return DonQuixote_Count > 0;
    }
}
