using System;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using STS2RitsuLib;
using STS2RitsuLib.RunData;

namespace DonQuixote;

/// <summary>
/// 本局实际生效的模组设置。
///
/// 模组设置本身存在本机的 <c>settings.json</c> 里（<c>SaveScope.Global</c>），联机时各端各读各的，
/// 一旦主机和客机不一样，同一场战斗两端算出来的数值就会分叉（客机看到的流血伤害、护盾、
/// 血宴上限跟主机不同），表现为「数据不同步」。
///
/// 所以把这一份快照塞进 run 存档（<see cref="RunSavedData{T}"/>）：主机负责写入并随存档同步，
/// 客机只读不写，所有判定都以它为准。单机／主机端的值就等于本机设置。
/// </summary>
public sealed class DonQuixoteRunSettings
{
    public bool BleedEnhancement { get; set; } = true;

    public bool BleedUncapped { get; set; } = true;

    public bool FeastTurnLimitEnabled { get; set; }

    public int FeastTurnLimit { get; set; } = 100;

    public bool CodeKill { get; set; } = true;

    public int StageCardThreshold { get; set; } = 325;

    public bool WaveringAsDefense { get; set; }

    public bool Corruption { get; set; } = true;

    public bool ForeignEvents { get; set; } = true;

    public bool RefractionRail { get; set; } = true;

    public bool SanchoCrossover { get; set; } = true;

    /// <summary>
    /// 非巴里战是否也启用「情感等级」。
    /// </summary>
    public bool EmotionLevelAnywhere { get; set; }
}

/// <summary>
/// 把「本局生效设置」持久化进 run 存档，并保证联机时客机跟随主机。
/// </summary>
internal static class DonQuixoteRunSettingsSync
{
    private const string DonQuixote_Key = "run_settings";

    private static RunSavedData<DonQuixoteRunSettings> DonQuixote_Data;

    private static bool DonQuixote_InitFailed;

    /// <summary>
    /// 当前 run 的 RunState。RunManager 的 State 是私有的，由 <see cref="DonQuixoteRunStatePatch"/> 缓存。
    /// </summary>
    private static RunState DonQuixote_RunState;

    private static RunState DonQuixote_LastRemote;

    private static RunState DonQuixote_LastMissing;

    private static bool DonQuixote_StagingHooked;

    private static bool DonQuixote_StagingBusy;

    /// <summary>
    /// 客机在「主机快照还没到」时用的兜底值：一律取默认值，不使用本机设置。
    /// 用本机设置会让两端按各自的开关计算（护盾 / 流血 / 门槛都不一样），直接分叉。
    /// </summary>
    private static readonly DonQuixoteRunSettings DonQuixote_Defaults = new();

    public static void DonQuixote_SetRunState(RunState DonQuixote_State)
    {
        DonQuixote_RunState = DonQuixote_State;
    }

