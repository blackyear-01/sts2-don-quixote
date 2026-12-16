using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using DonQuixote.Monsters;

namespace DonQuixote;

/// <summary>
/// 白月骑士这场战斗的通用工具。
/// </summary>
public static class DonQuixoteWhiteMoonRules
{
    /// <summary>
    /// 场上那个白月骑士（拿不到时返回 null）。
    /// </summary>
    public static Creature DonQuixote_FindBoss(Creature DonQuixote_context)
    {
        try
        {
            if (DonQuixote_context?.CombatState?.Creatures == null)
            {
                return null;
            }

            foreach (Creature DonQuixote_creature in DonQuixote_context.CombatState.Creatures)
            {
                if (DonQuixote_creature == null || DonQuixote_creature.IsDead)
                {
                    continue;
                }

                if (DonQuixote_creature.Monster is DonQuixoteWhiteMoonKnight)
                {
                    return DonQuixote_creature;
                }
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    /// <summary>
    /// 场上还活着的玩家。
    /// </summary>
    public static List<Creature> DonQuixote_Players(Creature DonQuixote_context)
    {
        List<Creature> DonQuixote_list = new List<Creature>();

        try
        {
            if (DonQuixote_context?.CombatState?.Creatures == null)
            {
                return DonQuixote_list;
            }

            foreach (Creature DonQuixote_creature in DonQuixote_context.CombatState.Creatures)
            {
                if (DonQuixote_creature != null && DonQuixote_creature.IsAlive && DonQuixote_creature.IsPlayer)
                {
                    DonQuixote_list.Add(DonQuixote_creature);
                }
            }
        }
        catch (Exception)
        {
        }

        return DonQuixote_list;
    }
}

/// <summary>
/// 「扎穿_箭矢_X」的外观：**自己画一支箭**插在角色身上，完全不碰原版的
/// <c>NImpaledArrowVfx</c> / <c>ArrowSlot</c>。
///
/// 为什么不用原版特效：
/// 1. 原版 <c>_Ready</c> 用 <c>visuals.VfxSpawnPosition.Position</c>（%CenterPos 相对它自己父节点的局部值）
///    定位，而我们把特效挂在 <c>NCreature.Visuals</c> 下 —— 基准不同，多人时每人各自站位，
///    偏移正好把箭挪到隔壁玩家身上（「箭扎到别人身上」就是这么来的）；
/// 2. 它内部还会把 <c>BackArrow</c> 节点 reparent 到角色身上，位置基于上面那个错的坐标，
///    改本体也拉不回来，只会多出一支飘着的箭头；
/// 3. 装了几个人工智能箭矢模组（TheFoolQOL / CrossbowFool）都会监听原版 <c>ArrowSlot</c> 和
///    <c>NImpaledArrowVfx</c>，凭空多出一堆干扰（日志里的 <c>No arrow surface for</c>、
///    <c>ImpaledArrow active=False</c>）。
///
/// 现在的做法：只要战斗里还有扎穿状态，就每 200ms 按「状态层数 = 箭的支数」对账，
/// 用角色自己的全局坐标（<see cref="NCreature.VfxSpawnPosition"/>）摆箭，谁的状态就插在谁身上。
/// 纯表现层，不参与联机同步。
/// </summary>
public static class DonQuixoteWhiteMoonImpaledVfx
{
    /// <summary>
    /// 一个扎穿状态对应的外观记录（一个状态可能插着好几支箭：层数 = 支数）。
    /// </summary>
    private sealed class DonQuixoteArrowEntry
    {
        public Creature DonQuixote_Owner;
        public PowerModel DonQuixote_Power;
        public Powers.DonQuixoteArrowColor DonQuixote_Color;
        public readonly List<Godot.Node2D> DonQuixote_Vfxes = new List<Godot.Node2D>();
    }

    /// <summary>
    /// 当前所有「插着箭」的状态。
    /// </summary>
    private static readonly List<DonQuixoteArrowEntry> DonQuixote_Entries =
        new List<DonQuixoteArrowEntry>();

    /// <summary>
    /// 对账用的主循环（订阅 <c>ProcessFrame</c>），没有箭时会被取消订阅。
    /// </summary>
    private static Godot.SceneTree DonQuixote_Tree;

    private static ulong DonQuixote_NextReconcileMs;

    private static int DonQuixote_IdleTicks;

    /// <summary>箭头贴图（从原版扎穿箭矢场景里抠出来复用，拿不到就用多边形兜底）。</summary>
    private static Godot.Texture2D DonQuixote_ArrowTexture;

    private static bool DonQuixote_TextureResolved;

    /// <summary>两次对账的最小间隔（毫秒）。</summary>
    private const ulong DonQuixote_ReconcileIntervalMs = 200;

    /// <summary>连续多少次对账都没发现扎穿状态就停掉轮询（200ms × 25 ≈ 5 秒）。</summary>
    private const int DonQuixote_IdleTicksToStop = 25;

    private static DonQuixoteArrowEntry DonQuixote_FindEntry(PowerModel DonQuixote_power)
    {
        if (DonQuixote_power == null)
        {
            return null;
        }

        foreach (DonQuixoteArrowEntry DonQuixote_entry in DonQuixote_Entries)
        {
            if (ReferenceEquals(DonQuixote_entry.DonQuixote_Power, DonQuixote_power))
            {
                return DonQuixote_entry;
            }
        }

        return null;
    }

    /// <summary>
    /// 让身上「插着的箭」数量和状态层数一致（层数 = 箭的支数）。
    /// 拿不到角色节点时不放弃：交给对账循环下一拍再补。
    /// </summary>
    public static void DonQuixote_Sync(
        Creature DonQuixote_owner,
        PowerModel DonQuixote_power,
        Powers.DonQuixoteArrowColor DonQuixote_color,
        int DonQuixote_count)
    {
        try
        {
            if (DonQuixote_owner == null || DonQuixote_power == null)
            {
                return;
            }

            if (DonQuixote_owner.Player == null)
            {
                // 只有玩家会被扎穿。
                return;
            }

            int DonQuixote_target = Math.Max(0, DonQuixote_count);
            DonQuixoteArrowEntry DonQuixote_entry = DonQuixote_FindEntry(DonQuixote_power);

            if (DonQuixote_target == 0)
            {
                if (DonQuixote_entry != null)
                {
                    DonQuixote_RemoveEntry(DonQuixote_entry);
                }

                return;
            }

            if (DonQuixote_entry == null)
            {
                DonQuixote_entry = new DonQuixoteArrowEntry
                {
                    DonQuixote_Owner = DonQuixote_owner,
                    DonQuixote_Power = DonQuixote_power,
                    DonQuixote_Color = DonQuixote_color,
                };
                DonQuixote_Entries.Add(DonQuixote_entry);
            }

            // 先收回多出来的箭（层数下降 / 状态被清掉）。
            while (DonQuixote_entry.DonQuixote_Vfxes.Count > DonQuixote_target)
            {
                int DonQuixote_last = DonQuixote_entry.DonQuixote_Vfxes.Count - 1;
                Godot.Node2D DonQuixote_extra = DonQuixote_entry.DonQuixote_Vfxes[DonQuixote_last];
                DonQuixote_entry.DonQuixote_Vfxes.RemoveAt(DonQuixote_last);
                DonQuixote_RetireVisual(DonQuixote_extra);
            }

            while (DonQuixote_entry.DonQuixote_Vfxes.Count < DonQuixote_target)
            {
                NCreature DonQuixote_node = NCombatRoom.Instance?.GetCreatureNode(DonQuixote_owner);
                if (DonQuixote_node == null || DonQuixote_node.Visuals == null)
                {
                    // 角色节点这一刻还没就绪（射箭后别人正在收招 / 换姿势）。
                    // 不放弃：对账循环下一拍继续补。
                    DonQuixote_EnsurePolling();
                    return;
                }

                int DonQuixote_index = DonQuixote_entry.DonQuixote_Vfxes.Count;

                Godot.Node2D DonQuixote_vfx = DonQuixote_BuildArrow(DonQuixote_color, DonQuixote_index);
                if (DonQuixote_vfx == null)
                {
                    DonQuixote_EnsurePolling();
                    return;
                }

                DonQuixote_node.Visuals.AddChildSafely(DonQuixote_vfx);
                DonQuixote_PlaceArrow(DonQuixote_vfx, DonQuixote_node, DonQuixote_index);

                DonQuixote_entry.DonQuixote_Vfxes.Add(DonQuixote_vfx);

                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] impaled arrow vfx attached (" + DonQuixote_color
                    + ", #" + (DonQuixote_index + 1) + ") on " + DonQuixote_owner.Name
                    + " at " + DonQuixote_node.VfxSpawnPosition, 0);
            }

            DonQuixote_EnsurePolling();
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] impaled arrow vfx failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    public static void DonQuixote_Attach(
        Creature DonQuixote_owner,
        PowerModel DonQuixote_power,
        Powers.DonQuixoteArrowColor DonQuixote_color)
    {
        DonQuixote_Sync(DonQuixote_owner, DonQuixote_power, DonQuixote_color, 1);
    }

    public static void DonQuixote_Detach(Creature DonQuixote_owner, PowerModel DonQuixote_power)
    {
        DonQuixote_Sync(DonQuixote_owner, DonQuixote_power, Powers.DonQuixoteArrowColor.White, 0);
    }

    /// <summary>
    /// 箭头贴图只解析一次：从原版的扎穿箭矢场景里把 <c>ArrowFg</c> 的纹理抠出来用。
    /// 拿不到就走多边形兜底，不会因此没有箭。
    /// </summary>
    private static Godot.Texture2D DonQuixote_ResolveTexture()
    {
        if (DonQuixote_TextureResolved)
        {
            return DonQuixote_ArrowTexture;
        }

        DonQuixote_TextureResolved = true;

        try
        {
            Godot.PackedScene DonQuixote_scene = PreloadManager.Cache.GetScene(
                "res://scenes/vfx/impaled_arrow_vfx.tscn");

            if (DonQuixote_scene != null)
            {
                Godot.Node DonQuixote_instance = DonQuixote_scene.Instantiate();
                if (DonQuixote_instance != null)
                {
                    Godot.Sprite2D DonQuixote_sprite =
                        DonQuixote_instance.GetNodeOrNull<Godot.Sprite2D>("FrontArrow/ArrowFg");

                    if (DonQuixote_sprite?.Texture != null)
                    {
                        DonQuixote_ArrowTexture = DonQuixote_sprite.Texture;
                    }

                    DonQuixote_instance.Free();
                }
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] impaled arrow texture failed: " + DonQuixote_Exception.Message, 0);
        }

        return DonQuixote_ArrowTexture;
    }

    /// <summary>
    /// 造一支箭（自己画，不依赖原版的任何箭矢节点）。
    /// </summary>
    private static Godot.Node2D DonQuixote_BuildArrow(
        Powers.DonQuixoteArrowColor DonQuixote_color,
        int DonQuixote_index)
    {
        Godot.Node2D DonQuixote_root = new Godot.Node2D
        {
            Name = "DonQuixoteImpaledArrow_" + DonQuixote_index,
            // 插在身上的箭要在角色之上。
            ZIndex = 40,
        };

        Godot.Texture2D DonQuixote_texture = DonQuixote_ResolveTexture();

        if (DonQuixote_texture != null)
        {
            Godot.Sprite2D DonQuixote_sprite = new Godot.Sprite2D
            {
                Texture = DonQuixote_texture,
            };
            DonQuixote_root.AddChild(DonQuixote_sprite);
        }
        else
        {
            // 兜底：木杆 + 铁箭头，简单但一定画得出来。
            Godot.Polygon2D DonQuixote_shaft = new Godot.Polygon2D
            {
                Polygon = new[]
                {
                    new Godot.Vector2(-2.5f, -34f),
                    new Godot.Vector2(2.5f, -34f),
                    new Godot.Vector2(2.5f, 24f),
                    new Godot.Vector2(-2.5f, 24f),
                },
                Color = new Godot.Color(0.55f, 0.4f, 0.22f),
            };
            DonQuixote_root.AddChild(DonQuixote_shaft);

            Godot.Polygon2D DonQuixote_tip = new Godot.Polygon2D
            {
                Polygon = new[]
                {
                    new Godot.Vector2(-6f, 24f),
                    new Godot.Vector2(6f, 24f),
                    new Godot.Vector2(0f, 42f),
                },
                Color = new Godot.Color(0.78f, 0.78f, 0.84f),
            };
            DonQuixote_root.AddChild(DonQuixote_tip);
        }

        DonQuixote_root.Modulate = DonQuixote_Tint(DonQuixote_color);
        DonQuixote_root.RotationDegrees = DonQuixote_index == 0
            ? 8f
            : 8f + 14f * DonQuixote_index - 7f;

        return DonQuixote_root;
    }

    /// <summary>
    /// 四种箭的颜色微调（同一张箭头贴图，靠染色区分）。
    /// </summary>
    private static Godot.Color DonQuixote_Tint(Powers.DonQuixoteArrowColor DonQuixote_color)
    {
        switch (DonQuixote_color)
        {
            case Powers.DonQuixoteArrowColor.Red:
                return new Godot.Color(1f, 0.62f, 0.62f);
            case Powers.DonQuixoteArrowColor.Blue:
                return new Godot.Color(0.66f, 0.82f, 1f);
            case Powers.DonQuixoteArrowColor.Black:
                return new Godot.Color(0.52f, 0.52f, 0.6f);
            default:
                return Godot.Colors.White;
        }
    }

    /// <summary>
    /// 把箭摆到目标角色的视觉中心（<see cref="NCreature.VfxSpawnPosition"/> 本身就是全局坐标）。
    /// </summary>
    private static void DonQuixote_PlaceArrow(
        Godot.Node2D DonQuixote_vfx,
        NCreature DonQuixote_node,
        int DonQuixote_index)
    {
        if (DonQuixote_vfx == null || DonQuixote_node == null)
        {
            return;
        }

        if (!Godot.GodotObject.IsInstanceValid(DonQuixote_vfx)
            || !Godot.GodotObject.IsInstanceValid(DonQuixote_node))
        {
            return;
        }

        Godot.Vector2 DonQuixote_base = DonQuixote_node.VfxSpawnPosition;
        DonQuixote_vfx.GlobalPosition = DonQuixote_base + new Godot.Vector2(
            13f * DonQuixote_index - 6.5f, 6f * DonQuixote_index);
    }

    /// <summary>
    /// 收箭：往上飘一点并淡出，然后释放。
    /// </summary>
    private static void DonQuixote_RetireVisual(Godot.Node2D DonQuixote_vfx)
    {
        if (DonQuixote_vfx == null || !Godot.GodotObject.IsInstanceValid(DonQuixote_vfx))
        {
            return;
        }

        try
        {
            if (!DonQuixote_vfx.IsInsideTree())
            {
                DonQuixote_vfx.QueueFree();
                return;
            }

            Godot.Tween DonQuixote_tween = DonQuixote_vfx.CreateTween();
            DonQuixote_tween.TweenProperty(DonQuixote_vfx, "modulate:a", 0f, 0.18f);
            DonQuixote_tween.Parallel().TweenProperty(
                DonQuixote_vfx, "position:y", DonQuixote_vfx.Position.Y - 28f, 0.2f);
            DonQuixote_tween.TweenCallback(Godot.Callable.From(DonQuixote_vfx.QueueFree));
        }
        catch (Exception)
        {
            try
            {
                DonQuixote_vfx.QueueFree();
            }
            catch (Exception)
            {
            }
        }
    }

    private static void DonQuixote_RemoveEntry(DonQuixoteArrowEntry DonQuixote_entry)
    {
        if (DonQuixote_entry == null)
        {
            return;
        }

        DonQuixote_Entries.Remove(DonQuixote_entry);

        foreach (Godot.Node2D DonQuixote_vfx in DonQuixote_entry.DonQuixote_Vfxes)
        {
            DonQuixote_RetireVisual(DonQuixote_vfx);
        }

        DonQuixote_entry.DonQuixote_Vfxes.Clear();
    }

    private static void DonQuixote_EnsurePolling()
    {
        if (DonQuixote_Tree != null && Godot.GodotObject.IsInstanceValid(DonQuixote_Tree))
        {
            return;
        }

        Godot.SceneTree DonQuixote_candidate = Godot.Engine.GetMainLoop() as Godot.SceneTree;
        if (DonQuixote_candidate == null)
        {
            return;
        }

        DonQuixote_Tree = DonQuixote_candidate;
        DonQuixote_Tree.ProcessFrame += DonQuixote_OnProcessFrame;
        DonQuixote_NextReconcileMs = 0;
        DonQuixote_IdleTicks = 0;
    }

    private static void DonQuixote_StopPolling()
    {
        if (DonQuixote_Tree != null && Godot.GodotObject.IsInstanceValid(DonQuixote_Tree))
        {
            DonQuixote_Tree.ProcessFrame -= DonQuixote_OnProcessFrame;
        }

        DonQuixote_Tree = null;
    }

    private static void DonQuixote_OnProcessFrame()
    {
        ulong DonQuixote_now = Godot.Time.GetTicksMsec();
        if (DonQuixote_now < DonQuixote_NextReconcileMs)
        {
            return;
        }

        DonQuixote_NextReconcileMs = DonQuixote_now + DonQuixote_ReconcileIntervalMs;
        DonQuixote_Reconcile();
    }

    /// <summary>
    /// 按战斗状态对账：每个带扎穿的玩家身上都该有「层数」支箭，别人身上一支都不该多。
    /// 纯表现层，不参与联机同步。
    /// </summary>
    private static void DonQuixote_Reconcile()
    {
        try
        {
            NCombatRoom DonQuixote_room = NCombatRoom.Instance;
            if (DonQuixote_room == null)
            {
                if (DonQuixote_Entries.Count > 0)
                {
                    foreach (DonQuixoteArrowEntry DonQuixote_entry
                        in DonQuixote_Entries.ToArray())
                    {
                        DonQuixote_RemoveEntry(DonQuixote_entry);
                    }
                }

                DonQuixote_StopPolling();
                return;
            }

            // 1) 状态已经不在（层数归零 / 主人死了 / 被移除）的，收箭。
            // 2) 层数与箭数不一致的补齐或收掉，不用等下一次层数变化。
            // 3) 位置对账：角色换姿势 / 站位变了，箭还得在它自己身上。
            foreach (DonQuixoteArrowEntry DonQuixote_entry in DonQuixote_Entries.ToArray())
            {
                Creature DonQuixote_owner = DonQuixote_entry.DonQuixote_Owner;
                PowerModel DonQuixote_power = DonQuixote_entry.DonQuixote_Power;

                bool DonQuixote_alive = DonQuixote_owner != null && DonQuixote_power != null
                    && !DonQuixote_owner.IsDead
                    && DonQuixote_power.Amount > 0m
                    && DonQuixote_owner.Powers.Contains(DonQuixote_power);

                if (!DonQuixote_alive)
                {
                    DonQuixote_RemoveEntry(DonQuixote_entry);
                    continue;
                }

                int DonQuixote_amount = Math.Max(1, (int)DonQuixote_power.Amount);
                if (DonQuixote_entry.DonQuixote_Vfxes.Count != DonQuixote_amount)
                {
                    DonQuixote_Sync(
                        DonQuixote_owner,
                        DonQuixote_power,
                        DonQuixote_entry.DonQuixote_Color,
                        DonQuixote_amount);
                    continue;
                }

                NCreature DonQuixote_node = DonQuixote_room.GetCreatureNode(DonQuixote_owner);
                for (int DonQuixote_i = 0;
                    DonQuixote_i < DonQuixote_entry.DonQuixote_Vfxes.Count;
                    DonQuixote_i++)
                {
                    DonQuixote_PlaceArrow(
                        DonQuixote_entry.DonQuixote_Vfxes[DonQuixote_i],
                        DonQuixote_node,
                        DonQuixote_i);
                }
            }

            // 4) 反向对账：战斗里新挂上的扎穿状态，这一拍就要有箭。
            //    （客户端不重跑 AfterApplied 时，这里是唯一的补挂点。）
            bool DonQuixote_found = false;

            foreach (NCreature DonQuixote_node in DonQuixote_room.CreatureNodes)
            {
                Creature DonQuixote_creature = DonQuixote_node?.Entity;
                if (DonQuixote_creature == null || DonQuixote_creature.IsDead
                    || !DonQuixote_creature.IsPlayer)
                {
                    continue;
                }

                foreach (PowerModel DonQuixote_power in DonQuixote_creature.Powers)
                {
                    if (DonQuixote_power is not Powers.DonQuixotePowerImpaledBase DonQuixote_impaled)
                    {
                        continue;
                    }

                    DonQuixote_found = true;
                    DonQuixote_Sync(
                        DonQuixote_creature,
                        DonQuixote_power,
                        DonQuixote_impaled.DonQuixote_ColorValue,
                        Math.Max(1, (int)DonQuixote_power.Amount));
                }
            }

            if (DonQuixote_found || DonQuixote_Entries.Count > 0)
            {
                DonQuixote_IdleTicks = 0;
                return;
            }

            if (++DonQuixote_IdleTicks >= DonQuixote_IdleTicksToStop)
            {
                DonQuixote_StopPolling();
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            // 对账失败不能让表现层把游戏搞崩，下一拍继续。
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] impaled arrow reconcile failed: " + DonQuixote_Exception.Message, 0);
        }
    }
}
