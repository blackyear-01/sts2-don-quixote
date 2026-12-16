using System;
using STS2RitsuLib;
using STS2RitsuLib.Data;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Utils.Persistence;

namespace DonQuixote;

/// <summary>
/// 模组持久化设置（全局，跨存档共享）。
/// </summary>
public sealed class DonQuixoteSettings
{
    /// <summary>
    /// 是否让「折射轨道线」作为第四层出现，默认开启。
    /// </summary>
    public bool EnableRefractionRail { get; set; } = true;

    /// <summary>
    /// 是否启用堕落值机制（堕落卡牌由堕落值转化而来），默认开启。
    /// </summary>
    public bool EnableCorruption { get; set; } = true;

    /// <summary>
    /// 单人游戏里非堂吉诃德角色是否仍会经历本模组的特殊事件，默认开启。
    /// </summary>
    public bool EnableForeignEvents { get; set; } = true;

    /// <summary>
    /// 流血增强：流血伤害穿透防御与各种限伤，默认开启。
    /// </summary>
    public bool EnableBleedEnhancement { get; set; } = true;

    /// <summary>
    /// 流血无上限：关闭后流血强度与层数的上限变为 99，默认开启（即不设上限）。
    /// </summary>
    public bool EnableBleedUncapped { get; set; } = true;

    /// <summary>
    /// 单回合血宴获取限制，默认关闭。
    /// </summary>
    public bool EnableFeastTurnLimit { get; set; }

    /// <summary>
    /// 根据流血造成的伤害获得血宴，默认关闭。
    /// 开启后流血每造成 1 点实际生命损失，额外给场上所有玩家角色各 1 点血宴。
    /// </summary>
    public bool EnableFeastFromBleedDamage { get; set; }

    /// <summary>
    /// 单回合血宴获取上限（30-1000），仅在 <see cref="EnableFeastTurnLimit"/> 开启时生效。
    /// </summary>
    public int FeastTurnLimit { get; set; } = 100;

    /// <summary>
    /// 是否启用「代码击杀」（La Sangre 直接斩杀），默认关闭。
    /// 关闭后该卡不再出现在卡牌奖励与商店里。
    /// </summary>
    public bool EnableCodeKill { get; set; }

    /// <summary>
    /// 场地卡获取门槛：消耗血宴总数每满 N 点，初始遗物发一张「幸福笑容如鲜花般绽放之地」（100-1000）。
    /// </summary>
    public int StageCardThreshold { get; set; } = 325;

    /// <summary>
    /// 摇曳【血魔】视为特殊防御，默认关闭。
    /// 开启后受敏捷与防御类附魔影响、获得时立即给等量护盾，结算时机改为我方回合开始时。
    /// </summary>
    public bool EnableWaveringAsDefense { get; set; }

    /// <summary>
    /// 桑丘联动（创意工坊 3764112372 的「Donquixote」模组角色），默认开启。
    /// 开启后与桑丘同队时，战斗开始时桑丘获得「二代眷属-桑丘」。
    /// </summary>
    public bool EnableSanchoCrossover { get; set; } = true;

    /// <summary>
    /// 非巴里战是否也启用「情感等级」，默认关闭。
    /// 只有在击败过一次白月骑士（巴里）之后才允许开启。
    /// </summary>
    public bool EnableEmotionLevelAnywhere { get; set; }

    /// <summary>
    /// 是否已经击败过白月骑士（巴里）。这是跨存档的永久记录，用来解锁
    /// <see cref="EnableEmotionLevelAnywhere"/>。
    /// </summary>
    public bool BarryDefeated { get; set; }
}

/// <summary>
/// 在 RitsuLib 的模组配置界面注册设置页。
/// </summary>
public static class DonQuixoteSettingsPage
{
    private const string DonQuixote_DataKey = "settings";

    /// <summary>
    /// 单回合血宴获取上限的可选范围。
    /// </summary>
    public const int DonQuixote_FeastTurnLimitMin = 30;

