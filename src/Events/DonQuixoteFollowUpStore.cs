using System;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using STS2RitsuLib;
using STS2RitsuLib.RunData;

namespace DonQuixote.Events;

/// <summary>
/// 先古后续事件的本局状态（写进 run 存档，读档/重进游戏后仍然知道「还欠玩家一个事件」）。
///
/// 之前只放在静态字段里：玩家在先古房点完「继续」、后续事件还没真正打开时退出游戏，
/// 或者读档回来，pending 就没了 —— 表现就是「先古房后面的事件消失了」。
/// </summary>
public sealed class DonQuixoteFollowUpState
{
    /// <summary>欠着还没演的层数，-1 表示没有。</summary>
    public int PendingAct { get; set; } = -1;

    /// <summary>第 0 层的事件已经演过。</summary>
    public bool Shown0 { get; set; }

    /// <summary>第 1 层的事件已经演过。</summary>
    public bool Shown1 { get; set; }

    /// <summary>第 2 层的事件已经演过。</summary>
    public bool Shown2 { get; set; }
}

/// <summary>
/// <see cref="DonQuixoteFollowUpState"/> 的读写。
/// </summary>
internal static class DonQuixoteFollowUpStore
{
    private const string DonQuixote_Key = "follow_up";

    private static RunSavedData<DonQuixoteFollowUpState> DonQuixote_Data;

    private static bool DonQuixote_InitFailed;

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
                .Register<DonQuixoteFollowUpState>(DonQuixote_Key);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixote_InitFailed = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] follow-up store registration failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    public static DonQuixoteFollowUpState DonQuixote_Get(RunState DonQuixote_Run)
    {
        DonQuixote_Init();

        if (DonQuixote_Data == null || DonQuixote_Run == null)
        {
            return null;
        }

        try
        {
            return DonQuixote_Data.Get(DonQuixote_Run);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void DonQuixote_Modify(RunState DonQuixote_Run, Action<DonQuixoteFollowUpState> DonQuixote_Mutate)
    {
        DonQuixote_Init();

        if (DonQuixote_Data == null || DonQuixote_Run == null || DonQuixote_Mutate == null)
        {
            return;
        }

        try
        {
            DonQuixote_Data.Modify(DonQuixote_Run, DonQuixote_Mutate);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] follow-up store write failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    public static bool DonQuixote_IsShown(DonQuixoteFollowUpState DonQuixote_State, int DonQuixote_Act)
    {
        if (DonQuixote_State == null)
        {
            return false;
        }

        return DonQuixote_Act switch
        {
            0 => DonQuixote_State.Shown0,
            1 => DonQuixote_State.Shown1,
            2 => DonQuixote_State.Shown2,
            _ => false,
        };
    }

    public static void DonQuixote_MarkShown(DonQuixoteFollowUpState DonQuixote_State, int DonQuixote_Act)
    {
        if (DonQuixote_State == null)
        {
            return;
        }

        switch (DonQuixote_Act)
        {
            case 0:
                DonQuixote_State.Shown0 = true;
                break;
            case 1:
                DonQuixote_State.Shown1 = true;
                break;
            case 2:
                DonQuixote_State.Shown2 = true;
                break;
        }
    }

    /// <summary>
    /// 按事件条目反推层数（Ash=0 / Dream=1 / Duel=2）。
    /// </summary>
    public static int DonQuixote_ActOfEntry(string DonQuixote_Entry)
    {
        if (DonQuixote_Entry == DonQuixoteAncientFollowUp.DonQuixote_AshEntry)
        {
            return 0;
        }

        if (DonQuixote_Entry == DonQuixoteAncientFollowUp.DonQuixote_DreamEntry)
        {
            return 1;
        }

        if (DonQuixote_Entry == DonQuixoteAncientFollowUp.DonQuixote_DuelEntry)
        {
            return 2;
        }

        return -1;
    }

    /// <summary>
    /// 读档/重进游戏后补演：本层还欠一个后续事件，就重新排队。
    /// 只在主机端发起（联机时由主机 BeginEvent，客机走同步）。
    /// </summary>
    public static void DonQuixote_TryResume(RunState DonQuixote_Run)
    {
        if (DonQuixote_Run == null || DonQuixoteAncientFollowUp.DonQuixote_HasPending())
        {
            return;
        }

        if (RunManager.Instance?.NetService?.Type == NetGameType.Client)
        {
            return;
        }

        DonQuixoteFollowUpState DonQuixote_State = DonQuixote_Get(DonQuixote_Run);
        if (DonQuixote_State == null
            || DonQuixote_State.PendingAct < 0
            || DonQuixote_State.PendingAct != DonQuixote_Run.CurrentActIndex
            || DonQuixote_IsShown(DonQuixote_State, DonQuixote_State.PendingAct))
        {
            return;
        }

        Player DonQuixote_Owner = LocalContext.GetMe(DonQuixote_Run);
        if (DonQuixote_Owner == null)
        {
            return;
        }

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] follow-up resumed from save: act " + DonQuixote_State.PendingAct, 0);

        DonQuixoteAncientFollowUp.DonQuixote_QueueAct(DonQuixote_Owner, DonQuixote_State.PendingAct);
        _ = DonQuixoteAncientFollowUp.DonQuixote_LaunchPendingWhenReady();
    }
}