    /// <summary>
    /// 当前 run 的 RunState（拿不到时返回 null）。
    /// </summary>
    public static RunState DonQuixote_TryGetRunState()
    {
        try
        {
            return DonQuixote_GetRunState(RunManager.Instance);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 多人开局：主机把本机设置作为本局共享值写进大厅暂存。
    ///
    /// 注意时序：RitsuLib 是在 <c>StartRunLobby.BeginRunForAllPlayers</c> 的 Prefix 里
    /// （发布 <c>Committing</c> 暂存事件之后）构建这份载荷，然后**同一次调用**里就把
    /// <c>LobbyBeginRunMessage</c> 发给客机了；而 <c>RunManager.SetUpNewMultiplayer</c>
    /// （客机读这份载荷的时机）发生在之后。也就是说：只在 SetUpNewMultiplayer 里写暂存的话，
    /// 客机永远收不到——它会退回本机设置，和主机算出来的数值分叉（表现就是格挡 / 流血对不上，
    /// 直接被判 StateDivergence 踢出房间）。
    ///
    /// 所以真正起作用的是 <see cref="DonQuixote_InstallStagingHook"/> 那个暂存事件订阅，
    /// 这里保留一份即时推送，兼顾大厅里改人 / 改角色后贡献需要重新合并的情况。
    /// </summary>
    public static void DonQuixote_PublishToLobby(StartRunLobby DonQuixote_Lobby)
    {
        if (DonQuixote_Lobby == null)
        {
            return;
        }

        try
        {
            if (!DonQuixote_Stage(DonQuixote_Lobby, null))
            {
                return;
            }

            RunSavedDataLobby.NotifyStagingChanged(DonQuixote_Lobby);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] settings published to lobby (host)", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] lobby settings publish failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 把本机设置写进大厅暂存（不触发暂存事件，避免和事件订阅互相递归）。
    ///
    /// <paramref name="DonQuixote_IsHost"/> 为 null 时才去问 <see cref="RunManager"/>。
    /// 之所以要能从外面传进来：<c>BeginRunForAllPlayers</c> 的 Prefix（也就是
    /// <c>Committing</c> 这一次构建载荷的时机）早于 <c>RunManager.SetUpNewMultiplayer</c>，
    /// 那时候 <c>RunManager.Instance.NetService</c> 还没挂上本局的服务（null 或者不是 Host），
    /// 用现场判断会把唯一有效的那次写入丢掉，客机就永远收不到设置。
    /// </summary>
    private static bool DonQuixote_Stage(StartRunLobby DonQuixote_Lobby, bool? DonQuixote_IsHost)
    {
        DonQuixote_Init();

        if (DonQuixote_Data == null || DonQuixote_Lobby == null)
        {
            return false;
        }

        bool DonQuixote_Host = DonQuixote_IsHost
            ?? (RunManager.Instance?.NetService?.Type != NetGameType.Client
                && (DonQuixote_Lobby.NetService?.Type == NetGameType.Host
                    || RunManager.Instance?.NetService?.Type == NetGameType.Host));

        if (!DonQuixote_Host)
        {
            return false;
        }

        DonQuixoteRunSettings DonQuixote_Value = DonQuixoteSettingsPage.DonQuixote_Snapshot();
        DonQuixote_Data.Lobby.Set(DonQuixote_Lobby, DonQuixote_Value);

        if (!DonQuixote_StageLogged)
        {
            DonQuixote_StageLogged = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] settings staged for payload: defense=" + DonQuixote_Value.WaveringAsDefense
                + " bleed=" + DonQuixote_Value.BleedEnhancement
                + " sancho=" + DonQuixote_Value.SanchoCrossover, 0);
        }

        return true;
    }

    private static bool DonQuixote_StageLogged;

    private static bool DonQuixote_CommittingLogged;

    private static bool DonQuixote_NoRunLogged;

    /// <summary>
    /// 订阅 RitsuLib 的大厅暂存事件：只要还在大厅里、且我们是主机，就在
    /// 「即将构建新局快照（Committing）」等每一个时机把设置同步写进暂存。
    /// 这一步必须早于载荷序列化，否则客机拿不到这份值。
    /// </summary>
    public static void DonQuixote_InstallStagingHook()
    {
        DonQuixote_Init();

        if (DonQuixote_StagingHooked)
        {
            return;
        }

        try
        {
            RitsuLibFramework.SubscribeLifecycle<RunSavedDataLobbyStagingEvent>(
                DonQuixote_OnLobbyStaging, false);

            DonQuixote_StagingHooked = true;

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] lobby staging hook installed", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] lobby staging hook failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    private static void DonQuixote_OnLobbyStaging(RunSavedDataLobbyStagingEvent DonQuixote_Event)
    {
        if (DonQuixote_Event == null
            || !DonQuixote_Event.IsHost
            || DonQuixote_Event.Lobby == null
            || DonQuixote_StagingBusy)
        {
            return;
        }

        try
        {
            DonQuixote_StagingBusy = true;

            if (DonQuixote_Event.Reason == RunSavedDataLobbyStagingReason.Committing
                && !DonQuixote_CommittingLogged)
            {
                DonQuixote_CommittingLogged = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] staging event: reason=Committing host=" + DonQuixote_Event.IsHost, 0);
            }

            // 事件自己声明了「谁是主机」，直接用这个判断。
            // 这里不要再看 RunManager：Committing 发生在 BeginRunForAllPlayers 的 Prefix，
            // 那一刻 RunManager 还没挂上本局的 NetService，判断会误判成「我不是主机」，
            // 于是这次（唯一有效的一次）写入被跳掉，客机只能拿到空载荷。
            DonQuixote_Stage(DonQuixote_Event.Lobby, DonQuixote_Event.IsHost);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] lobby staging event failed: " + DonQuixote_Exception.Message, 0);
        }
        finally
        {
            DonQuixote_StagingBusy = false;
        }
    }