    /// <summary>
    /// 单回合血宴获取上限的可选范围。
    /// </summary>
    public const int DonQuixote_FeastTurnLimitMax = 1000;

    /// <summary>
    /// 场地卡获取门槛的可选范围。
    /// </summary>
    public const int DonQuixote_StageThresholdMin = 100;

    /// <summary>
    /// 场地卡获取门槛的可选范围。
    /// </summary>
    public const int DonQuixote_StageThresholdMax = 1000;

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_RailBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableRefractionRail,
        static (s, v) => s.EnableRefractionRail = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_CorruptionBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableCorruption,
        static (s, v) => s.EnableCorruption = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_ForeignEventsBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableForeignEvents,
        static (s, v) => s.EnableForeignEvents = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_BleedEnhancementBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableBleedEnhancement,
        static (s, v) => s.EnableBleedEnhancement = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_BleedUncappedBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableBleedUncapped,
        static (s, v) => s.EnableBleedUncapped = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_FeastTurnLimitBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableFeastTurnLimit,
        static (s, v) => s.EnableFeastTurnLimit = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, int> DonQuixote_FeastTurnLimitValueBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.FeastTurnLimit,
        static (s, v) => s.FeastTurnLimit = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_FeastFromBleedDamageBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableFeastFromBleedDamage,
        static (s, v) => s.EnableFeastFromBleedDamage = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_CodeKillBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableCodeKill,
        static (s, v) => s.EnableCodeKill = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, int> DonQuixote_StageThresholdBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.StageCardThreshold,
        static (s, v) => s.StageCardThreshold = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_WaveringDefenseBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableWaveringAsDefense,
        static (s, v) => s.EnableWaveringAsDefense = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_SanchoCrossoverBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableSanchoCrossover,
        static (s, v) => s.EnableSanchoCrossover = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_EmotionLevelBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.EnableEmotionLevelAnywhere,
        static (s, v) => s.EnableEmotionLevelAnywhere = v);

    private static readonly ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_BarryDefeatedBinding = new(
        DonQuixoteModEntry.DonQuixote_ModId,
        DonQuixote_DataKey,
        SaveScope.Global,
        static s => s.BarryDefeated,
        static (s, v) => s.BarryDefeated = v);

    /// <summary>
    /// 当前是否启用第四层；读取失败时按默认（开启）处理。
    /// </summary>
    public static bool DonQuixote_RailEnabled =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.RefractionRail
        ?? DonQuixote_ReadBool(DonQuixote_RailBinding, true);

    /// <summary>
    /// 「新局章节表」用的第四层开关。
    ///
    /// 关键区别：<c>ActModel.GetRandomList</c> 是在 <see cref="RunState"/> 建好**之前**跑的，
    /// 这时 <see cref="DonQuixoteRunSettingsSync.DonQuixote_Current"/> 还指着上一局
    /// （RunManager.State 的 setter 还没被调用），拿它判断会读到上一局的存档值 ——
    /// 上一局关过第四层，之后无论怎么打开开关，新局都开不出来。
    ///
    /// 所以这里按「大厅暂存值（刚点开始时的设置） → 本机设置」取，绝不读旧局快照。
    /// 新局章节表只由主机 / 单机构建，客机拿的是同步过去的 Acts，用本机设置是安全的。
    /// </summary>
    public static bool DonQuixote_RailEnabledForNewRun
    {
        get
        {
            DonQuixoteRunSettings DonQuixote_Staged = DonQuixoteRunSettingsSync.DonQuixote_StagedValue;
            if (DonQuixote_Staged != null)
            {
                return DonQuixote_Staged.RefractionRail;
            }

            return DonQuixote_ReadBool(DonQuixote_RailBinding, true);
        }
    }

    /// <summary>
    /// 当前是否启用堕落值机制（关闭后手牌不再被转化）；读取失败时按默认（开启）处理。
    /// </summary>
    public static bool DonQuixote_CorruptionEnabled =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.Corruption
        ?? DonQuixote_ReadBool(DonQuixote_CorruptionBinding, true);

    /// <summary>
    /// 单人游戏里非堂吉诃德角色是否仍经历本模组特殊事件；读取失败时按默认（开启）处理。
    /// </summary>
    public static bool DonQuixote_ForeignEventsEnabled =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.ForeignEvents
        ?? DonQuixote_ReadBool(DonQuixote_ForeignEventsBinding, true);

    /// <summary>
    /// 流血伤害是否穿透防御与限伤；读取失败时按默认（开启）处理。
    /// </summary>
    public static bool DonQuixote_BleedEnhanced =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.BleedEnhancement
        ?? DonQuixote_ReadBool(DonQuixote_BleedEnhancementBinding, true);

    /// <summary>
    /// 流血强度 / 层数是否无上限；读取失败时按默认（开启）处理。
    /// </summary>
    public static bool DonQuixote_BleedUncapped =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.BleedUncapped
        ?? DonQuixote_ReadBool(DonQuixote_BleedUncappedBinding, true);

    /// <summary>
    /// 是否启用单回合血宴获取限制；读取失败时按默认（关闭）处理。
    /// </summary>
    public static bool DonQuixote_FeastTurnLimitEnabled =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.FeastTurnLimitEnabled
        ?? DonQuixote_ReadBool(DonQuixote_FeastTurnLimitBinding, false);

    /// <summary>
    /// 是否根据流血造成的伤害获得血宴；读取失败时按默认（关闭）处理。
    /// 这项会改变战斗数值（多一份血宴），所以同样走「本局生效设置」。
    /// </summary>
    public static bool DonQuixote_FeastFromBleedDamageEnabled =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.FeastFromBleedDamage
        ?? DonQuixote_ReadBool(DonQuixote_FeastFromBleedDamageBinding, false);

    /// <summary>
    /// 单回合血宴获取上限，读取时夹到 30-1000；读取失败时按 100 处理。
    /// </summary>
    public static int DonQuixote_FeastTurnLimit
    {
        get
        {
            DonQuixoteRunSettings DonQuixote_Run = DonQuixoteRunSettingsSync.DonQuixote_Current;
            if (DonQuixote_Run != null)
            {
                return DonQuixote_Clamp(
                    DonQuixote_Run.FeastTurnLimit,
                    DonQuixote_FeastTurnLimitMin,
                    DonQuixote_FeastTurnLimitMax);
            }

            return DonQuixote_Clamp(
                DonQuixote_ReadInt(DonQuixote_FeastTurnLimitValueBinding, 100),
                DonQuixote_FeastTurnLimitMin,
                DonQuixote_FeastTurnLimitMax);
        }
    }

    /// <summary>
    /// 是否启用代码击杀；读取失败时按默认（关闭）处理。
    /// </summary>
    public static bool DonQuixote_CodeKillEnabled =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.CodeKill
        ?? DonQuixote_ReadBool(DonQuixote_CodeKillBinding, false);

    /// <summary>
    /// 场地卡获取门槛，读取时夹到 100-1000；读取失败时按 325 处理。
    /// </summary>
    public static int DonQuixote_StageCardThreshold
    {
        get
        {
            DonQuixoteRunSettings DonQuixote_Run = DonQuixoteRunSettingsSync.DonQuixote_Current;
            if (DonQuixote_Run != null)
            {
                return DonQuixote_Clamp(
                    DonQuixote_Run.StageCardThreshold,
                    DonQuixote_StageThresholdMin,
                    DonQuixote_StageThresholdMax);
            }

            return DonQuixote_Clamp(
                DonQuixote_ReadInt(DonQuixote_StageThresholdBinding, 325),
                DonQuixote_StageThresholdMin,
                DonQuixote_StageThresholdMax);
        }
    }

    /// <summary>
    /// 是否把摇曳【血魔】当作特殊防御结算；读取失败时按默认（关闭）处理。
    /// </summary>
    public static bool DonQuixote_WaveringAsDefense =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.WaveringAsDefense
        ?? DonQuixote_ReadBool(DonQuixote_WaveringDefenseBinding, false);

    /// <summary>
    /// 是否启用桑丘联动（与 3764112372 的桑丘同队时给桑丘施加「二代眷属-桑丘」）；读取失败时按默认（开启）处理。
    /// 这项会改变战斗状态，所以同样走「本局生效设置」，避免两端一个发效果一个不发导致分叉。
    /// </summary>
    public static bool DonQuixote_SanchoCrossoverEnabled =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.SanchoCrossover
        ?? DonQuixote_ReadBool(DonQuixote_SanchoCrossoverBinding, true);

    /// <summary>
    /// 非巴里战是否也启用「情感等级」；读取失败时按默认（关闭）处理。
    /// 这项会改变战斗状态（给玩家挂状态），所以同样走「本局生效设置」。
    /// </summary>
    public static bool DonQuixote_EmotionLevelAnywhereEnabled =>
        DonQuixoteRunSettingsSync.DonQuixote_Current?.EmotionLevelAnywhere
        ?? DonQuixote_ReadBool(DonQuixote_EmotionLevelBinding, false);

    /// <summary>
    /// 是否已经击败过白月骑士（巴里）——只有为 true 时设置页里那个开关才能被打开。
    /// </summary>
    public static bool DonQuixote_BarryDefeated =>
        DonQuixote_ReadBool(DonQuixote_BarryDefeatedBinding, false);

    /// <summary>
    /// 记下「已击败巴里」这条永久进度（跨存档，写进模组自己的 settings.json）。
    /// 只在第一次击败时写盘，之后直接返回。
    /// </summary>
    public static void DonQuixote_MarkBarryDefeated()
    {
        try
        {
            if (DonQuixote_BarryDefeated)
            {
                return;
            }

            DonQuixote_BarryDefeatedBinding.Write(true);
            DonQuixote_BarryDefeatedBinding.Save();

            DonQuixoteModEntry.DonQuixote_Logger?.Info(
                "[DonQuixote] barry defeated once: emotion-level-anywhere unlocked", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] failed to record barry defeat: " + DonQuixote_Exception.Message, 0);
        }
    }

    /// <summary>
    /// 当前本机设置的一份快照（主机用它写入 run 存档，联机时客机跟随这份值）。
    /// </summary>
    public static DonQuixoteRunSettings DonQuixote_Snapshot()
    {
        return new DonQuixoteRunSettings
        {
            BleedEnhancement = DonQuixote_ReadBool(DonQuixote_BleedEnhancementBinding, true),
            BleedUncapped = DonQuixote_ReadBool(DonQuixote_BleedUncappedBinding, true),
            FeastTurnLimitEnabled = DonQuixote_ReadBool(DonQuixote_FeastTurnLimitBinding, false),
            FeastFromBleedDamage = DonQuixote_ReadBool(DonQuixote_FeastFromBleedDamageBinding, false),
            FeastTurnLimit = DonQuixote_Clamp(
                DonQuixote_ReadInt(DonQuixote_FeastTurnLimitValueBinding, 100),
                DonQuixote_FeastTurnLimitMin,
                DonQuixote_FeastTurnLimitMax),
            CodeKill = DonQuixote_ReadBool(DonQuixote_CodeKillBinding, false),
            StageCardThreshold = DonQuixote_Clamp(
                DonQuixote_ReadInt(DonQuixote_StageThresholdBinding, 325),
                DonQuixote_StageThresholdMin,
                DonQuixote_StageThresholdMax),
            WaveringAsDefense = DonQuixote_ReadBool(DonQuixote_WaveringDefenseBinding, false),
            Corruption = DonQuixote_ReadBool(DonQuixote_CorruptionBinding, true),
            ForeignEvents = DonQuixote_ReadBool(DonQuixote_ForeignEventsBinding, true),
            RefractionRail = DonQuixote_ReadBool(DonQuixote_RailBinding, true),
            SanchoCrossover = DonQuixote_ReadBool(DonQuixote_SanchoCrossoverBinding, true),
            EmotionLevelAnywhere = DonQuixote_ReadBool(DonQuixote_EmotionLevelBinding, false),
        };
    }

    private static bool DonQuixote_ReadBool(
        ModSettingsValueBinding<DonQuixoteSettings, bool> DonQuixote_binding,
        bool DonQuixote_fallback)
    {
        try
        {
            return DonQuixote_binding.Read();
        }
        catch (Exception)
        {
            return DonQuixote_fallback;
        }
    }

    private static int DonQuixote_ReadInt(
        ModSettingsValueBinding<DonQuixoteSettings, int> DonQuixote_binding,
        int DonQuixote_fallback)
    {
        try
        {
            return DonQuixote_binding.Read();
        }
        catch (Exception)
        {
            return DonQuixote_fallback;
        }
    }

    private static int DonQuixote_Clamp(int DonQuixote_value, int DonQuixote_min, int DonQuixote_max)
    {
        if (DonQuixote_value < DonQuixote_min)
        {
            return DonQuixote_min;
        }

        return DonQuixote_value > DonQuixote_max ? DonQuixote_max : DonQuixote_value;
    }

    /// <summary>
    /// 注册数据存储与设置页，需在模组初始化时调用一次。
    /// </summary>
    public static void DonQuixote_Register()
    {
        try
        {
            ModDataStore.For(DonQuixoteModEntry.DonQuixote_ModId).Register<DonQuixoteSettings>(
                key: DonQuixote_DataKey,
                fileName: "settings.json",
                scope: SaveScope.Global,
                defaultFactory: static () => new DonQuixoteSettings(),
                autoCreateIfMissing: true);

            // 联机同步用的「本局生效设置」槽位（写进 run 存档，客机只读）。
            DonQuixoteRunSettingsSync.DonQuixote_Init();

            // 先古后续事件的待演状态（读档/重进游戏后补演）。
            Events.DonQuixoteFollowUpStore.DonQuixote_Init();

            RitsuLibFramework.RegisterModSettings(DonQuixoteModEntry.DonQuixote_ModId, page => page
                .WithTitle(ModSettingsText.Literal("堂吉诃德"))
                .WithModDisplayName(ModSettingsText.Literal("堂吉诃德"))
                .WithVisibleOnHostSurfaces(ModSettingsHostSurface.MainMenu | ModSettingsHostSurface.RunPause)
                .AddSection("levels", section => section
                    .WithTitle(ModSettingsText.Literal("关卡"))
                    .AddToggle(
                        "refraction_rail",
                        ModSettingsText.Literal("启用第四层折射轨道线"),
                        DonQuixote_RailBinding))
                .AddSection("mechanics", section => section
                    .WithTitle(ModSettingsText.Literal("机制"))
                    .AddToggle(
                        "bleed_enhancement",
                        ModSettingsText.Literal("流血增强"),
                        DonQuixote_BleedEnhancementBinding,
                        ModSettingsText.Literal("关闭后流血伤害将不再能穿透防御和各种限伤，如坚不可摧、无实体、难以杀灭等"))
                    .AddToggle(
                        "bleed_uncapped",
                        ModSettingsText.Literal("流血无上限"),
                        DonQuixote_BleedUncappedBinding,
                        ModSettingsText.Literal("关闭后流血强度和层数的施加上限变为99"))
                    .AddToggle(
                        "feast_from_bleed_damage",
                        ModSettingsText.Literal("根据流血造成的伤害获得血宴"),
                        DonQuixote_FeastFromBleedDamageBinding,
                        ModSettingsText.Literal("开启后只有流血造成伤害才能获得血宴"))
                    .AddToggle(
                        "feast_turn_limit",
                        ModSettingsText.Literal("单回合血宴获取限制"),
                        DonQuixote_FeastTurnLimitBinding,
                        ModSettingsText.Literal("开启后，每个回合能获得的血宴总量不会超过下方数值"))
                    .AddIntSlider(
                        "feast_turn_limit_value",
                        ModSettingsText.Literal("单回合血宴获取上限"),
                        DonQuixote_FeastTurnLimitValueBinding,
                        DonQuixote_FeastTurnLimitMin,
                        DonQuixote_FeastTurnLimitMax,
                        1,
                        null,
                        ModSettingsText.Literal("可以直接拖动，也可以点右侧数值框填写预期数值"))
                    .WithEntryVisibleWhen(
                        "feast_turn_limit_value",
                        static () => DonQuixote_FeastTurnLimitEnabled)
                    .AddToggle(
                        "corruption",
                        ModSettingsText.Literal("启用堕落值机制"),
                        DonQuixote_CorruptionBinding,
                        ModSettingsText.Literal("关闭后堕落卡牌将不再能通过转化获取，只能通过卡牌奖励获取"))
                    .AddToggle(
                        "wavering_as_defense",
                        ModSettingsText.Literal("摇曳【血魔】视为特殊防御"),
                        DonQuixote_WaveringDefenseBinding,
                        ModSettingsText.Literal("开启后摇曳【血魔】将会受到与防御相关的附魔和敏捷影响，且获得时直接等量的护盾值，触发时机更改为我方回合开始时"))
                    .AddToggle(
                        "emotion_level_anywhere",
                        ModSettingsText.Literal("非巴里战启用情感等级"),
                        DonQuixote_EmotionLevelBinding,
                        ModSettingsText.Literal("在非巴里战启用情感等级，只有在击败一次巴里后才能开启"))
                    .WithEntryEnabledWhen(
                        "emotion_level_anywhere",
                        static () => DonQuixote_BarryDefeated))
                .AddSection("cards", section => section
                    .WithTitle(ModSettingsText.Literal("卡牌"))
                    .AddToggle(
                        "code_kill",
                        ModSettingsText.Literal("启用代码击杀"),
                        DonQuixote_CodeKillBinding,
                        ModSettingsText.Literal("关闭后堂吉诃德派硬血奥义-La Sangre将不会出现在卡牌奖励和商店中"))
                    .AddIntSlider(
                        "stage_card_threshold",
                        ModSettingsText.Literal("场地卡获取限制"),
                        DonQuixote_StageThresholdBinding,
                        DonQuixote_StageThresholdMin,
                        DonQuixote_StageThresholdMax,
                        1,
                        null,
                        ModSettingsText.Literal("用于影响初始遗物给予幸福笑容如鲜花般绽放之地的前置条件：消耗血宴总数每满该数值发一张。可以直接拖动，也可以点右侧数值框填写预期数值")))
                .AddSection("events", section => section
                    .WithTitle(ModSettingsText.Literal("事件"))
                    .AddToggle(
                        "foreign_events",
                        ModSettingsText.Literal("非本模组角色仍启用特殊事件"),
                        DonQuixote_ForeignEventsBinding,
                        ModSettingsText.Literal("关闭后单人游戏非堂吉诃德角色将不再经历本模组特殊事件")))
                .AddSection("crossover", section => section
                    .WithTitle(ModSettingsText.Literal("联动"))
                    .AddToggle(
                        "sancho_crossover",
                        ModSettingsText.Literal("桑丘联动"),
                        DonQuixote_SanchoCrossoverBinding,
                        ModSettingsText.Literal("开启后，与创意工坊模组 3764112372（桑丘）的角色同队时，战斗开始时桑丘获得「二代眷属-桑丘」"))));

            DonQuixoteModEntry.DonQuixote_Logger?.Info("[DonQuixote] settings page registered", 0);
        }
        catch (Exception DonQuixote_Exception)
        {
            DonQuixoteModEntry.DonQuixote_Logger?.Warn(
                "[DonQuixote] settings page registration failed: " + DonQuixote_Exception.Message, 0);
        }
    }
}
