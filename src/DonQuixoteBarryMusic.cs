using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace DonQuixote;

/// <summary>
/// 「自带曲子」共用的 BGM 闸门：把游戏自己的 BGM 压到 0（不是停播）。
///
/// 舞台卡（幸福笑容 / 噩梦的拉曼却领）和巴里战的专属 BGM 都会压原版 BGM。
/// 以前两边各存一份旧音量、各自还原，谁后收场谁就把对方的静音顶回去，于是
/// 「场地卡的曲子 + 原版 BGM」同时响。改成引用计数：全部持有者都释放了才还原。
/// </summary>
internal static class DonQuixoteBgmGate
{
    private static readonly HashSet<string> DonQuixote_Holders = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// 当前是否有任何演出在压原版 BGM。
    /// </summary>
    public static bool DonQuixote_Held => DonQuixote_Holders.Count > 0;

    public static void DonQuixote_Acquire(string DonQuixote_Holder)
    {
        if (string.IsNullOrEmpty(DonQuixote_Holder))
        {
            return;
        }

        DonQuixote_Holders.Add(DonQuixote_Holder);
        DonQuixote_Apply(0f);
    }

    public static void DonQuixote_Release(string DonQuixote_Holder)
    {
        if (string.IsNullOrEmpty(DonQuixote_Holder)
            || !DonQuixote_Holders.Remove(DonQuixote_Holder))
        {
            return;
        }

        DonQuixote_Apply(DonQuixote_Holders.Count > 0 ? 0f : DonQuixote_BgmVolume());
    }

    public static void DonQuixote_ReleaseAll()
    {
        if (DonQuixote_Holders.Count == 0)
        {
            return;
        }

        DonQuixote_Holders.Clear();
        DonQuixote_Apply(DonQuixote_BgmVolume());
    }

    /// <summary>
    /// 兜底重申：玩家在战斗里动过音量滑条会把 BGM 抬回来，周期性再压一次。
    /// </summary>
    public static void DonQuixote_Assert()
    {
        if (DonQuixote_Held)
        {
            DonQuixote_Apply(0f);
        }
    }

    private static void DonQuixote_Apply(float DonQuixote_Volume)
    {
        try
        {
            MegaCrit.Sts2.Core.Nodes.Audio.NAudioManager.Instance?.SetBgmVol(DonQuixote_Volume);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] bgm gate apply failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    private static float DonQuixote_BgmVolume()
    {
        try
        {
            float DonQuixote_Volume = SaveManager.Instance.SettingsSave.VolumeBgm;
            return DonQuixote_Volume <= 0.001f ? 1f : DonQuixote_Volume;
        }
        catch (Exception)
        {
            return 1f;
        }
    }
}

/// <summary>
/// 白月骑士-巴里战的专属战斗 BGM（Studio EIM - Canto VII Battle Theme D）。
///
/// 不走 FMOD：曲子以原始 mp3 打进 PCK，运行时用 <see cref="AudioStreamMP3.LoadFromFile"/> 读，
/// 挂一个自己的 <see cref="AudioStreamPlayer"/> 循环播，同时把原版 BGM 压到 0。
///
/// 优先级：场地卡（<see cref="DonQuixoteStageDirector"/>）音乐高于这条 BGM。
/// 舞台卡一开演就 <see cref="DonQuixote_Suspend"/>（暂停但保留播放位置），
/// 舞台收场再 <see cref="DonQuixote_Resume"/>，接回原来那一小节。
/// </summary>
internal static class DonQuixoteBarryMusic
{
    private const string DonQuixote_PlayerName = "DonQuixoteBarryMusic";

    /// <summary>
    /// PCK 里的原始 mp3（见 tools/build_pck.py 的 AUDIO_PLAIN）。
    /// </summary>
    private const string DonQuixote_Path = "res://DonQuixote/audio/canto7_battle_d.mp3";

    /// <summary>
    /// 在 <see cref="DonQuixoteBgmGate"/> 里占的号。
    /// </summary>
    private const string DonQuixote_GateHolder = "barry_battle_bgm";

    private const double DonQuixote_TickSeconds = 1.0;

    private static AudioStreamPlayer? DonQuixote_Player;

    private static NCombatRoom? DonQuixote_Room;

    /// <summary>
    /// 让位给场地卡的曲子（暂停，不销毁，所以恢复时能接着放）。
    /// </summary>
    private static bool DonQuixote_Suspended;

    private static bool DonQuixote_Holding;

    private static SceneTree? DonQuixote_Tree;

    private static bool DonQuixote_Ticking;

    private static bool DonQuixote_ExitedHooked;

