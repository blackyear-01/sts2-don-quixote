using System;
using DonQuixote.Powers;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace DonQuixote;

/// <summary>
/// 「心-勇敢的骑士」在身上期间，角色身后持续烧着一团金色心焰（Limbus 战斗小人「心」素材）。
///
/// 层级要求（用户明确）：
/// - 在角色<b>身后</b>，不是替换战斗背景；
/// - 比角色大一点，但<b>不覆盖</b>角色本体；
/// - 也<b>不能被背景吞掉</b>。
///
/// 做法沿用血刺（<see cref="DonQuixoteClotSpike"/>）那一套：节点挂在 <c>NCreatureVisuals</c> 下、
/// z_index 与身体同组（0），树序排在 <c>%Visuals</c>（身体）之前 —— 于是画在身体背后，
/// 但仍处在人物图层组里（背景是 -10 的 SceneContainer，盖不到它）。
///
/// 播放：152 帧全帧、15fps（0.5 倍速），首尾差 4.9 灰度级硬循环会跳，所以按 0→151→0 来回放，
/// 接缝天然无缝。状态消失时淡出释放。
/// </summary>
internal static class DonQuixoteBraveHeartFlame
{
    public const string DonQuixote_NodeName = "DonQuixoteBraveHeartFlame";

    private const string DonQuixote_Path = "res://DonQuixote/images/vfx/brave_heart_flame_sheet.png";

    /// <summary>淡出期间防止重复触发释放。</summary>
    private const string DonQuixote_FinishingMeta = "DonQuixoteBraveHeartFlameFinishing";

    // 必须与 tools/gen_brave_heart_flame.py 的输出一致。
    private const int DonQuixote_FrameWidth = 232;

    private const int DonQuixote_FrameHeight = 241;

    private const int DonQuixote_Cols = 8;

    private const int DonQuixote_FrameCount = 152;

    /// <summary>源素材 30fps，这里 15fps = 0.5 倍速，火焰慢而稳。</summary>
    private const float DonQuixote_Fps = 15f;

    /// <summary>
    /// 整帧（含上下留白）高度 / 角色身体高度。火焰本体约占整帧 86%，所以实际略大于角色。
    /// </summary>
    private const float DonQuixote_HeightRatio = 1.32f;

    private const float DonQuixote_FadeIn = 0.3f;

    private const float DonQuixote_FadeOut = 0.4f;

    /// <summary>读档/跨战斗恢复时的探测延迟（等 Bounds 与状态列表就位）。</summary>
    private const double DonQuixote_RestoreProbeDelay = 0.6;

    private static Texture2D DonQuixote_Sheet;

    private static bool DonQuixote_SheetResolved;

    /// <summary>自检用：素材是否打进 PCK。</summary>
    public static string DonQuixote_Probe()
    {
        Texture2D DonQuixote_texture = DonQuixote_LoadSheet();
        return $"texture={(DonQuixote_texture != null ? "ok" : "missing")} "
            + $"frames={DonQuixote_FrameCount} fps={DonQuixote_Fps:0} pingpong smoothing=152 "
            + $"sheet={DonQuixote_Cols}x{(DonQuixote_FrameCount + DonQuixote_Cols - 1) / DonQuixote_Cols}";
    }

