using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using DonQuixote.Monsters;

namespace DonQuixote;

/// <summary>
/// 白月骑士的「挨打反应」：用两段贴图区分「真的掉血」和「被格挡吃干净」。
/// </summary>
internal static class DonQuixoteWhiteMoonReactions
{
    private static Creature DonQuixote_PendingBlockTarget;

    private static int DonQuixote_PendingBlocked;

    /// <summary>
    /// DamageBlockInternal 后缀：记录这一下被格挡吸收的量（只关心白月骑士）。
    /// </summary>
    public static void DonQuixote_NoteBlocked(Creature DonQuixote_Target, decimal DonQuixote_Blocked)
    {
        if (DonQuixote_Target == null || DonQuixote_Blocked <= 0m)
        {
            return;
        }

        if (DonQuixote_Target.Monster is not DonQuixoteWhiteMoonKnight)
        {
            return;
        }

        DonQuixote_PendingBlockTarget = DonQuixote_Target;
        DonQuixote_PendingBlocked = (int)DonQuixote_Blocked;
    }

    /// <summary>
    /// LoseHpInternal 后缀：按有没有真掉血决定播哪张图。
    /// </summary>
    public static void DonQuixote_NoteHpLoss(Creature DonQuixote_Target, HpLossResult DonQuixote_Result)
    {
        if (DonQuixote_Target == null)
        {
            return;
        }

        if (DonQuixote_Target.Monster is not DonQuixoteWhiteMoonKnight)
        {
            return;
        }

        int DonQuixote_Blocked = 0;
        if (ReferenceEquals(DonQuixote_PendingBlockTarget, DonQuixote_Target))
        {
            DonQuixote_Blocked = DonQuixote_PendingBlocked;
        }

        DonQuixote_PendingBlockTarget = null;
        DonQuixote_PendingBlocked = 0;

        try
        {
            if (DonQuixote_Result.hpLost > 0)
            {
                DonQuixoteWhiteMoonPose.DonQuixote_PlayHurt(DonQuixote_Target);
                DonQuixote_Log($"hurt unblocked={DonQuixote_Result.hpLost} blocked={DonQuixote_Blocked}");
                return;
            }

            if (DonQuixote_Blocked > 0)
            {
                DonQuixoteWhiteMoonPose.DonQuixote_PlayGuard(DonQuixote_Target);
                DonQuixote_Log($"guard blocked={DonQuixote_Blocked}");
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] white moon reaction failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    private static void DonQuixote_Log(string DonQuixote_Message)
    {
        DonQuixoteModEntry.DonQuixote_Logger?.Info("[DonQuixote] white moon " + DonQuixote_Message, 0);
    }
}

/// <summary>
/// 扣格挡的后缀：只记录，不改结算。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.DamageBlockInternal))]
internal static class DonQuixoteWhiteMoonBlockPatch
{
    private static void Postfix(Creature __instance, decimal __result)
    {
        DonQuixoteWhiteMoonReactions.DonQuixote_NoteBlocked(__instance, __result);
    }
}

/// <summary>
/// 扣血的后缀：判定受伤 / 防御。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.LoseHpInternal))]
internal static class DonQuixoteWhiteMoonHpLossPatch
{
    private static void Postfix(Creature __instance, HpLossResult __result)
    {
        DonQuixoteWhiteMoonReactions.DonQuixote_NoteHpLoss(__instance, __result);
    }
}

/// <summary>
/// 意图刷新时（玩家回合开始就会刷）：只要下一手是「意图3」。
/// </summary>
[HarmonyPatch(typeof(NCreature), nameof(NCreature.UpdateIntent))]
internal static class DonQuixoteWhiteMoonIntentPatch
{
    /// <summary>
    /// 和 DonQuixoteWhiteMoonKnight 的箭矢意图保持一致（阶段 1 / 阶段 2 各一个状态 id）。
    /// </summary>
    private const string DonQuixote_ArrowStateId = "WHITE_MOON_ARROW";

    private const string DonQuixote_ArrowStateIdTwo = "WHITE_MOON_ARROW_P2";

    private static void Postfix(NCreature __instance)
    {
        try
        {
            Creature DonQuixote_Entity = __instance?.Entity;
            if (DonQuixote_Entity == null || DonQuixote_Entity.Monster is not DonQuixoteWhiteMoonKnight)
            {
                return;
            }

            string DonQuixote_next = DonQuixote_Entity.Monster.NextMove?.StateId;
            bool DonQuixote_Oath = string.Equals(DonQuixote_next, DonQuixote_ArrowStateId, StringComparison.Ordinal)
                || string.Equals(DonQuixote_next, DonQuixote_ArrowStateIdTwo, StringComparison.Ordinal);
            if (DonQuixote_Oath)
            {
                DonQuixoteWhiteMoonPose.DonQuixote_HoldBowAim(DonQuixote_Entity);
                return;
            }

            // 兜底：意图离开 OATH 时如果还端着弓（正常情况下松弦已经收势了），放回闲置。
            if (DonQuixoteWhiteMoonPose.DonQuixote_IsAiming(DonQuixote_Entity))
            {
                DonQuixoteWhiteMoonPose.DonQuixote_ResetOathCycle(DonQuixote_Entity);
                DonQuixoteWhiteMoonPose.DonQuixote_PlayIdle(DonQuixote_Entity);
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] white moon intent hook failed: " + DonQuixote_Exception.Message, 0);
        }
    }
}
