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
/// 三条音轨的播放优先级（数字越小越优先）。低优先级的音轨不会被停，只是把音量压到听不见。
/// </summary>
internal static class DonQuixoteMusicPriority
{
    /// <summary>场地卡：幸福笑容 / 噩梦的拉曼却领。</summary>
    public const int DonQuixote_StageCard = 1;

    /// <summary>巴里战专属 BGM。</summary>
    public const int DonQuixote_BossBattle = 2;

    /// <summary>原版 BGM（FMOD：章节曲 / 原版 Boss 曲）。</summary>
    public const int DonQuixote_Vanilla = 3;
}

/// <summary>
/// 白月骑士-巴里战的专属战斗 BGM（Studio EIM - Canto VII Battle Theme D）。
///
/// 不走 FMOD：曲子以原始 mp3 打进 PCK，运行时用 <see cref="AudioStreamMP3.LoadFromFile"/> 读，
/// 挂一个自己的 <see cref="AudioStreamPlayer"/> 循环播，同时把原版 BGM 压到 0。
///
/// 播放优先级（数字越小越优先，见 <see cref="DonQuixoteMusicPriority"/>）：
/// 场地卡 1 &gt; 巴里战 BGM 2 &gt; 原版 BGM 3。
/// 场地卡开演时这条 BGM **不暂停、不打断**，只把音量调到听不见（<see cref="DonQuixote_MutedDb"/>），
/// 曲子继续往前走；场地卡收场把音量还回来，听到的就是「接着播」的那一段。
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

    /// <summary>
    /// 「听不见」的音量：Godot 的 VolumeDb 下限，等价于完全静音。
    /// </summary>
    private const float DonQuixote_MutedDb = -80f;

    private const double DonQuixote_TickSeconds = 1.0;

    private static AudioStreamPlayer? DonQuixote_Player;

    private static NCombatRoom? DonQuixote_Room;

    /// <summary>
    /// 让位给场地卡的曲子：只降音量不暂停，所以场地卡收场时能接着播下去。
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

            // 场地卡优先级更高：它正在演就先把音量调到听不见，但曲子照常往前走，
            // 等它收场把音量还回来，听到的就是「接着播」的那一段。
            DonQuixote_Suspended = DonQuixoteStageDirector.DonQuixote_StageMusicActive;
            DonQuixote_ApplyVolume(DonQuixote_NewPlayer);

            DonQuixoteBgmGate.DonQuixote_Acquire(DonQuixote_GateHolder);
            DonQuixote_Holding = true;

            DonQuixote_Subscribe();
            DonQuixote_StartTick();

            DonQuixote_LastNote = DonQuixote_Suspended ? "started (muted for stage)" : "started";
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                $"[DonQuixote] barry battle bgm: canto7_battle_d.mp3 (muted={DonQuixote_Suspended})", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixote_LastNote = "start failed";
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] barry music start failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 场地卡开始演自己的曲子：巴里战 BGM 让位 —— 只把音量调到听不见，不停播、不暂停，
    /// 这样场地卡收场后能接着播下去。
    /// </summary>
    public static void DonQuixote_Suspend()
    {
        DonQuixote_Suspended = true;

        if (GodotObject.IsInstanceValid(DonQuixote_Player) && DonQuixote_Player != null)
        {
            DonQuixote_ApplyVolume(DonQuixote_Player);
        }

        // 场地卡自己也压原版 BGM，这里只负责让一让，不释放闸门。
        if (DonQuixote_Holding)
        {
            DonQuixote_LastNote = "muted for stage";
        }
    }

    /// <summary>
    /// 场地卡收场：巴里战 BGM 音量还回来（曲子一直在走，所以是接着播）。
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
            DonQuixote_ApplyVolume(DonQuixote_Player);
            DonQuixote_LastNote = "unmuted after stage";
        }

        // 场地收场时它自己的闸门已经/即将释放，我们还在放，必须把它顶回去。
        DonQuixoteBgmGate.DonQuixote_Assert();
    }

    /// <summary>
    /// 按「场地卡在不在演」给播放器写音量：让位时压到听不见（不是暂停）。
    /// </summary>
    private static void DonQuixote_ApplyVolume(AudioStreamPlayer DonQuixote_Target)
    {
        DonQuixote_Target.VolumeDb = DonQuixote_Suspended ? DonQuixote_MutedDb : DonQuixote_VolumeDb();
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

            // 场地卡撤了但没收到 Resume（被别的路径清掉了）：这里补一次。
            if (DonQuixote_Suspended && !DonQuixoteStageDirector.DonQuixote_StageMusicActive)
            {
                DonQuixote_Resume();
            }

            // 让位状态 / 玩家改过 BGM 音量滑条：把音量按当前优先级重写一遍。
            if (GodotObject.IsInstanceValid(DonQuixote_Player) && DonQuixote_Player != null)
            {
                DonQuixote_ApplyVolume(DonQuixote_Player);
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
