using System;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace DonQuixote;

/// <summary>
/// 白月骑士-巴里的入场动画：把 Limbus「命定之战」演出（黑底红枪 + Proelium Fatale）
/// 以 30fps 精灵表全屏播放，播完淡出并释放节点。
/// 触发点在 <see cref="Monsters.DonQuixoteWhiteMoonKnight.AfterAddedToRoom"/>。
/// </summary>
internal static class DonQuixoteBarryIntro
{
    private const string DonQuixote_Path =
        "res://DonQuixote/images/creatures/barry_intro_sheet.png";

    private const int DonQuixote_FrameWidth = 1280;

    private const int DonQuixote_FrameHeight = 800;

    private const int DonQuixote_Cols = 8;

    private const int DonQuixote_Rows = 14;

    private const int DonQuixote_FrameCount = 107;

    private const float DonQuixote_Fps = 30f;

    private const float DonQuixote_FadeOut = 0.45f;

    // 全局顶层：必须盖住战斗人物、场景和游戏的 UI 覆盖层。
    private const int DonQuixote_Layer = 2048;

    private static bool DonQuixote_Playing;

    /// <summary>自检用：素材是否打进 PCK、期望帧数。</summary>
    public static string DonQuixote_Probe()
    {
        Texture2D? DonQuixote_texture = null;
        try
        {
            DonQuixote_texture = ResourceLoader.Load<Texture2D>(
                DonQuixote_Path, null, ResourceLoader.CacheMode.Reuse);
        }
        catch (Exception)
        {
        }

        return $"texture={(DonQuixote_texture != null ? "ok" : "missing")} "
            + $"frames={DonQuixote_FrameCount} fps={DonQuixote_Fps:0} "
            + $"sheet={DonQuixote_Cols}x{DonQuixote_Rows} playing={DonQuixote_Playing}";
    }

    /// <summary>播放入场动画；任何异常都不能卡住战斗流程。</summary>
    public static async Task DonQuixote_Play()
    {
        if (DonQuixote_Playing)
        {
            return;
        }

        DonQuixote_Playing = true;
        try
        {
            SceneTree? DonQuixote_tree = Engine.GetMainLoop() as SceneTree;
            NCombatRoom? DonQuixote_room = NCombatRoom.Instance;
            if (DonQuixote_tree == null || DonQuixote_room == null)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] barry intro skipped: no room/tree", 0);
                return;
            }

            Texture2D? DonQuixote_sheet = ResourceLoader.Load<Texture2D>(
                DonQuixote_Path, null, ResourceLoader.CacheMode.Reuse);
            if (DonQuixote_sheet == null)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] barry intro skipped: sheet missing " + DonQuixote_Path, 0);
                return;
            }

            AtlasTexture DonQuixote_atlas = new AtlasTexture
            {
                Atlas = DonQuixote_sheet,
                Region = new Rect2(0f, 0f, DonQuixote_FrameWidth, DonQuixote_FrameHeight),
            };

            // 挂到视口根节点，Layer 才是全局排序，真正盖住人物/场景/UI。
            // 挂在 NCombatRoom 下时 Layer 是相对父 CanvasLayer 的，会被更高层盖住。
            CanvasLayer DonQuixote_layer = new CanvasLayer
            {
                Name = "DonQuixoteBarryIntroLayer",
                Layer = DonQuixote_Layer,
            };
            TextureRect DonQuixote_frame = new TextureRect
            {
                Name = "DonQuixoteBarryIntroFrame",
                Texture = DonQuixote_atlas,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = Control.MouseFilterEnum.Stop,
                Modulate = new Color(1f, 1f, 1f, 1f),
            };
            DonQuixote_layer.AddChild(DonQuixote_frame);
            DonQuixote_tree.Root.AddChild(DonQuixote_layer);
            // anchors + offsets 都要设，否则 offsets 保持默认 0 会让矩形尺寸为 0、画面不可见。
            DonQuixote_frame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                $"[DonQuixote] barry intro play: frames={DonQuixote_FrameCount} fps={DonQuixote_Fps:0}",
                0);

            float DonQuixote_tick = 1f / DonQuixote_Fps;
            for (int DonQuixote_index = 0;
                 DonQuixote_index < DonQuixote_FrameCount;
                 DonQuixote_index++)
            {
                if (!GodotObject.IsInstanceValid(DonQuixote_layer))
                {
                    break;
                }

                int DonQuixote_col = DonQuixote_index % DonQuixote_Cols;
                int DonQuixote_row = DonQuixote_index / DonQuixote_Cols;
                DonQuixote_atlas.Region = new Rect2(
                    DonQuixote_col * DonQuixote_FrameWidth,
                    DonQuixote_row * DonQuixote_FrameHeight,
                    DonQuixote_FrameWidth,
                    DonQuixote_FrameHeight);

                SceneTreeTimer? DonQuixote_timer = DonQuixote_tree.CreateTimer(DonQuixote_tick);
                if (DonQuixote_timer == null)
                {
                    break;
                }

                await DonQuixote_tree.ToSignal(DonQuixote_timer, SceneTreeTimer.SignalName.Timeout);
            }

            if (GodotObject.IsInstanceValid(DonQuixote_frame))
            {
                Tween DonQuixote_tween = DonQuixote_frame.CreateTween();
                DonQuixote_tween.TweenProperty(
                    DonQuixote_frame, "modulate:a", 0f, DonQuixote_FadeOut);
                await DonQuixote_frame.ToSignal(DonQuixote_tween, Tween.SignalName.Finished);
            }

            if (GodotObject.IsInstanceValid(DonQuixote_layer))
            {
                DonQuixote_layer.QueueFree();
            }

            DonQuixoteModEntry.DonQuixote_Logger?.Info("[DonQuixote] barry intro done", 0);
        }
        catch (Exception DonQuixote_exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                $"[DonQuixote] barry intro failed: {DonQuixote_exception.Message}", 0);
        }
        finally
        {
            DonQuixote_Playing = false;
        }
    }
}
