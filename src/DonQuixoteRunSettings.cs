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
    /// RitsuLib 合并贡献时主机优先（host wins），客户端随后在 run 快照里读到的就是主机这份。
    /// </summary>
    public static void DonQuixote_PublishToLobby(StartRunLobby DonQuixote_Lobby)
    {
        DonQuixote_Init();

        if (DonQuixote_Data == null || DonQuixote_Lobby == null)
        {
            return;
        }

        if (RunManager.Instance?.NetService?.Type != NetGameType.Host)
        {
            return;
        }

        try
        {
            DonQuixote_Data.Lobby.Set(DonQuixote_Lobby, DonQuixoteSettingsPage.DonQuixote_Snapshot());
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
            // 主机还没把快照同步过来：先按本机设置跑，下一次调用会重新尝试。
            return null;
        }

        if (!ReferenceEquals(DonQuixote_LastRemote, DonQuixote_Run))
        {
            DonQuixote_LastRemote = DonQuixote_Run;
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] client using host settings: bleed=" + DonQuixote_Remote.BleedEnhancement
                + " stage=" + DonQuixote_Remote.StageCardThreshold
                + " feast=" + DonQuixote_Remote.FeastTurnLimitEnabled, 0);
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
            && DonQuixote_A.RefractionRail == DonQuixote_B.RefractionRail;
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
