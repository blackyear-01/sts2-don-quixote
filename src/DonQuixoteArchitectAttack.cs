using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;

namespace DonQuixote;

/// <summary>
/// 结局对建筑师的攻击：老堂不播通用的 Attack，改播举长枪的姿势（<see cref="DonQuixoteLancePose"/>）。
///
/// 另外兜一件事：<c>TheArchitect.OnRoomEnter</c> 里是拿
/// <c>NCombatRoom.Instance.CreatureNodes.FirstOrDefault(Side == Enemy)</c> 找建筑师的，
/// 但 VisualOnly 的事件房间在那一刻敌人节点可能还没建好（spine 资源是异步加载的），
/// 一旦拿空，<c>AnimPlayerAttackIfNecessary</c> 就直接 return false —— 整个「老堂冲上去打建筑师」
/// 的演出（伤害数字 / 火花 / vfx / 震屏）全都不会发生。这里等节点出现后把字段补回去。
/// </summary>
internal static class DonQuixoteArchitectAttack
{
    private static bool DonQuixote_LoggedScene;

    /// <summary>
    /// 判断当前是不是「建筑师」结局场景。这个场景里玩家的攻击表现才换成举枪，普通战斗不受影响。
    /// </summary>
    public static bool DonQuixote_IsArchitectScene(Creature DonQuixote_Creature)
    {
        if (DonQuixote_Creature == null)
        {
            return false;
        }

        if (DonQuixote_Creature.CombatState != null)
        {
            foreach (Creature DonQuixote_Enemy in DonQuixote_Creature.CombatState.Enemies)
            {
                if (DonQuixote_Enemy?.Monster is Architect)
                {
                    DonQuixote_LogScene("combat state");
                    return true;
                }
            }
        }

        // 事件房间不一定会走完整的 CombatState，再按场上节点兜一次底。
        NCombatRoom? DonQuixote_Room = NCombatRoom.Instance;
        if (DonQuixote_Room == null)
        {
            return false;
        }

        foreach (NCreature DonQuixote_Node in DonQuixote_Room.CreatureNodes)
        {
            if (DonQuixote_Node?.Entity?.Monster is Architect)
            {
                DonQuixote_LogScene("creature nodes");
                return true;
            }
        }

        // 建筑师结局是 VisualOnly 的演出房间：里面只有演出用的敌人和玩家，
        // 而且这一刻敌人节点可能还没建好（见类注释）。这个模式下老堂的攻击一律走举枪。
        if (DonQuixote_Room.Mode == CombatRoomMode.VisualOnly)
        {
            DonQuixote_LogScene("visual only room");
            return true;
        }

        return false;
    }

    private static void DonQuixote_LogScene(string DonQuixote_Channel)
    {
        if (DonQuixote_LoggedScene)
        {
            return;
        }

        DonQuixote_LoggedScene = true;
        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] architect scene detected (" + DonQuixote_Channel + "), attack anim -> lance pose",
            0);
    }

    private static readonly AccessTools.FieldRef<TheArchitect, Creature> DonQuixote_ArchitectCreatureRef =
        AccessTools.FieldRefAccess<TheArchitect, Creature>("_architectCreature");

    /// <summary>
    /// OnRoomEnter 之后调用：ArchitectCreature 拿空时，等敌人节点建好再补上。
    /// </summary>
    public static void DonQuixote_EnsureArchitectCreature(TheArchitect DonQuixote_Event)
    {
        if (DonQuixote_Event == null)
        {
            return;
        }

        try
        {
            if (DonQuixote_ArchitectCreatureRef(DonQuixote_Event) != null)
            {
                return;
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] architect field lookup failed: " + DonQuixote_Exception.Message, 0);
            return;
        }

        NCombatRoom? DonQuixote_Room = NCombatRoom.Instance;
        if (DonQuixote_Room == null || !GodotObject.IsInstanceValid(DonQuixote_Room))
        {
            return;
        }

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] architect creature missing at OnRoomEnter, waiting for enemy node", 0);

        _ = DonQuixote_WaitForArchitect(DonQuixote_Event, DonQuixote_Room);
    }

    private static async Task DonQuixote_WaitForArchitect(TheArchitect DonQuixote_Event, NCombatRoom DonQuixote_Room)
    {
        for (int DonQuixote_Frame = 0; DonQuixote_Frame < 600; DonQuixote_Frame++)
        {
            if (DonQuixote_Event == null
                || !GodotObject.IsInstanceValid(DonQuixote_Room)
                || !DonQuixote_Room.IsInsideTree())
            {
                return;
            }

            Creature? DonQuixote_Enemy = DonQuixote_Room.CreatureNodes
                .Select(DonQuixote_Node => DonQuixote_Node?.Entity)
                .FirstOrDefault(DonQuixote_Entity => DonQuixote_Entity != null
                    && DonQuixote_Entity.Side == CombatSide.Enemy);

            if (DonQuixote_Enemy != null)
            {
                DonQuixote_ArchitectCreatureRef(DonQuixote_Event) = DonQuixote_Enemy;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] architect creature recovered: " + DonQuixote_Enemy.Name, 0);
                return;
            }

            await DonQuixote_Room.ToSignal(
                DonQuixote_Room.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }
}

/// <summary>
/// 建筑师事件进场后补一次 ArchitectCreature（见 <see cref="DonQuixoteArchitectAttack"/> 的说明）。
/// </summary>
[HarmonyPatch(typeof(TheArchitect), nameof(TheArchitect.OnRoomEnter))]
internal static class DonQuixoteArchitectRoomPatch
{
    private static void Postfix(TheArchitect __instance)
    {
        DonQuixoteArchitectAttack.DonQuixote_EnsureArchitectCreature(__instance);
    }
}
