using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace DonQuixote;

/// <summary>
/// Plays Don Quixote's guard pose when an attack is completely absorbed by block (the base game would play the regular hit pose there).
/// </summary>
internal static class DonQuixoteCombatPose
{
    private const string DonQuixote_DefendAnim = "defend";

    private const string DonQuixote_IdleAnim = "idle_loop";

    private const float DonQuixote_DefendLength = 0.5f;

    private static readonly Dictionary<Creature, DateTime> DonQuixote_RecentGuard = new();

    private static bool DonQuixote_DefendAnimMissing;

    /// <summary>
    /// 已经提示过一次「不是我们的角色，跳过防御姿势」。
    /// </summary>
    private static bool DonQuixote_ForeignSkipLogged;

    /// <summary>
    /// 这个单位是不是本模组的堂吉诃德玩家。
    ///
    /// **必须过滤**：<see cref="Creature.DamageBlockInternal"/> 是全游戏共用的，
    /// 不过滤就会给队友 / 别的模组角色（多形态角色尤其明显）在 **track 0** 强播
    /// 我们骨架里的 defend + idle_loop，把人家形态的动画状态顶掉，
    /// 看起来就是「一进战斗（格挡几下）就变回初始形态」。
    /// </summary>
    private static bool DonQuixote_IsOurs(Creature DonQuixote_Creature)
    {
        try
        {
            return DonQuixote_Creature?.Player?.Character is DonQuixoteCharacter;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void DonQuixote_PlayGuard(Creature DonQuixote_Creature)
    {
        if (!DonQuixote_IsOurs(DonQuixote_Creature))
        {
            if (!DonQuixote_ForeignSkipLogged)
            {
                DonQuixote_ForeignSkipLogged = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] guard pose skipped: not our character "
                    + (DonQuixote_Creature?.Name.ToString() ?? "null"), 0);
            }

            return;
        }

        NCreature? DonQuixote_Node = DonQuixote_FindNode(DonQuixote_Creature);
        if (DonQuixote_Node == null || !DonQuixote_Node.HasSpineAnimation)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn("[DonQuixote] guard pose skipped: creature node or spine animation missing", 0);
            return;
        }

        if (DonQuixote_DefendAnimMissing)
        {
            return;
        }

        try
        {
            DonQuixote_Node.SpineAnimation.SetAnimation(DonQuixote_DefendAnim, false, 0);

            // 用户手改的 spine 里可能没有 defend 动画。
            string DonQuixote_current = DonQuixote_Node.SpineAnimation.GetCurrentAnimationName(0);
            if (!string.Equals(DonQuixote_current, DonQuixote_DefendAnim, StringComparison.OrdinalIgnoreCase))
            {
                DonQuixote_DefendAnimMissing = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    $"[DonQuixote] spine has no '{DonQuixote_DefendAnim}' animation (current: '{DonQuixote_current}'), guard pose disabled", 0);
                return;
            }

            DonQuixote_Node.SpineAnimation.AddAnimation(DonQuixote_IdleAnim, DonQuixote_DefendLength, true, 0);
            DonQuixote_RecentGuard[DonQuixote_Creature] = DateTime.UtcNow;
            DonQuixoteModEntry.DonQuixote_Logger?.Info("[DonQuixote] guard pose", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixote_DefendAnimMissing = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn($"[DonQuixote] guard pose failed: {DonQuixote_Exception.Message}", 0);
        }
    }

    /// <summary>
    /// True when the creature was just fully blocked, in which case the regular hit trigger must not overwrite the guard pose.
    /// </summary>
    public static bool DonQuixote_IsGuarding(Creature DonQuixote_Creature)
    {
        if (!DonQuixote_RecentGuard.TryGetValue(DonQuixote_Creature, out DateTime DonQuixote_Stamp))
        {
            return false;
        }

        if ((DateTime.UtcNow - DonQuixote_Stamp).TotalSeconds > 0.65)
        {
            DonQuixote_RecentGuard.Remove(DonQuixote_Creature);
            return false;
        }

        return true;
    }

    public static void DonQuixote_ClearGuard(Creature DonQuixote_Creature)
    {
        DonQuixote_RecentGuard.Remove(DonQuixote_Creature);
    }

    private static NCreature? DonQuixote_FindNode(Creature DonQuixote_Creature)
    {
        NCombatRoom? DonQuixote_Room = NCombatRoom.Instance;
        if (DonQuixote_Room == null)
        {
            return null;
        }

        foreach (NCreature DonQuixote_Node in DonQuixote_Room.CreatureNodes)
        {
            if (ReferenceEquals(DonQuixote_Node.Entity, DonQuixote_Creature))
            {
                return DonQuixote_Node;
            }
        }

        return null;
    }
}

/// <summary>
/// A guard pose only makes sense when block absorbed the whole attack.
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.DamageBlockInternal))]
internal static class DonQuixoteBlockedDamagePatch
{
    private static void Postfix(Creature __instance, decimal __0, decimal __result)
    {
        if (__result <= 0m || __result < __0)
        {
            return;
        }

        DonQuixoteCombatPose.DonQuixote_PlayGuard(__instance);
    }
}

/// <summary>
/// The base game fires the hit trigger for fully blocked attacks.
/// </summary>
[HarmonyPatch(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))]
internal static class DonQuixoteAnimationTriggerPatch
{
    private static bool Prefix(NCreature __instance, string trigger)
    {
        Creature? DonQuixote_Creature = __instance.Entity;
        if (DonQuixote_Creature == null)
        {
            return true;
        }

        // 老堂的死亡表现：不播 Dead，改播闪避姿势（原画水平反转，见 make_spine.py 的 mirrored_poses），
        // 随后由 DonQuixoteDeathSlide 按 Valencina 的两段三次方曲线把人往左甩出画面。
        if (trigger == "Dead"
            && DonQuixoteDeathSlide.DonQuixote_StartingDeathAnim
            && DonQuixoteDeathSlide.DonQuixote_IsDonQuixotePlayer(__instance))
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Info("[DonQuixote] death anim: 'Dead' -> 'Evade'", 0);
            // 防住动作的 0.65 秒保护窗口会拦掉紧接着的动作，死亡时先清掉。
            DonQuixoteCombatPose.DonQuixote_ClearGuard(DonQuixote_Creature);
            __instance.SetAnimationTrigger("Evade");
            return false;
        }

        // 结局对建筑师的那一击：不播通用 Attack，改播举长枪的姿势。
        if (trigger == "Attack"
            && DonQuixoteDeathSlide.DonQuixote_IsDonQuixotePlayer(__instance)
            && DonQuixoteArchitectAttack.DonQuixote_IsArchitectScene(DonQuixote_Creature))
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Info("[DonQuixote] architect attack anim -> lance pose", 0);
            DonQuixoteLancePose.DonQuixote_Play(DonQuixote_Creature);
            return false;
        }

        if (trigger == "Hit" && DonQuixoteCombatPose.DonQuixote_IsGuarding(DonQuixote_Creature))
        {
            return false;
        }

        if (trigger == "Hit")
        {
            DonQuixoteCombatPose.DonQuixote_ClearGuard(DonQuixote_Creature);
        }

        return true;
    }
}
