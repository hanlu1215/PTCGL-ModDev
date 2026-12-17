// Ported from Quaxly.Localization (Apache-2.0), Quaxly.Localization.Core/Text/BuiltInStartupTexts.g.cs.
// 47 built-in Simplified Chinese translations for StartupLocalization (keys from resources.assets StartupLocalization asset).
// Regenerate upstream when the game changes its startup strings; see THIRD-PARTY-NOTICES.md.
#nullable enable
using System;
using System.Collections.Generic;

namespace PTCGL.Localization;

/// <summary>启动页文本表的内置简体中文译文，供 <c>ui</c> 未就绪或缺键时使用（<c>Quaxly.Localization/docs/startup-texts.md</c>）。</summary>
public static class BuiltInStartupTexts
{
    /// <summary>读取键集合时桌面客户端 <c>resources.assets</c> 的 SHA-256，小写十六进制。</summary>
    public const string ResourcesAssetsSha256 = "9d8c0c1a7588b0c741e76f17a5851b2cd9c35920a7e2a607eecf23c168b94ad6";

    /// <summary>游戏 <c>StartupLocalization</c> 资产里的全部 locId，按照序数排序。</summary>
    public static IReadOnlyList<string> GameKeys { get; } = new[]
    {
        "app_device_unsupported",
        "app_error_connection",
        "app_error_connectrion_lost",
        "app_error_failed_download",
        "app_error_failed_load",
        "app_ios_migration",
        "app_maintenance",
        "app_specs_min",
        "app_update_available",
        "app_update_now",
        "global_cancel",
        "global_continue",
        "global_notice",
        "global_ok",
        "global_retry",
        "inbox_scheduled_maintenance",
        "loading_screen_1",
        "loading_screen_2",
        "loading_screen_3",
        "loading_screen_4",
        "loading_screen_5",
        "loading_screen_6",
        "loading_screen_7",
        "loading_screen_8",
        "overflow_login",
        "overflow_login_save",
        "overflow_quit",
        "ptcs_create",
        "ptcs_forgot_pw",
        "ptcs_forgot_un",
        "settings_de",
        "settings_de_lower",
        "settings_en",
        "settings_en_lower",
        "settings_es",
        "settings_es_lower",
        "settings_esla",
        "settings_esla_lower",
        "settings_fr",
        "settings_fr_lower",
        "settings_it",
        "settings_it_lower",
        "settings_ptbr",
        "settings_ptbr_lower",
        "startup_language_confirm",
        "startup_language_title",
        "startup_select_language",
    };

    /// <summary>locId 到简体中文译文，locId 按照序数比较。</summary>
    public static IReadOnlyDictionary<string, string> Translations { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["app_device_unsupported"] = "此设备不受支持。", // hook-check: ignore
        ["app_error_connection"] = "未检测到网络连接，请检查网络连接后重试。", // hook-check: ignore
        ["app_error_connectrion_lost"] = "网络连接已断开，请检查网络连接后重试。", // hook-check: ignore
        ["app_error_failed_download"] = "下载附加内容时出现问题，请重试。<br>错误：{0}", // hook-check: ignore
        ["app_error_failed_load"] = "加载 Pokémon TCG Live 时出现问题，请重试。<br>错误：{0}", // hook-check: ignore
        ["app_ios_migration"] = "要创建 Pokémon Trainer Central 账号，请访问 {0}", // hook-check: ignore
        ["app_maintenance"] = "服务器正在维护中，请稍后重试。", // hook-check: ignore
        ["app_specs_min"] = "此设备未达到运行 Pokémon Trading Card Game Live 所需的最低配置，请尝试使用其他设备。", // hook-check: ignore
        ["app_update_available"] = "Pokémon TCG Live 有可用更新，请下载最新更新以继续游戏。", // hook-check: ignore
        ["app_update_now"] = "立即更新", // hook-check: ignore
        ["global_cancel"] = "取消", // hook-check: ignore
        ["global_continue"] = "继续", // hook-check: ignore
        ["global_notice"] = "通知", // hook-check: ignore
        ["global_ok"] = "确定", // hook-check: ignore
        ["global_retry"] = "重试", // hook-check: ignore
        ["inbox_scheduled_maintenance"] = "服务器例行维护预计将于 {0} UTC 开始，于 {1} UTC 结束。感谢你的耐心等待。", // hook-check: ignore
        ["loading_screen_1"] = "正在加载资源 {0}/{1}", // hook-check: ignore
        ["loading_screen_2"] = "正在从服务器加载数据 {0}/{1}", // hook-check: ignore
        ["loading_screen_3"] = "正在收集本地资源 {0}/{1}", // hook-check: ignore
        ["loading_screen_4"] = "正在初始化场景 {0}/{1}", // hook-check: ignore
        ["loading_screen_5"] = "正在捕捉野生宝可梦{0}/{1}", // hook-check: ignore
        ["loading_screen_6"] = "正在印制卡牌 {0}/{1}", // hook-check: ignore
        ["loading_screen_7"] = "正在唤醒博士 {0}/{1}", // hook-check: ignore
        ["loading_screen_8"] = "正在补充商店库存 {0}/{1}", // hook-check: ignore
        ["overflow_login"] = "登录 Pokémon Trainer Central", // hook-check: ignore
        ["overflow_login_save"] = "登录以使用更多功能！", // hook-check: ignore
        ["overflow_quit"] = "退出游戏", // hook-check: ignore
        ["ptcs_create"] = "创建账号！", // hook-check: ignore
        ["ptcs_forgot_pw"] = "忘记密码？", // hook-check: ignore
        ["ptcs_forgot_un"] = "忘记用户名？", // hook-check: ignore
        ["settings_de"] = "Deutsch", // hook-check: ignore
        ["settings_de_lower"] = "deutsch", // hook-check: ignore
        ["settings_en"] = "English", // hook-check: ignore
        ["settings_en_lower"] = "english", // hook-check: ignore
        ["settings_es"] = "Español", // hook-check: ignore
        ["settings_es_lower"] = "español", // hook-check: ignore
        ["settings_esla"] = "Español latino", // hook-check: ignore
        ["settings_esla_lower"] = "español latino", // hook-check: ignore
        ["settings_fr"] = "Français", // hook-check: ignore
        ["settings_fr_lower"] = "français", // hook-check: ignore
        ["settings_it"] = "Italiano", // hook-check: ignore
        ["settings_it_lower"] = "italiano", // hook-check: ignore
        ["settings_ptbr"] = "Português (Brasil)", // hook-check: ignore
        ["settings_ptbr_lower"] = "português (Brasil)", // hook-check: ignore
        ["startup_language_confirm"] = "是否继续使用{0}？", // hook-check: ignore
        ["startup_language_title"] = "选择你的语言", // hook-check: ignore
        ["startup_select_language"] = "选择语言", // hook-check: ignore
    };
}
