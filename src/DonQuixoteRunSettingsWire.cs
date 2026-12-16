using System;
using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Runs;
using STS2RitsuLib.Networking.MessageExtensions;
using STS2RitsuLib.Networking.Sidecar;

namespace DonQuixote;

/// <summary>
/// 本局模组设置的另一条同步通道：搭在 <see cref="LobbyBeginRunMessage"/> 的消息尾部。
///
/// 为什么不直接用 RitsuLib 的 <c>RunSavedData</c> 大厅载荷：
/// 那条路的写入回调读的是 <c>RunSavedDataLobbyBeginRunMessageState.PreparedNewRunPayload</c>，
/// 而这个字段是「一次性」的 —— 主机自己 <c>InitializeNewRun</c> 时就被 <c>ConsumePreparedPayload()</c>
/// 清空了。实测主机日志顺序是：
/// <c>staging event: reason=Committing</c> → 50ms 后 <c>run settings imported: role=Host</c>，
/// 而客机那边只有 <c>client has no host settings snapshot, using defaults</c> ——
/// 也就是说客机收到的 <c>LobbyBeginRunMessage</c> 尾部是空的（发送序列化时那个字段已经被主机吃掉）。
///
/// 所以这里自己注册一条**独立的**尾部扩展（ID 和 RitsuLib 的不同，两者共存）：
/// 载荷放在我们自己的静态字段里，主机写进去之后**不清理**，序列化那一刻必定还在；
/// 客机在 <c>TryDeserializeMessage</c> 的尾部读取钩子里收下，等 run 建好后由
/// <see cref="DonQuixoteRunSettingsSync"/> 补进 run 存档槽位。
/// </summary>
internal static class DonQuixoteRunSettingsWire
{
    private const string DonQuixote_ExtensionId = "donquixote.runSettings";

    private const int DonQuixote_Version = 1;

    private static readonly JsonSerializerOptions DonQuixote_JsonOptions = new()
    {
        WriteIndented = false
    };

    /// <summary>主机侧：开局那一刻的本局设置（UTF8 JSON）。写进消息尾部后不清空。</summary>
    private static byte[]? DonQuixote_HostPayload;

    /// <summary>客机侧：从消息尾部收到的本局设置（UTF8 JSON），补进 run 槽位后清空。</summary>
    private static string? DonQuixote_IncomingJson;

    private static bool DonQuixote_Registered;

    private static bool DonQuixote_RegisterFailed;

    private static bool DonQuixote_WriteLogged;

    // ── Sidecar 类型化消息（主通道） ─────────────────────────────────────────
    //
    // 为什么不用原版 INetMessage：原版 MessageTypes 把「所有模组里的 INetMessage 子类型」
    // 按**类型名排序后的下标**当 opcode（NetTypeCache），两端模组集不同就会错位。
    //
    // RitsuLib 的 Sidecar 用 moduleId + messageKey 做**哈希**定 opcode
    // （RitsuLibSidecarOpcodes.For），两端模组集不同也不会撞；而且它自己带握手/可达性协商，
    // 走可靠传输（StableSync），不依赖任何原版消息的尾部空间。
    private const string DonQuixote_SidecarModule = "DonQuixote";

    private const string DonQuixote_SidecarKey = "run_settings";

    private static readonly RitsuLibSidecarMessageDescriptor<DonQuixoteRunSettings> DonQuixote_SidecarDescriptor =
        new(
            DonQuixote_SidecarModule,
            DonQuixote_SidecarKey,
            DonQuixote_SerializeSidecar,
            DonQuixote_DeserializeSidecar);

    private static bool DonQuixote_SidecarReady;

    private static RunState? DonQuixote_PublishedRun;

    private static long DonQuixote_LastPublishTicks;

    private static bool DonQuixote_PublishRetryLogged;

    /// <summary>是否已经收到主机那份、还没补进 run 槽位（诊断日志用）。</summary>
    internal static bool DonQuixote_HasPendingIncoming
    {
        get { return !string.IsNullOrWhiteSpace(DonQuixote_IncomingJson); }
    }