    private static string DonQuixote_LastNote = "none";

    public static string DonQuixote_Probe()
    {
        return $"playing={GodotObject.IsInstanceValid(DonQuixote_Player)} "
            + $"suspended={DonQuixote_Suspended} holding={DonQuixote_Holding} last={DonQuixote_LastNote}";
    }

    /// <summary>
    /// 自检：曲子有没有打进 PCK、能不能解码（主菜单启动时打日志，不用等进战斗）。
    /// </summary>
    public static string DonQuixote_ContentProbe()
    {
        AudioStreamMP3? DonQuixote_Stream = DonQuixote_Load(DonQuixote_Path);
        if (DonQuixote_Stream == null)
        {
            return "missing " + DonQuixote_Path;
        }

        double DonQuixote_Length = 0.0;
        try
        {
            DonQuixote_Length = DonQuixote_Stream.GetLength();
        }
        catch (Exception)
        {
        }

        return $"ok len={DonQuixote_Length:0.0}s loop=on";
    }

    /// <summary>
    /// 订阅「离开房间」：战斗结束 / 换层 / 退出到菜单时把 BGM 还回去。
    /// 只在第一次真正开播时装，<see cref="RunManager"/> 是常驻单例。
    /// </summary>
    public static void DonQuixote_Subscribe()
    {
        if (DonQuixote_ExitedHooked)
        {
            return;
        }

        try
        {
            RunManager DonQuixote_Manager = RunManager.Instance;
            if (DonQuixote_Manager == null)
            {
                return;
            }

            DonQuixote_Manager.RoomExited += DonQuixote_Stop;
            DonQuixote_ExitedHooked = true;
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] barry music hook failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 开播（巴里进场的 <c>AfterAddedToRoom</c> 里调用）。
    /// </summary>
    public static void DonQuixote_Start()
    {
        try
        {
            NCombatRoom? DonQuixote_Combat = NCombatRoom.Instance;
            if (DonQuixote_Combat == null)
            {
                DonQuixote_LastNote = "no combat room";
                return;
            }

            // 已经在放（同一场重复调用）：不重开，免得每次都从头播。
            if (GodotObject.IsInstanceValid(DonQuixote_Player)
                && DonQuixote_Player != null
                && ReferenceEquals(DonQuixote_Room, DonQuixote_Combat))
            {
                return;
            }

            DonQuixote_Stop();

            AudioStreamMP3? DonQuixote_Stream = DonQuixote_Load(DonQuixote_Path);
            if (DonQuixote_Stream == null)
            {
                DonQuixote_LastNote = "stream missing";
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] barry music missing: " + DonQuixote_Path, 0);
                return;
            }

            DonQuixote_Stream.Loop = true;

            AudioStreamPlayer DonQuixote_NewPlayer = new AudioStreamPlayer
            {
                Name = DonQuixote_PlayerName,
                Stream = DonQuixote_Stream,
                VolumeDb = DonQuixote_VolumeDb(),
                ProcessMode = Node.ProcessModeEnum.Always,
            };

            // 挂在房间根节点上：换房间时随场景树一起释放，不会留一条野曲子。
            DonQuixote_Combat.AddChild(DonQuixote_NewPlayer);
            DonQuixote_NewPlayer.Play();

            DonQuixote_Player = DonQuixote_NewPlayer;
            DonQuixote_Room = DonQuixote_Combat;

            // 场地卡的曲子说了算：它正在演就先把位置停在开头，等它收场再放开。
            DonQuixote_Suspended = DonQuixoteStageDirector.DonQuixote_StageMusicActive;
            DonQuixote_NewPlayer.StreamPaused = DonQuixote_Suspended;

            DonQuixoteBgmGate.DonQuixote_Acquire(DonQuixote_GateHolder);
            DonQuixote_Holding = true;

            DonQuixote_Subscribe();
            DonQuixote_StartTick();

            DonQuixote_LastNote = DonQuixote_Suspended ? "started (paused for stage)" : "started";
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                $"[DonQuixote] barry battle bgm: canto7_battle_d.mp3 (suspended={DonQuixote_Suspended})", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixote_LastNote = "start failed";
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] barry music start failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 场地卡开始演自己的曲子：巴里战 BGM 让位（暂停，保留位置）。
    /// </summary>
    public static void DonQuixote_Suspend()
    {
        DonQuixote_Suspended = true;

        if (GodotObject.IsInstanceValid(DonQuixote_Player) && DonQuixote_Player != null)
        {
            DonQuixote_Player.StreamPaused = true;
        }

        // 场地卡自己也压原版 BGM，这里只负责停手，不释放闸门。
        if (DonQuixote_Holding)
        {
            DonQuixote_LastNote = "suspended for stage";
        }
    }

    /// <summary>
    /// 场地卡收场：巴里战 BGM 接着放。
    /// </summary>
    public static void DonQuixote_Resume()
    {
        if (!DonQuixote_Suspended)
        {
            return;
        }

        DonQuixote_Suspended = false;

        if (GodotObject.IsInstanceValid(DonQuixote_Player) && DonQuixote_Player != null)
        {
            DonQuixote_Player.StreamPaused = false;
            DonQuixote_LastNote = "resumed after stage";
        }

        // 场地收场时它自己的闸门已经/即将释放，我们还在放，必须把它顶回去。
        DonQuixoteBgmGate.DonQuixote_Assert();
    }

    /// <summary>
    /// 收场：停播、销毁播放器、把原版 BGM 还回去。
    /// </summary>
    public static void DonQuixote_Stop()
    {
        AudioStreamPlayer? DonQuixote_Old = DonQuixote_Player;
        DonQuixote_Player = null;
        DonQuixote_Room = null;
        DonQuixote_Suspended = false;

        try
        {
            if (DonQuixote_Old != null && GodotObject.IsInstanceValid(DonQuixote_Old))
            {
                DonQuixote_Old.Stop();
                DonQuixote_Old.QueueFree();
            }
        }
        catch (Exception)
        {
        }

        if (DonQuixote_Holding)
        {
            DonQuixote_Holding = false;
            DonQuixoteBgmGate.DonQuixote_Release(DonQuixote_GateHolder);
            DonQuixote_LastNote = "stopped";
        }
    }

    // ------------------------------------------------------------------
    // 读取原始 mp3
    // ------------------------------------------------------------------

    private static AudioStreamMP3? DonQuixote_Load(string DonQuixote_Res)
    {
        try
        {
            AudioStreamMP3? DonQuixote_Stream = AudioStreamMP3.LoadFromFile(DonQuixote_Res);
            if (DonQuixote_Stream != null)
            {
                return DonQuixote_Stream;
            }
        }
        catch (Exception)
        {
        }

        try
        {
            byte[] DonQuixote_Bytes = FileAccess.GetFileAsBytes(DonQuixote_Res);
            if (DonQuixote_Bytes != null && DonQuixote_Bytes.Length > 0)
            {
                return AudioStreamMP3.LoadFromBuffer(DonQuixote_Bytes);
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    private static float DonQuixote_VolumeDb()
    {
        try
        {
            float DonQuixote_Volume = SaveManager.Instance.SettingsSave.VolumeBgm;
            return DonQuixote_Volume <= 0.001f ? -60f : Mathf.LinearToDb(DonQuixote_Volume);
        }
        catch (Exception)
        {
            return 0f;
        }
    }

    // ------------------------------------------------------------------
    // 1 秒一次的轻量看守：房间没了就收场；有人动过音量就把 BGM 重新压下去
    // ------------------------------------------------------------------

    private static void DonQuixote_StartTick()
    {
        if (DonQuixote_Ticking)
        {
            return;
        }

        try
        {
            DonQuixote_Tree = DonQuixote_Player?.GetTree() ?? (Engine.GetMainLoop() as SceneTree);
        }
        catch (Exception)
        {
            DonQuixote_Tree = null;
        }

        if (DonQuixote_Tree == null)
        {
            return;
        }

        DonQuixote_Ticking = true;
        DonQuixote_Tick();
    }

    private static void DonQuixote_Tick()
    {
        if (!DonQuixote_Ticking)
        {
            return;
        }

        try
        {
            bool DonQuixote_alive = GodotObject.IsInstanceValid(DonQuixote_Player)
                && DonQuixote_Player != null
                && DonQuixote_Player.IsInsideTree();

            if (!DonQuixote_alive || NCombatRoom.Instance == null)
            {
                DonQuixote_Ticking = false;
                DonQuixote_Stop();
                return;
            }

            DonQuixoteBgmGate.DonQuixote_Assert();
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixote_Ticking = false;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] barry music tick failed: " + DonQuixote_Exception.Message, 0);
            return;
        }

        try
        {
            SceneTreeTimer? DonQuixote_Timer = DonQuixote_Tree?.CreateTimer(DonQuixote_TickSeconds);
            if (DonQuixote_Timer == null)
            {
                DonQuixote_Ticking = false;
                return;
            }

            DonQuixote_Timer.Timeout += DonQuixote_Tick;
        }
        catch (Exception)
        {
            DonQuixote_Ticking = false;
        }
    }
}