    /// <summary>生物身上是否挂着会点火的状态（心-勇敢的骑士 / 心-认清现实的决绝）。</summary>
    public static bool DonQuixote_HasBraveHeart(Creature DonQuixote_Creature)
    {
        if (DonQuixote_Creature == null)
        {
            return false;
        }

        var DonQuixote_powers = DonQuixote_Creature.Powers;
        for (int DonQuixote_i = 0; DonQuixote_i < DonQuixote_powers.Count; DonQuixote_i++)
        {
            PowerModel DonQuixote_power = DonQuixote_powers[DonQuixote_i];
            if (DonQuixote_power == null || DonQuixote_power.Amount <= 0)
            {
                continue;
            }

            if (DonQuixote_power is DonQuixotePowerBraveHeart || DonQuixote_power is DonQuixotePowerClearEyes)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>这个状态是否属于「心」系（会点火的那两个）。</summary>
    private static bool DonQuixote_IsHeartPower(PowerModel DonQuixote_Power)
    {
        return DonQuixote_Power is DonQuixotePowerBraveHeart || DonQuixote_Power is DonQuixotePowerClearEyes;
    }

    /// <summary>
    /// 施加路径入口：<see cref="DonQuixotePowerBraveHeart"/> 落到某个生物身上的瞬间起焰。
    /// </summary>
    public static void DonQuixote_OnPowerApplied(Creature DonQuixote_Target, PowerModel DonQuixote_Power)
    {
        try
        {
            if (DonQuixote_Target == null || !DonQuixote_IsHeartPower(DonQuixote_Power))
            {
                return;
            }

            NCreature DonQuixote_Node = DonQuixote_Target.GetCreatureNode();
            if (DonQuixote_Node == null || !GodotObject.IsInstanceValid(DonQuixote_Node))
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] brave heart flame: applied but no creature node in room", 0);
                return;
            }

            DonQuixote_Play(DonQuixote_Node);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                $"[DonQuixote] brave heart flame on-applied failed: {DonQuixote_Exception}", 0);
        }
    }

    /// <summary>
    /// 移除路径入口：状态没了就把心焰淡出撤掉。
    /// </summary>
    public static void DonQuixote_OnPowerRemoved(Creature DonQuixote_Target, PowerModel DonQuixote_Power)
    {
        try
        {
            if (DonQuixote_Target == null || !DonQuixote_IsHeartPower(DonQuixote_Power))
            {
                return;
            }

            NCreature DonQuixote_Node = DonQuixote_Target.GetCreatureNode();
            if (DonQuixote_Node == null || !GodotObject.IsInstanceValid(DonQuixote_Node))
            {
                return;
            }

            // 两个「心」状态可能同时挂着：掉了一个但另一个还在，火焰继续烧。
            if (DonQuixote_HasBraveHeart(DonQuixote_Target))
            {
                return;
            }

            DonQuixote_Finish(DonQuixote_Node);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                $"[DonQuixote] brave heart flame on-removed failed: {DonQuixote_Exception}", 0);
        }
    }

    /// <summary>
    /// 读档 / 跨战斗恢复：生物节点就绪后延迟一点探测一次，身上有心焰状态就补上。
    /// </summary>
    public static void DonQuixote_OnCreatureReady(NCreature DonQuixote_Node)
    {
        try
        {
            if (DonQuixote_Node == null || !GodotObject.IsInstanceValid(DonQuixote_Node))
            {
                return;
            }

            SceneTree DonQuixote_tree = DonQuixote_Node.GetTree();
            if (DonQuixote_tree == null)
            {
                return;
            }

            SceneTreeTimer DonQuixote_timer = DonQuixote_tree.CreateTimer(DonQuixote_RestoreProbeDelay);
            if (DonQuixote_timer == null)
            {
                return;
            }

            DonQuixote_timer.Timeout += () =>
            {
                try
                {
                    if (DonQuixote_Node == null || !GodotObject.IsInstanceValid(DonQuixote_Node))
                    {
                        return;
                    }

                    Creature DonQuixote_entity = DonQuixote_Node.Entity;
                    if (DonQuixote_entity == null || !DonQuixote_entity.IsAlive)
                    {
                        return;
                    }

                    if (DonQuixote_HasBraveHeart(DonQuixote_entity))
                    {
                        DonQuixote_Play(DonQuixote_Node);
                    }
                }
                catch (Exception DonQuixote_Exception)
                {
                    DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                        $"[DonQuixote] brave heart flame restore probe failed: {DonQuixote_Exception.Message}", 0);
                }
            };
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                $"[DonQuixote] brave heart flame restore hook failed: {DonQuixote_Exception.Message}", 0);
        }
    }

    /// <summary>
    /// 在角色身后点起心焰并一直循环播放；已经有一团就不再重复建。
    /// </summary>
    public static void DonQuixote_Play(NCreature DonQuixote_Node)
    {
        if (DonQuixote_Node == null || !GodotObject.IsInstanceValid(DonQuixote_Node))
        {
            return;
        }

        NCreatureVisuals DonQuixote_Visuals = DonQuixote_Node.Visuals;
        if (DonQuixote_Visuals == null || !GodotObject.IsInstanceValid(DonQuixote_Visuals))
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                $"[DonQuixote] brave heart flame skipped: no visuals on {DonQuixote_Node.Name}", 0);
            return;
        }

        // 已经在烧了（比如 Apply 先到、Ready 的探测后到）：保持原样，别闪一下重来。
        Node DonQuixote_existing = DonQuixote_Visuals.GetNodeOrNull(DonQuixote_NodeName);
        if (DonQuixote_existing != null && GodotObject.IsInstanceValid(DonQuixote_existing))
        {
            return;
        }

        Texture2D DonQuixote_sheet = DonQuixote_LoadSheet();
        if (DonQuixote_sheet == null)
        {
            return;
        }

        AtlasTexture DonQuixote_atlas = new AtlasTexture
        {
            Atlas = DonQuixote_sheet,
            Region = new Rect2(0f, 0f, DonQuixote_FrameWidth, DonQuixote_FrameHeight),
        };

        // z_index 0 = 与身体同一绘制组；树序会被挪到身体之前，于是落在角色背后。
        Node2D DonQuixote_root = new Node2D
        {
            Name = DonQuixote_NodeName,
            ZIndex = 0,
            Modulate = new Color(1f, 1f, 1f, 0f),
        };

        Sprite2D DonQuixote_sprite = new Sprite2D
        {
            Name = "sprite",
            Texture = DonQuixote_atlas,
            Centered = true,
        };
        DonQuixote_root.AddChild(DonQuixote_sprite);

        DonQuixote_Visuals.AddChild(DonQuixote_root);

        // 挪到身体（%Visuals）之前：宁可是「背景之上、角色之下」。
        Node DonQuixote_Body = DonQuixote_Visuals.GetNodeOrNull("Visuals");
        if (DonQuixote_Body != null && GodotObject.IsInstanceValid(DonQuixote_Body))
        {
            DonQuixote_Visuals.MoveChild(DonQuixote_root, DonQuixote_Body.GetIndex());
        }
        else
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                $"[DonQuixote] brave heart flame: no %Visuals body on {DonQuixote_Node.Name},"
                + " flame may draw over the body", 0);
        }

        DonQuixote_RefreshGeometry(DonQuixote_Node, DonQuixote_root);

        Tween DonQuixote_fadeIn = DonQuixote_root.CreateTween();
        DonQuixote_fadeIn.TweenProperty(DonQuixote_root, "modulate:a", 1f, DonQuixote_FadeIn);

        int DonQuixote_phase = 0;
        int DonQuixote_tick = 0;

        Timer DonQuixote_timer = new Timer
        {
            Name = "DonQuixoteBraveHeartFlameTick",
            WaitTime = 1.0 / DonQuixote_Fps,
            Autostart = true,
        };

        DonQuixote_timer.Timeout += () =>
        {
            if (!GodotObject.IsInstanceValid(DonQuixote_root))
            {
                return;
            }

            if (DonQuixote_root.HasMeta(DonQuixote_FinishingMeta))
            {
                return;
            }

            // 身体尺寸可能因为形态/缩放变化，每帧对齐一次（Bounds 在布局后才有值）。
            DonQuixote_RefreshGeometry(DonQuixote_Node, DonQuixote_root);

            Creature DonQuixote_entity = DonQuixote_Node.Entity;
            DonQuixote_tick++;
            // 每 0.8 秒兜底一次：角色没了 / 状态掉了（RemovePowerInternal 没走到时）就收场。
            if (DonQuixote_tick % 12 == 0
                && (DonQuixote_entity == null
                    || !DonQuixote_entity.IsAlive
                    || !DonQuixote_HasBraveHeart(DonQuixote_entity)))
            {
                DonQuixote_Finish(DonQuixote_Node);
                return;
            }

            // 0 → 151 → 0 来回放：素材首尾差 4.9 灰度级，硬循环会看出一下跳。
            int DonQuixote_span = DonQuixote_FrameCount * 2 - 2;
            DonQuixote_phase = (DonQuixote_phase + 1) % DonQuixote_span;
            int DonQuixote_frame = DonQuixote_phase < DonQuixote_FrameCount
                ? DonQuixote_phase
                : DonQuixote_span - DonQuixote_phase;

            int DonQuixote_col = DonQuixote_frame % DonQuixote_Cols;
            int DonQuixote_row = DonQuixote_frame / DonQuixote_Cols;
            DonQuixote_atlas.Region = new Rect2(
                DonQuixote_col * DonQuixote_FrameWidth,
                DonQuixote_row * DonQuixote_FrameHeight,
                DonQuixote_FrameWidth,
                DonQuixote_FrameHeight);
        };

        DonQuixote_root.AddChild(DonQuixote_timer);

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            $"[DonQuixote] brave heart flame play on {DonQuixote_Node.Name}"
            + $" frames={DonQuixote_FrameCount} fps={DonQuixote_Fps:0} loop=pingpong", 0);
    }

    /// <summary>
    /// 状态消失 / 角色没了：淡出后释放。重复调用只算一次。
    /// </summary>
    public static void DonQuixote_Finish(NCreature DonQuixote_Node)
    {
        if (DonQuixote_Node == null || !GodotObject.IsInstanceValid(DonQuixote_Node))
        {
            return;
        }

        NCreatureVisuals DonQuixote_Visuals = DonQuixote_Node.Visuals;
        if (DonQuixote_Visuals == null || !GodotObject.IsInstanceValid(DonQuixote_Visuals))
        {
            return;
        }

        Node DonQuixote_existing = DonQuixote_Visuals.GetNodeOrNull(DonQuixote_NodeName);
        if (DonQuixote_existing is not Node2D DonQuixote_root || !GodotObject.IsInstanceValid(DonQuixote_root))
        {
            return;
        }

        if (DonQuixote_root.HasMeta(DonQuixote_FinishingMeta))
        {
            return;
        }

        DonQuixote_root.SetMeta(DonQuixote_FinishingMeta, true);

        Node DonQuixote_timer = DonQuixote_root.GetNodeOrNull("DonQuixoteBraveHeartFlameTick");
        if (DonQuixote_timer is Timer DonQuixote_typedTimer
            && GodotObject.IsInstanceValid(DonQuixote_typedTimer))
        {
            DonQuixote_typedTimer.Stop();
        }

        Tween DonQuixote_fadeOut = DonQuixote_root.CreateTween();
        DonQuixote_fadeOut.TweenProperty(DonQuixote_root, "modulate:a", 0f, DonQuixote_FadeOut);
        DonQuixote_fadeOut.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(DonQuixote_root))
            {
                DonQuixote_root.QueueFree();
            }
        }));
    }

    /// <summary>
    /// 位置 = 身体矩形中心；缩放 = 身体高度 × <see cref="DonQuixote_HeightRatio"/> / 帧高。
    /// </summary>
    private static void DonQuixote_RefreshGeometry(NCreature DonQuixote_Node, Node2D DonQuixote_root)
    {
        try
        {
            if (DonQuixote_Node == null || !GodotObject.IsInstanceValid(DonQuixote_Node))
            {
                return;
            }

            if (DonQuixote_root == null || !GodotObject.IsInstanceValid(DonQuixote_root))
            {
                return;
            }

            NCreatureVisuals DonQuixote_Visuals = DonQuixote_Node.Visuals;
            if (DonQuixote_Visuals == null || !GodotObject.IsInstanceValid(DonQuixote_Visuals))
            {
                return;
            }

            Control DonQuixote_Bounds = DonQuixote_Visuals.Bounds;
            if (DonQuixote_Bounds == null || !GodotObject.IsInstanceValid(DonQuixote_Bounds))
            {
                return;
            }

            Vector2 DonQuixote_BodySize = DonQuixote_Bounds.Size;
            if (DonQuixote_BodySize.Y <= 1f || DonQuixote_BodySize.X <= 1f)
            {
                return;
            }

            float DonQuixote_Uniform =
                DonQuixote_BodySize.Y * DonQuixote_HeightRatio / DonQuixote_FrameHeight;
            DonQuixote_root.Scale = new Vector2(DonQuixote_Uniform, DonQuixote_Uniform);

            Vector2 DonQuixote_CenterGlobal = DonQuixote_Bounds.GlobalPosition + new Vector2(
                DonQuixote_BodySize.X * 0.5f,
                DonQuixote_BodySize.Y * 0.5f);
            DonQuixote_root.Position = DonQuixote_Visuals.ToLocal(DonQuixote_CenterGlobal);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                $"[DonQuixote] brave heart flame geometry failed: {DonQuixote_Exception.Message}", 0);
        }
    }

    private static Texture2D DonQuixote_LoadSheet()
    {
        if (DonQuixote_SheetResolved)
        {
            return DonQuixote_Sheet;
        }

        DonQuixote_SheetResolved = true;
        try
        {
            if (!ResourceLoader.Exists(DonQuixote_Path))
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] brave heart flame texture missing: " + DonQuixote_Path, 0);
                return null;
            }

            DonQuixote_Sheet = ResourceLoader.Load<Texture2D>(DonQuixote_Path);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                $"[DonQuixote] brave heart flame texture load failed: {DonQuixote_Exception.Message}", 0);
            DonQuixote_Sheet = null;
        }

        return DonQuixote_Sheet;
    }
}