    internal static void DonQuixote_Init()
    {
        if (DonQuixote_Registered || DonQuixote_RegisterFailed)
        {
            return;
        }

        try
        {
            RitsuNetMessageTailExtensions.RegisterBytes<LobbyBeginRunMessage>(
                DonQuixote_ExtensionId,
                DonQuixote_Version,
                DonQuixote_WritePayload,
                DonQuixote_ReadPayload);

            DonQuixote_Registered = true;

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] run settings wire registered (lobby begin-run tail)", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixote_RegisterFailed = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run settings wire registration failed: " + DonQuixote_Exception.Message, 0);
        }

        DonQuixote_InitSidecar();
    }

    /// <summary>
    /// 注册 Sidecar 类型化消息（主同步通道）。必须在两端都执行，主机才能广播、客机才能收。
    /// </summary>
    private static void DonQuixote_InitSidecar()
    {
        if (DonQuixote_SidecarReady)
        {
            return;
        }

        try
        {
            RitsuLibSidecarTypedMessageRegistry.Subscribe(
                DonQuixote_SidecarDescriptor,
                DonQuixote_OnSidecarMessage);

            DonQuixote_SidecarReady = true;

            // Sidecar 会话可能在开局之后才 bind（局域网/Steam 握手时序不定）：
            // 每次 bind 都把「本局已发布」标记清掉，让主机重新广播一次。
            RitsuLibSidecarEvents.OnSessionBound(DonQuixote_OnSidecarSessionBound);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] run settings sidecar channel registered", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run settings sidecar registration failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    private static void DonQuixote_OnSidecarSessionBound(SidecarSessionBoundEvent DonQuixote_Event)
    {
        DonQuixote_PublishedRun = null;
        DonQuixote_LastPublishTicks = 0;
        DonQuixote_PublishRetryLogged = false;

        DonQuixoteModEntry.DonQuixote_Logger?.Info(
            "[DonQuixote] sidecar session bound (epoch=" + DonQuixote_Event.Epoch + "), will republish run settings", 0);

        DonQuixoteRunSettingsSync.DonQuixote_PublishStoredToClients();
    }

    private static byte[] DonQuixote_SerializeSidecar(DonQuixoteRunSettings DonQuixote_Settings)
    {
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(DonQuixote_Settings, DonQuixote_JsonOptions));
    }

    private static DonQuixoteRunSettings DonQuixote_DeserializeSidecar(ReadOnlySpan<byte> DonQuixote_Payload)
    {
        return JsonSerializer.Deserialize<DonQuixoteRunSettings>(DonQuixote_Payload, DonQuixote_JsonOptions)
            ?? new DonQuixoteRunSettings();
    }

    /// <summary>
    /// 客机：收到主机广播的本局设置。只存不应用 —— 处理回调可能不在 Godot 主线程，
    /// 实际写入 run 槽位统一交给主线程的 <see cref="DonQuixote_TryApplyIncoming"/>。
    /// </summary>
    private static void DonQuixote_OnSidecarMessage(RitsuLibSidecarTypedDispatchContext<DonQuixoteRunSettings> DonQuixote_Context)
    {
        try
        {
            DonQuixoteRunSettings DonQuixote_Settings = DonQuixote_Context.Message;
            if (DonQuixote_Settings == null)
            {
                return;
            }

            DonQuixote_IncomingJson = JsonSerializer.Serialize(DonQuixote_Settings, DonQuixote_JsonOptions);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] run settings sidecar received: from=" + DonQuixote_Context.SenderNetId
                + " hostIngest=" + DonQuixote_Context.IsHostIngest
                + " emotion=" + DonQuixote_Settings.EmotionLevelAnywhere
                + " sancho=" + DonQuixote_Settings.SanchoCrossover
                + " bleed=" + DonQuixote_Settings.BleedEnhancement, 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run settings sidecar receive failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 主机：把「本局生效设置」广播给所有客机。
    ///
    /// 不在开局那一拍强行发送（那时候 <c>RunManager.NetService</c> 可能还没挂上、Sidecar 会话
    /// 也可能还没 bind），而是每次解析设置时重试，成功一次就按 run 记住。用 500ms 节流，
    /// 避免热路径里刷日志/刷网络。
    /// </summary>
    internal static void DonQuixote_TryPublishHostSidecar(
        RunState? DonQuixote_Run,
        DonQuixoteRunSettings? DonQuixote_Settings)
    {
        if (DonQuixote_Run == null || DonQuixote_Settings == null || !DonQuixote_SidecarReady)
        {
            return;
        }

        if (ReferenceEquals(DonQuixote_PublishedRun, DonQuixote_Run))
        {
            return;
        }

        long DonQuixote_Now = Environment.TickCount64;
        if (DonQuixote_Now - DonQuixote_LastPublishTicks < 500)
        {
            return;
        }

        DonQuixote_LastPublishTicks = DonQuixote_Now;

        try
        {
            INetGameService? DonQuixote_Net = RunManager.Instance?.NetService;
            if (DonQuixote_Net == null || DonQuixote_Net.Type == NetGameType.Client)
            {
                return;
            }

            if (!RitsuLibSidecarTypedMessageRegistry.Broadcast(
                    DonQuixote_Net,
                    DonQuixote_SidecarDescriptor,
                    DonQuixote_Settings))
            {
                if (!DonQuixote_PublishRetryLogged)
                {
                    DonQuixote_PublishRetryLogged = true;
                    DonQuixoteModEntry.DonQuixote_Logger?.Info(
                        "[DonQuixote] run settings sidecar broadcast not accepted yet (will retry)", 0);
                }

                return;
            }

            DonQuixote_PublishedRun = DonQuixote_Run;
            DonQuixote_PublishRetryLogged = false;

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] run settings sidecar broadcast: emotion=" + DonQuixote_Settings.EmotionLevelAnywhere
                + " sancho=" + DonQuixote_Settings.SanchoCrossover
                + " bleed=" + DonQuixote_Settings.BleedEnhancement, 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run settings sidecar broadcast failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 主机：把「本局生效设置」记到静态字段里，等 <see cref="LobbyBeginRunMessage"/> 序列化时写给客机。
    /// 只在主机路径调用（<see cref="DonQuixoteRunSettingsSync"/> 的暂存里）。
    /// </summary>
    internal static void DonQuixote_PublishHost(DonQuixoteRunSettings DonQuixote_Settings)
    {
        DonQuixote_Init();

        if (DonQuixote_Settings == null)
        {
            return;
        }

        try
        {
            string DonQuixote_Json = JsonSerializer.Serialize(DonQuixote_Settings, DonQuixote_JsonOptions);
            DonQuixote_HostPayload = Encoding.UTF8.GetBytes(DonQuixote_Json);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run settings wire publish failed: " + DonQuixote_Exception.Message, 0);
        }

        // 大厅那一拍也顺手尝试一次 Sidecar 广播（这时候 NetService 通常还没挂上，
        // 失败无妨 —— RunSettings 解析时会继续重试）。
        DonQuixote_TryPublishHostSidecar(
            DonQuixoteRunSettingsSync.DonQuixote_TryGetRunState(),
            DonQuixote_Settings);
    }

    private static byte[]? DonQuixote_WritePayload(LobbyBeginRunMessage DonQuixote_Message)
    {
        // 单机 / 客机没有这份载荷 → 返回 null，尾部就不写这一条（不影响别家的扩展）。
        if (!DonQuixote_WriteLogged)
        {
            DonQuixote_WriteLogged = true;
            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] run settings tail write: bytes="
                + (DonQuixote_HostPayload?.Length ?? 0), 0);
        }

        return DonQuixote_HostPayload;
    }

    private static void DonQuixote_ReadPayload(int DonQuixote_Version_, ReadOnlyMemory<byte> DonQuixote_Payload)
    {
        try
        {
            if (DonQuixote_Version_ != DonQuixote_Version)
            {
                DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                    "[DonQuixote] run settings wire version mismatch: got " + DonQuixote_Version_
                    + " expected " + DonQuixote_Version, 0);
                return;
            }

            string DonQuixote_Json = Encoding.UTF8.GetString(DonQuixote_Payload.Span);
            if (string.IsNullOrWhiteSpace(DonQuixote_Json))
            {
                return;
            }

            DonQuixote_IncomingJson = DonQuixote_Json;

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] run settings wire received: bytes=" + DonQuixote_Payload.Length, 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run settings wire read failed: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 客机：run 已经建好、但槽位里还没有值（主机那份没同步过来）时，用消息尾部收到的那份补上。
    /// 成功返回 true 并清掉待处理载荷。
    /// </summary>
    internal static bool DonQuixote_TryApplyIncoming(RunState? DonQuixote_Run)
    {
        if (DonQuixote_Run == null || string.IsNullOrWhiteSpace(DonQuixote_IncomingJson))
        {
            return false;
        }

        try
        {
            DonQuixoteRunSettings? DonQuixote_Settings =
                JsonSerializer.Deserialize<DonQuixoteRunSettings>(DonQuixote_IncomingJson, DonQuixote_JsonOptions);

            if (DonQuixote_Settings == null)
            {
                return false;
            }

            DonQuixote_IncomingJson = null;

            DonQuixoteRunSettingsSync.DonQuixote_ApplySynced(DonQuixote_Run, DonQuixote_Settings);

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] run settings wire applied to run: emotion=" + DonQuixote_Settings.EmotionLevelAnywhere
                + " sancho=" + DonQuixote_Settings.SanchoCrossover
                + " bleed=" + DonQuixote_Settings.BleedEnhancement, 0);

            return true;
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] run settings wire apply failed: " + DonQuixote_Exception.Message, 0);
            return false;
        }
    }
}
