using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace DonQuixote;

/// <summary>
/// 结局对建筑师的攻击：老堂不播通用的 Attack，改播举长枪的姿势（<see cref="DonQuixoteLancePose"/>）。
/// </summary>
internal static class DonQuixoteArchitectAttack
{
    /// <summary>
    /// 判断当前是不是「建筑师」结局场景：场上有一个 Architect 敌人。
    /// 这个场景里玩家的攻击表现才换成举枪，普通战斗不受影响。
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
                return true;
            }
        }

        return false;
    }
}

