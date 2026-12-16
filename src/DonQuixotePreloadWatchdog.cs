using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Nodes;

namespace DonQuixote;

/// <summary>
/// 开局黑屏的探针 + 兜底。
///
/// 背景：<c>NGame.StartRun</c> 里 <c>await PreloadManager.LoadRunAssets(...)</c> 这一步并不是引擎的
/// 线程池在推进，而是靠 <see cref="NAssetLoader"/> 节点的 <c>_Process</c> 每帧调
/// <see cref="AssetLoadingSession.Process"/> 把「请求 → 状态轮询 → 落地」三步走完。
/// 只要某个资源一直停在 InProgress（线程池卡住 / 脚本桥接没建起来），这个会话就永远不会
/// TrySetResult，主线程的 await 永不返回 —— 表现就是「淡出到黑屏后什么都没有」，
/// 而且日志里一句都不多。
///
/// 这里做两件事：
/// 1. 每帧记录一次进度，每 4 秒往日志打一行（能区分「Process 压根没跑」和「Process 在跑但队列不动」）；
/// 2. 单个资源停留超过 12 秒就丢掉它并 Warn 出路径，让队列能排空、会话能结束。
///    丢掉只会让这个资源事后按需同步加载（日志里变成 "Asset not cached"），比黑屏好得多。
/// </summary>
[HarmonyPatch(typeof(AssetLoadingSession), nameof(AssetLoadingSession.Process))]
internal static class DonQuixotePreloadWatchdog
{
    private const long DonQuixote_StuckMs = 12000;

    private const long DonQuixote_ReportMs = 4000;

    private static readonly AccessTools.FieldRef<AssetLoadingSession, string> DonQuixote_NameRef =
        AccessTools.FieldRefAccess<AssetLoadingSession, string>("_name");

    private static readonly AccessTools.FieldRef<AssetLoadingSession, Queue<string>> DonQuixote_ToLoadRef =
        AccessTools.FieldRefAccess<AssetLoadingSession, Queue<string>>("_toLoad");

    private static readonly AccessTools.FieldRef<AssetLoadingSession, Queue<string>> DonQuixote_LoadingRef =
        AccessTools.FieldRefAccess<AssetLoadingSession, Queue<string>>("_loading");

    private static readonly AccessTools.FieldRef<AssetLoadingSession, Queue<string>> DonQuixote_FinalizingRef =
        AccessTools.FieldRefAccess<AssetLoadingSession, Queue<string>>("_finalizing");

    private static readonly AccessTools.FieldRef<AssetLoadingSession, Queue<string>> DonQuixote_VfxQueueRef =
        AccessTools.FieldRefAccess<AssetLoadingSession, Queue<string>>("_vfxScenes");

    private static readonly AccessTools.FieldRef<AssetLoadingSession, bool> DonQuixote_VfxLoadingRef =
        AccessTools.FieldRefAccess<AssetLoadingSession, bool>("_vfxLoading");

    private static readonly AccessTools.FieldRef<AssetLoadingSession, string> DonQuixote_CurrentVfxRef =
        AccessTools.FieldRefAccess<AssetLoadingSession, string>("_currentVfxPath");

    private static readonly Dictionary<string, long> DonQuixote_FirstSeen =
        new Dictionary<string, long>(StringComparer.Ordinal);

    private static string DonQuixote_SessionName = string.Empty;

    private static long DonQuixote_LastReportMs = -DonQuixote_ReportMs;

    private static bool DonQuixote_Warned;

    private static long DonQuixote_NowMs()
    {
        return (long)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
    }