    private static RunState DonQuixote_GetRunState(RunManager DonQuixote_Manager)
    {        if (DonQuixote_RunState != null)
        {
            return DonQuixote_RunState;
        }

        // 兜底：run 进行中才加载模组（或 set_State 的 patch 没生效）时，
        // 从战斗房里的玩家 creature 反查。
        NCombatRoom DonQuixote_Room = NCombatRoom.Instance;
        if (DonQuixote_Room == null)
        {
            return null;
        }

        DonQuixote_RunState = DonQuixote_Room.CreatureNodes
            .Select(DonQuixote_Node => DonQuixote_Node?.Entity?.Player?.RunState as RunState)
            .FirstOrDefault(DonQuixote_State => DonQuixote_State != null);

        return DonQuixote_RunState;
    }

    /// <summary>
    /// 注册 run 数据槽位（模组初始化时调用一次）。
    /// </summary>
    public static void DonQuixote_Init()
    {
        if (DonQuixote_Data != null || DonQuixote_InitFailed)
        {
            return;
        }

        try
        {
            DonQuixote_Data = RitsuLibFramework
                .GetRunSavedDataStore(DonQuixoteModEntry.DonQuixote_ModId)
                .Register<DonQuixoteRunSettings>(DonQuixote_Key);

            DonQuixoteModEntry.DonQuixote_Logger?.Info("[DonQuixote] run settings slot registered", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixote_InitFailed = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run settings slot registration failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 本局生效设置；不在 run 里（或数据还没同步过来）时返回 null，调用方回退到本机设置。
    /// </summary>
    public static DonQuixoteRunSettings DonQuixote_Current
    {
        get
        {
            try
            {
                return DonQuixote_Resolve();
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    private static DonQuixoteRunSettings DonQuixote_Resolve()
    {
        DonQuixote_Init();

        if (DonQuixote_Data == null)
        {
            return null;
        }

        RunManager DonQuixote_Manager = RunManager.Instance;
        if (DonQuixote_Manager == null)
        {
            return null;
        }

        RunState DonQuixote_Run = DonQuixote_GetRunState(DonQuixote_Manager);
        if (DonQuixote_Run == null)
        {
            if (!DonQuixote_NoRunLogged)
            {
                DonQuixote_NoRunLogged = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] run settings skipped: no run state yet", 0);
            }

            return null;
        }

        // 主机（含单机）负责写入；客机只读，绝不覆盖 host 的值。
        bool DonQuixote_Host = DonQuixote_Manager.NetService?.Type != NetGameType.Client;
        if (DonQuixote_Host)
        {
            DonQuixoteRunSettings DonQuixote_Local = DonQuixoteSettingsPage.DonQuixote_Snapshot();
            if (!DonQuixote_Data.TryGet(DonQuixote_Run, out DonQuixoteRunSettings DonQuixote_Stored)
                || !DonQuixote_Equal(DonQuixote_Stored, DonQuixote_Local))
            {
                DonQuixote_Data.Set(DonQuixote_Run, DonQuixote_Local);
            }

            return DonQuixote_Local;
        }

        if (!DonQuixote_Data.TryGet(DonQuixote_Run, out DonQuixoteRunSettings DonQuixote_Remote))
        {
            // 主机还没把快照同步过来：按默认值跑（绝不按本机设置）。
            // 按本机设置会让两端用不同开关计算护盾 / 流血 / 门槛，必然分叉。
            if (!ReferenceEquals(DonQuixote_LastMissing, DonQuixote_Run))
            {
                DonQuixote_LastMissing = DonQuixote_Run;
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] client has no host settings snapshot, using defaults", 0);
            }

            return DonQuixote_Defaults;
        }

        if (!ReferenceEquals(DonQuixote_LastRemote, DonQuixote_Run))
        {
            DonQuixote_LastRemote = DonQuixote_Run;
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] client using host settings: bleed=" + DonQuixote_Remote.BleedEnhancement
                + " stage=" + DonQuixote_Remote.StageCardThreshold
                + " feast=" + DonQuixote_Remote.FeastTurnLimitEnabled
                + " defense=" + DonQuixote_Remote.WaveringAsDefense
                + " sancho=" + DonQuixote_Remote.SanchoCrossover, 0);
        }

        return DonQuixote_Remote;
    }

    private static bool DonQuixote_Equal(DonQuixoteRunSettings DonQuixote_A, DonQuixoteRunSettings DonQuixote_B)
    {
        return DonQuixote_A != null
            && DonQuixote_B != null
            && DonQuixote_A.BleedEnhancement == DonQuixote_B.BleedEnhancement
            && DonQuixote_A.BleedUncapped == DonQuixote_B.BleedUncapped
            && DonQuixote_A.FeastTurnLimitEnabled == DonQuixote_B.FeastTurnLimitEnabled
            && DonQuixote_A.FeastTurnLimit == DonQuixote_B.FeastTurnLimit
            && DonQuixote_A.CodeKill == DonQuixote_B.CodeKill
            && DonQuixote_A.StageCardThreshold == DonQuixote_B.StageCardThreshold
            && DonQuixote_A.WaveringAsDefense == DonQuixote_B.WaveringAsDefense
            && DonQuixote_A.Corruption == DonQuixote_B.Corruption
            && DonQuixote_A.ForeignEvents == DonQuixote_B.ForeignEvents
            && DonQuixote_A.RefractionRail == DonQuixote_B.RefractionRail
            && DonQuixote_A.SanchoCrossover == DonQuixote_B.SanchoCrossover
            && DonQuixote_A.EmotionLevelAnywhere == DonQuixote_B.EmotionLevelAnywhere;
    }
}

/// <summary>
/// 缓存当前 run 的 RunState（RunManager.State 是私有的，只能从 setter 上拿）。
/// </summary>
[HarmonyPatch(typeof(RunManager), "set_State")]
internal static class DonQuixoteRunStatePatch
{
    private static void Postfix(RunState value)
    {
        DonQuixoteRunSettingsSync.DonQuixote_SetRunState(value);

        // 同时把「进房间」的监听装上：读档后游戏会恢复存档所在的房间（先古房），
        // 只有挂在这里才能在那之后补演欠着的后续事件。
        Events.DonQuixoteFollowUpResumeHook.DonQuixote_Install();
    }
}

/// <summary>
/// 多人开局时把主机的模组设置推进大厅暂存，让客机的 run 快照拿到同一份值。
/// </summary>
[HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpNewMultiplayer))]
internal static class DonQuixoteLobbySettingsPatch
{
    private static void Postfix(StartRunLobby lobby)
    {
        DonQuixoteRunSettingsSync.DonQuixote_PublishToLobby(lobby);
    }
}