/// <summary>
/// 生物节点就绪：读档 / 跨战斗时身上还带着「心-勇敢的骑士」就把心焰补回来。
/// </summary>
[HarmonyPatch(typeof(NCreature), nameof(NCreature._Ready))]
internal static class DonQuixoteBraveHeartFlameReadyPatch
{
    private static void Postfix(NCreature __instance)
    {
        DonQuixoteBraveHeartFlame.DonQuixote_OnCreatureReady(__instance);
    }
}

/// <summary>
/// 「心-勇敢的骑士」施加到单位身上的瞬间：在角色身后起焰。
/// </summary>
[HarmonyPatch(
    typeof(PowerCmd),
    nameof(PowerCmd.Apply),
    new[] { typeof(PlayerChoiceContext), typeof(PowerModel), typeof(Creature), typeof(decimal), typeof(Creature), typeof(CardModel), typeof(bool) })]
internal static class DonQuixoteBraveHeartFlameApplyPatch
{
    private static void Postfix(Creature target, PowerModel power)
    {
        DonQuixoteBraveHeartFlame.DonQuixote_OnPowerApplied(target, power);
    }
}

/// <summary>
/// 「心-勇敢的骑士」移除的瞬间：心焰淡出撤掉。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.RemovePowerInternal))]
internal static class DonQuixoteBraveHeartFlameRemovePatch
{
    private static void Postfix(Creature __instance, PowerModel power)
    {
        DonQuixoteBraveHeartFlame.DonQuixote_OnPowerRemoved(__instance, power);
    }
}
