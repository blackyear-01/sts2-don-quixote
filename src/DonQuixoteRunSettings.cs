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

    /// <summary>
    /// 根据流血造成的伤害获得血宴（每 1 点实际生命损失 = 1 点血宴）。
    /// </summary>
    public bool FeastFromBleedDamage { get; set; }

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

    private static RunState DonQuixote_LastLocal;

    private static RunState DonQuixote_LastMissing;

    private static bool DonQuixote_StagingHooked;

    /// <summary>
    /// 最近一次写进大厅暂存的那份设置（主机侧）。
    ///
    /// 用途：**新局的章节表（<c>ActModel.GetRandomList</c>）在 RunState 建立之前就要算**，
    /// 那一刻 <see cref="DonQuixote_Current"/> 还指着**上一局**的 RunState（或干脆没有），
    /// 用它判断「要不要第四层」会读到上一局的存档值 —— 上一局关过，新局就永远开不出来。
    /// 这里留一份最近的大厅设置给那段代码兜底。
    /// </summary>
    private static DonQuixoteRunSettings DonQuixote_Staged;

    /// <summary>
    /// 最近一次大厅暂存值；从没暂存过（单机 / 未进过大厅）时为 null。
    /// </summary>
    public static DonQuixoteRunSettings DonQuixote_StagedValue => DonQuixote_Staged;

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
        DonQuixote_Staged = DonQuixote_Value;

        // 同时记一份到我们自己的消息尾部通道（RitsuLib 的大厅载荷会被主机自己先吃掉，客机收不到）。
        DonQuixoteRunSettingsWire.DonQuixote_PublishHost(DonQuixote_Value);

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
                .Register<DonQuixoteRunSettings>(
                    DonQuixote_Key,
                    null,
                    new RunSavedDataOptions
                    {
                        // 必须用 AlwaysWhenRegistered，不能用默认的 WhenSet：
                        //
                        // 默认写策略是「只有通过 API 显式 Set 过的槽位才导出」，而开局那一刻
                        // 这份值是由 RitsuLib 自己 CommitLobbyStaging 从大厅暂存搬进 run 的，
                        // 搬的时候是 dirty:false —— 于是 Export 认为「没改过」，整份快照不进
                        // 发给客机的 SerializableRun。客机拿不到 → 退回默认值（EmotionLevelAnywhere
                        // 默认 false）→ 主机挂 0 层情感等级、客机不挂 → 第一次 checksum 就分歧。
                        // 日志表现：主机 `host using stored settings: emotion=True`，
                        // 客机 `client has no host settings snapshot, using defaults`。
                        WritePolicy = RunSavedDataWritePolicy.AlwaysWhenRegistered
                    });

            DonQuixoteModEntry.DonQuixote_Logger?.Info("[DonQuixote] run settings slot registered", 0);

            DonQuixote_InstallPreparingDiagnostics();
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixote_InitFailed = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run settings slot registration failed: " + DonQuixote_Exception.Message, 0);
        }

        // 自己的同步通道（与槽位是否注册成功无关，必须独立装上：
        // 槽位注册失败时，客机至少还能靠通道收到主机那份值）。
        DonQuixoteRunSettingsWire.DonQuixote_Init();
    }

    /// <summary>
    /// 诊断用：RitsuLib 在「把开局载荷塞进新局 RunState」之后会发 <see cref="RunSavedDataPreparingEvent"/>。
    /// 在这里打一行「本端到底有没有拿到主机的设置快照」，联机排查设置类分歧时可以一眼定位是哪一端缺，
    /// 不用再靠猜（以前就是客机一直悄悄退回默认值，直到状态分歧才发现）。
    /// </summary>
    private static void DonQuixote_InstallPreparingDiagnostics()
    {
        if (DonQuixote_PreparingHooked)
        {
            return;
        }

        try
        {
            RitsuLibFramework.SubscribeLifecycle<RunSavedDataPreparingEvent>(
                DonQuixote_OnRunDataPreparing, false);

            DonQuixote_PreparingHooked = true;
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run data preparing hook failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    private static bool DonQuixote_PreparingHooked;

    private static void DonQuixote_OnRunDataPreparing(RunSavedDataPreparingEvent DonQuixote_Event)
    {
        try
        {
            RunState DonQuixote_Run = DonQuixote_Event?.RunState;
            if (DonQuixote_Run == null || DonQuixote_Data == null)
            {
                return;
            }

            // set_State 的补丁漏挂时才靠这里兜底；已有缓存就别覆盖，避免拿到中间态实例。
            if (DonQuixote_RunState == null)
            {
                DonQuixote_RunState = DonQuixote_Run;
            }

            string DonQuixote_Role = "local";
            try
            {
                DonQuixote_Role = RunManager.Instance?.NetService?.Type.ToString() ?? "none";
            }
            catch (Exception)
            {
            }

            // 客机：RitsuLib 的大厅载荷没送到、但我们的同步通道已经收到主机那份时，
            // 趁「刚把载荷塞进新局」这一刻补进槽位 —— 越早越好，别拖到第一场战斗。
            if (!DonQuixote_Data.TryGet(DonQuixote_Run, out _))
            {
                DonQuixoteRunSettingsWire.DonQuixote_TryApplyIncoming(DonQuixote_Run);
            }

            if (DonQuixote_Data.TryGet(DonQuixote_Run, out DonQuixoteRunSettings DonQuixote_Synced))
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] run settings imported: role=" + DonQuixote_Role
                    + " mp=" + DonQuixote_Event.IsMultiplayer
                    + " emotion=" + DonQuixote_Synced.EmotionLevelAnywhere
                    + " sancho=" + DonQuixote_Synced.SanchoCrossover
                    + " bleed=" + DonQuixote_Synced.BleedEnhancement, 0);
            }
            else
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] run settings NOT imported: role=" + DonQuixote_Role
                    + " mp=" + DonQuixote_Event.IsMultiplayer
                    + " (fallback to local/defaults)", 0);
            }
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run data preparing log failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 主机：把 run 槽位里「当前这份」设置再广播一次（Sidecar 会话刚 bind 时用）。
    /// 找不到 run／不是主机／槽位为空时什么都不做。
    /// </summary>
    internal static void DonQuixote_PublishStoredToClients()
    {
        DonQuixote_Init();

        if (DonQuixote_Data == null)
        {
            return;
        }

        RunManager DonQuixote_Manager = RunManager.Instance;
        if (DonQuixote_Manager?.NetService?.Type != NetGameType.Host)
        {
            return;
        }

        RunState DonQuixote_Run = DonQuixote_GetRunState(DonQuixote_Manager);
        if (DonQuixote_Run == null)
        {
            return;
        }

        if (!DonQuixote_Data.TryGet(DonQuixote_Run, out DonQuixoteRunSettings DonQuixote_Stored))
        {
            return;
        }

        DonQuixoteRunSettingsWire.DonQuixote_TryPublishHostSidecar(DonQuixote_Run, DonQuixote_Stored);
    }

    /// <summary>
    /// 把一份「已知是主机那份」的设置直接写进本局槽位（客机从消息尾部收到后调用）。
    ///
    /// 走 <c>Set</c> 而不是直接改 bag：会标 dirty，之后的 run 存档导出也会带上这份值，
    /// 中途加入 / 重连时同样能拿到。
    /// </summary>
    internal static void DonQuixote_ApplySynced(RunState DonQuixote_Run, DonQuixoteRunSettings DonQuixote_Value)
    {
        DonQuixote_Init();

        if (DonQuixote_Data == null || DonQuixote_Run == null || DonQuixote_Value == null)
        {
            return;
        }

        DonQuixote_Data.Set(DonQuixote_Run, DonQuixote_Value);
        DonQuixote_RunState = DonQuixote_Run;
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

        // 客机：槽位里还没有值（RitsuLib 的大厅载荷没送到）时，看我们的消息尾部通道有没有收到主机那份。
        // 这一步必须在下面的分支之前做，否则客机会先按默认值算出一局的结果。
        if (!DonQuixote_Host && !DonQuixote_Data.TryGet(DonQuixote_Run, out _))
        {
            DonQuixoteRunSettingsWire.DonQuixote_TryApplyIncoming(DonQuixote_Run);
        }

        if (DonQuixote_Host)
        {
            // 本局一旦写入就以**存档里的那份**为准，绝不在这里拿本机设置去改写它。
            //
            // 以前是「本机设置和存档不一致就 Set 并返回本机值」，运行中改一个开关就会出现：
            // 主机立刻按新值结算、客机还按旧值结算（存档同步要等下一拍，甚至不一定广播）→
            // 两端状态分叉，被判 StateDivergence。情感等级这种「一边挂状态、一边不挂」的分歧
            // 就是这么来的（主机内存里是 true，客机读到的存档还是 false）。
            //
            // 现在改为：**联机**时本局的生效值 = 开局写进存档的值，运行中改设置从下一局开始生效；
            // 单机没有「两端」问题，仍然保持改完立即生效。
            // 注意：单机也会挂着 NetService，只是 Type == Singleplayer。
            // 以前只判 `NetService == null`，单机被当成「联机主机」→ 走「本局以存档为准」，
            // 结果单机里改设置（比如打开第四层）要等到下一局才生效。
            bool DonQuixote_Solo = DonQuixote_Manager.NetService == null
                || DonQuixote_Manager.NetService.Type == NetGameType.Singleplayer;

            if (DonQuixote_Data.TryGet(DonQuixote_Run, out DonQuixoteRunSettings DonQuixote_Stored))
            {
                if (DonQuixote_Solo)
                {
                    DonQuixoteRunSettings DonQuixote_LocalNow = DonQuixoteSettingsPage.DonQuixote_Snapshot();
                    if (!DonQuixote_Equal(DonQuixote_Stored, DonQuixote_LocalNow))
                    {
                        DonQuixote_Data.Set(DonQuixote_Run, DonQuixote_LocalNow);
                        return DonQuixote_LocalNow;
                    }
                }

                if (!ReferenceEquals(DonQuixote_LastLocal, DonQuixote_Run))
                {
                    DonQuixote_LastLocal = DonQuixote_Run;
                    DonQuixoteModEntry.DonQuixote_Logger?.Info(
                        "[DonQuixote] host using stored settings: emotion=" + DonQuixote_Stored.EmotionLevelAnywhere
                        + " sancho=" + DonQuixote_Stored.SanchoCrossover
                        + " bleed=" + DonQuixote_Stored.BleedEnhancement
                        + " solo=" + DonQuixote_Solo, 0);
                }

                // 联机主机：把这份「本局生效值」广播给客机（Sidecar 可靠通道，成功一次即按 run 记住）。
                // 这是唯一真正把设置送到客机的地方 —— RitsuLib 的大厅载荷和消息尾部在这个版本都靠不住。
                if (!DonQuixote_Solo)
                {
                    DonQuixoteRunSettingsWire.DonQuixote_TryPublishHostSidecar(DonQuixote_Run, DonQuixote_Stored);
                }

                return DonQuixote_Stored;
            }

            DonQuixoteRunSettings DonQuixote_Local = DonQuixoteSettingsPage.DonQuixote_Snapshot();
            DonQuixote_Data.Set(DonQuixote_Run, DonQuixote_Local);

            if (!DonQuixote_Solo)
            {
                DonQuixoteRunSettingsWire.DonQuixote_TryPublishHostSidecar(DonQuixote_Run, DonQuixote_Local);
            }

            if (!ReferenceEquals(DonQuixote_LastLocal, DonQuixote_Run))
            {
                DonQuixote_LastLocal = DonQuixote_Run;
                DonQuixoteModEntry.DonQuixote_Logger?.Info(
                    "[DonQuixote] host initialised run settings: emotion=" + DonQuixote_Local.EmotionLevelAnywhere
                    + " sancho=" + DonQuixote_Local.SanchoCrossover
                    + " bleed=" + DonQuixote_Local.BleedEnhancement, 0);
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
                    "[DonQuixote] client has no host settings snapshot, using defaults"
                    + " (wire=" + (DonQuixoteRunSettingsWire.DonQuixote_HasPendingIncoming ? "pending" : "none") + ")", 0);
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
                + " sancho=" + DonQuixote_Remote.SanchoCrossover
                + " emotion=" + DonQuixote_Remote.EmotionLevelAnywhere, 0);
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
            && DonQuixote_A.FeastFromBleedDamage == DonQuixote_B.FeastFromBleedDamage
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