    [HarmonyPrefix]
    private static void Prefix(AssetLoadingSession __instance)
    {
        try
        {
            DonQuixote_Tick(__instance);
        }
        catch (Exception DonQuixote_Exception)
        {
            if (!DonQuixote_Warned)
            {
                DonQuixote_Warned = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] preload watchdog threw (disabled for this session): "
                    + DonQuixote_Exception, 0);
            }
        }
    }

    private static void DonQuixote_Tick(AssetLoadingSession DonQuixote_Session)
    {
        long DonQuixote_now = DonQuixote_NowMs();
        string DonQuixote_name = DonQuixote_NameRef(DonQuixote_Session) ?? "?";

        if (!string.Equals(DonQuixote_name, DonQuixote_SessionName, StringComparison.Ordinal))
        {
            DonQuixote_SessionName = DonQuixote_name;
            DonQuixote_LastReportMs = DonQuixote_now - DonQuixote_ReportMs;
            DonQuixote_FirstSeen.Clear();
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] preload session start: '" + DonQuixote_name + "'", 0);
        }

        if (DonQuixote_Session.IsCompleted)
        {
            return;
        }

        // 1) 主队列里卡住的资源：超过 12 秒还没落地就丢掉，避免队列排不空。
        Queue<string> DonQuixote_loading = DonQuixote_LoadingRef(DonQuixote_Session);
        int DonQuixote_count = DonQuixote_loading.Count;
        for (int DonQuixote_i = 0; DonQuixote_i < DonQuixote_count; DonQuixote_i++)
        {
            if (!DonQuixote_loading.TryDequeue(out string DonQuixote_path) || DonQuixote_path == null)
            {
                break;
            }

            if (!DonQuixote_FirstSeen.TryGetValue(DonQuixote_path, out long DonQuixote_seen))
            {
                DonQuixote_seen = DonQuixote_now;
                DonQuixote_FirstSeen[DonQuixote_path] = DonQuixote_now;
            }

            if (DonQuixote_now - DonQuixote_seen > DonQuixote_StuckMs)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] preload watchdog: dropped stuck asset after "
                    + (DonQuixote_now - DonQuixote_seen) + "ms: " + DonQuixote_path, 0);
                continue;
            }

            DonQuixote_loading.Enqueue(DonQuixote_path);
        }

        // 2) VFX 场景是串行加载的，同样会被单个资源卡死。
        string DonQuixote_currentVfx = DonQuixote_CurrentVfxRef(DonQuixote_Session) ?? string.Empty;
        bool DonQuixote_vfxLoading = DonQuixote_VfxLoadingRef(DonQuixote_Session);
        if (DonQuixote_vfxLoading && DonQuixote_currentVfx.Length != 0)
        {
            if (!DonQuixote_FirstSeen.TryGetValue(DonQuixote_currentVfx, out long DonQuixote_seen))
            {
                DonQuixote_seen = DonQuixote_now;
                DonQuixote_FirstSeen[DonQuixote_currentVfx] = DonQuixote_now;
            }

            if (DonQuixote_now - DonQuixote_seen > DonQuixote_StuckMs)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] preload watchdog: dropped stuck VFX after "
                    + (DonQuixote_now - DonQuixote_seen) + "ms: " + DonQuixote_currentVfx, 0);
                DonQuixote_VfxLoadingRef(DonQuixote_Session) = false;
            }
        }

        // 3) 每 4 秒打一行进度，用来区分「Process 没跑」和「Process 在跑但队列不动」。
        if (DonQuixote_now - DonQuixote_LastReportMs >= DonQuixote_ReportMs)
        {
            DonQuixote_LastReportMs = DonQuixote_now;
            List<string> DonQuixote_sample = DonQuixote_loading.Take(3).ToList();
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] preload watchdog: session='" + DonQuixote_name
                + "' toLoad=" + DonQuixote_ToLoadRef(DonQuixote_Session).Count
                + " loading=" + DonQuixote_loading.Count
                + " finalizing=" + DonQuixote_FinalizingRef(DonQuixote_Session).Count
                + " vfx=" + DonQuixote_VfxQueueRef(DonQuixote_Session).Count
                + " vfxLoading=" + DonQuixote_vfxLoading
                + " currentVfx='" + DonQuixote_currentVfx + "'"
                + " sample=[" + string.Join(", ", DonQuixote_sample) + "]", 0);
        }
    }
}

/// <summary>
/// 第二个探针：确认 <see cref="NAssetLoader"/> 这个节点还在 <c>_Process</c>。
/// 如果上面那条「preload watchdog」一行都没有、这条却在刷，说明会话根本没被取出来处理。
/// </summary>
[HarmonyPatch(typeof(NAssetLoader), "_Process")]
internal static class DonQuixoteAssetLoaderProbe
{
    private static long DonQuixote_LastMs = -8000;

    private static bool DonQuixote_Warned;

    [HarmonyPostfix]
    private static void Postfix()
    {
        try
        {
            long DonQuixote_now = (long)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
            if (DonQuixote_now - DonQuixote_LastMs < 8000)
            {
                return;
            }

            DonQuixote_LastMs = DonQuixote_now;
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] asset loader node is ticking", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            if (!DonQuixote_Warned)
            {
                DonQuixote_Warned = true;
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] asset loader probe threw: " + DonQuixote_Exception, 0);
            }
        }
    }
}
