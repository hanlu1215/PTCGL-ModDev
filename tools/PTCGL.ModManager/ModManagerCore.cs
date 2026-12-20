using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace Ptcgl.ModManager
{
    public sealed class ManagerStatus
    {
        public string GameDir;
        public bool GameFound;
        public bool GameRunning;
        public bool BepInExInstalled;
        public bool InjectionEnabled;
        public bool InjectionDisabled;
        public bool PluginInstalled;
        public bool DisabledMarker;
        public bool UiEnabled;
        public bool CardEnabled;
        public bool BridgeInstalled;
        public bool PayloadAvailable;
        public bool PrivatePayloadAvailable;
        public string ProxyUrl;
        public string NoProxy;
        public string ServerUrl;
        public string ActiveServerUrl;
        public string CardImageSource;
        public string ActiveCardImageManifestUrl;
        public string TranslationVersion;
        public string StateText;
        public string CertPath;
        public bool CertFileExists;
        public bool CertInstalled;
        public string CertSubject;
        public string CertThumbprint;
    }

    /// <summary>
    /// Core install / switch / uninstall operations for the portable PTCGL client manager.
    /// Two mutually exclusive modes share one BepInEx runtime:
    ///   1) Localization + proxy (official servers);
    ///   2) Localization + self-hosted private server (LAN Bridge).
    /// Everything lives in the game's own BepInEx folders and in settings.ini next to the
    /// manager executable. Original game files are never modified.
    /// </summary>
    public sealed class ModManagerCore
    {
        public const string ClientVersion = "0.5.0";
        public const string GameProcessName = "Pokemon TCG Live";
        public const string PluginFolderName = "PTCGL.ChineseMod";
        public const string BridgeFolderName = "LanBridge";
        public const string BepInExMarkerName = ".installed-by-ptcgl-zh-mod";
        public const string ZhConfigFileName = "ptcgl.zh-cn.mod.cfg";
        public const string LanConfigFileName = "ptcgl.lan.bridge.cfg";
        public const string DisabledFileName = "disabled";
        public const string EnabledLoaderName = "winhttp.dll";
        public const string DisabledLoaderName = "winhttp.dll.disabled";

        public const string DefaultProxyUrl = "http://127.0.0.1:7890";
        public const string DefaultNoProxy = "cdn.studio-prod.pokemon.com";
        public const string DefaultServerUrl = "https://172.25.5.156:19240/services.json";
        public const string LegacyDefaultServerUrl = "http://127.0.0.1:18080/services.json";
        public const string CardImageSourceOffline = "offline";
        public const string CardImageSourceOnline = "online";
        public const string DefaultOnlineCardImageManifestUrl = "https://p-locale.mivm.cn/windows/manifest.json";
        public const string OfflineCardImageManifestPath = "/cdn/ptcgl-locale/windows/manifest.json";
        private const string CardImagesSectionHeader =
            "## Settings file for plugin PTCGL Simplified Chinese Mod\r\n" +
            "## Plugin GUID: ptcgl.zh-cn.mod\r\n\r\n";

        private const string DefaultZhConfig =
            "[General]\r\n" +
            "EnableUiLocalization = true\r\n" +
            "EnableCardLocalization = true\r\n" +
            "\r\n" +
            "[CardImages]\r\n" +
            "EnableCardImageLocalization = true\r\n" +
            "CardImageManifestUrl = " + DefaultOnlineCardImageManifestUrl + "\r\n";

        public string RepoRoot { get; private set; }

        /// <summary>
        /// Portable release layout: payload lives next to the exe, and settings.ini /
        /// backups are kept in the same folder so the whole client is green.
        /// Development checkout layout: build\out\PTCGL.ClientManager.exe.
        /// </summary>
        public bool IsPortable
        {
            get
            {
                var payload = Path.Combine(RepoRoot, "payload");
                return Directory.Exists(Path.Combine(payload, "plugins"))
                    || Directory.Exists(Path.Combine(payload, "plugin"))
                    || Directory.Exists(Path.Combine(payload, "bepinex"));
            }
        }

        public string DataRoot
        {
            get
            {
                if (IsPortable) return RepoRoot;
                return Path.Combine(RepoRoot, "build", "manager");
            }
        }

        public string SettingsFile { get { return Path.Combine(DataRoot, "settings.ini"); } }

        public string PayloadDir
        {
            get
            {
                var p = Path.Combine(RepoRoot, "payload");
                return Directory.Exists(p) ? p : null;
            }
        }

        public string PluginSource
        {
            get
            {
                var payload = PayloadDir;
                if (payload != null)
                {
                    var a = Path.Combine(payload, "plugins", PluginFolderName);
                    if (Directory.Exists(a)) return a;
                    var b = Path.Combine(payload, "plugin");
                    if (Directory.Exists(b)) return b;
                }
                return Path.Combine(RepoRoot, "build", "out", "plugins", PluginFolderName);
            }
        }

        public string BridgeSource
        {
            get
            {
                var payload = PayloadDir;
                if (payload != null)
                {
                    var a = Path.Combine(payload, "plugins", BridgeFolderName);
                    if (Directory.Exists(a)) return a;
                }
                return Path.Combine(RepoRoot, "build", "lanbridge");
            }
        }

        /// <summary>
        /// Resolves a LanBridge component file. Portable builds use payload\plugins\LanBridge;
        /// development checkouts (running the exe from the repository root) fall back to the
        /// build outputs produced by build-lanbridge.ps1 and the extracted Quaxly runtime.
        /// </summary>
        private string ResolveBridgeFile(string fileName)
        {
            var payload = PayloadDir;
            if (payload != null)
            {
                return Path.Combine(payload, "plugins", BridgeFolderName, fileName);
            }
            if (string.Equals(fileName, "PTCGL.LanBridge.dll", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(RepoRoot, "build", "lanbridge", fileName);
            }
            if (string.Equals(fileName, "Quaxly.PartyConnector.Core.dll", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(RepoRoot, "build", "quaxly_asar", "resource", "Quaxly.DesktopHost", "plugins", fileName);
            }
            if (string.Equals(fileName, "Quaxly.PatchRuntime.dll", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(RepoRoot, "build", "quaxly_asar", "resource", "Quaxly.DesktopHost", fileName);
            }
            return Path.Combine(BridgeSource, fileName);
        }

        public string BepInExSource
        {
            get
            {
                var payload = PayloadDir;
                if (payload != null)
                {
                    var a = Path.Combine(payload, "bepinex");
                    if (Directory.Exists(a)) return a;
                }
                return Path.Combine(RepoRoot, ".tools", "bepinex", "unpacked");
            }
        }

        public string DefaultCertPath
        {
            get
            {
                var payload = PayloadDir;
                if (payload != null)
                {
                    var p = Path.Combine(payload, "certs", "lan-cert.cer");
                    if (File.Exists(p)) return p;
                }
                var dev = Path.Combine(RepoRoot, "dist", "ptcgl-lan-https", "lan-cert.cer");
                if (File.Exists(dev)) return dev;
                var dev2 = Path.Combine(RepoRoot, "build", "client-certs", "lan-cert.cer");
                if (File.Exists(dev2)) return dev2;
                return "";
            }
        }

        public string ProxyUrl = "";
        public string NoProxy = "";
        public string ServerUrl = "";
        public string GameDirOverride = "";
        public string CertPath = "";
        public string CertThumbprint = "";
        public string CardImageSource = CardImageSourceOffline;

        public ModManagerCore(string repoRoot)
        {
            RepoRoot = string.IsNullOrWhiteSpace(repoRoot) ? AppDomain.CurrentDomain.BaseDirectory : repoRoot;
            var hadSettings = File.Exists(SettingsFile);
            if (hadSettings)
            {
                LoadSettings();
            }
            else
            {
                // First run: built-in defaults, inheriting non-empty values from an existing
                // plugin configuration so existing users keep their settings.
                ProxyUrl = DefaultProxyUrl;
                NoProxy = DefaultNoProxy;
                ServerUrl = DefaultServerUrl;
                CardImageSource = CardImageSourceOffline;
                var gameDir = FindGameDir();
                if (gameDir != null)
                {
                    var cfg = ReadConfig(gameDir);
                    string v;
                    if (TryGetIni(cfg, "Network", "ProxyUrl", out v) && !string.IsNullOrWhiteSpace(v)) ProxyUrl = v.Trim();
                    if (TryGetIni(cfg, "Network", "NoProxy", out v) && !string.IsNullOrWhiteSpace(v)) NoProxy = v.Trim();
                    if (TryGetIni(cfg, "CardImages", "CardImageManifestUrl", out v) && !string.IsNullOrWhiteSpace(v))
                    {
                        CardImageSource = InferCardImageSource(v, CardImageSourceOffline);
                    }
                    var active = ReadIniValue(ConfigPath(gameDir), "Lan", "ServicesUrl");
                    if (!string.IsNullOrWhiteSpace(active)) ServerUrl = active.Trim();
                }
                SaveSettings();
            }
            if (ProxyUrl == null) ProxyUrl = "";
            if (NoProxy == null) NoProxy = "";
            if (ServerUrl == null) ServerUrl = "";
            if (GameDirOverride == null) GameDirOverride = "";
            if (CertPath == null) CertPath = "";
            if (CertThumbprint == null) CertThumbprint = "";
            if (string.IsNullOrWhiteSpace(ServerUrl)) ServerUrl = DefaultServerUrl;
            if (!IsValidCardImageSource(CardImageSource))
            {
                var gameDir = FindGameDir();
                string currentManifest = null;
                if (gameDir != null)
                {
                    var cfg = ReadConfig(gameDir);
                    TryGetIni(cfg, "CardImages", "CardImageManifestUrl", out currentManifest);
                }
                CardImageSource = InferCardImageSource(currentManifest, CardImageSourceOffline);
                SaveSettings();
            }
            else
            {
                CardImageSource = NormalizeCardImageSource(CardImageSource);
            }
            // Migrate the old built-in default saved by earlier client builds.
            if (string.Equals(ServerUrl, LegacyDefaultServerUrl, StringComparison.OrdinalIgnoreCase))
            {
                ServerUrl = DefaultServerUrl;
                SaveSettings();
            }
        }

        public static bool IsOfflineCardImageManifestUrl(string url)
        {
            return !string.IsNullOrWhiteSpace(url) &&
                   url.IndexOf(OfflineCardImageManifestPath, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string InferCardImageSource(string manifestUrl, string fallback)
        {
            if (string.IsNullOrWhiteSpace(manifestUrl)) return fallback;
            return IsOfflineCardImageManifestUrl(manifestUrl) ? CardImageSourceOffline : CardImageSourceOnline;
        }

        public static bool IsValidCardImageSource(string source)
        {
            return string.Equals(source, CardImageSourceOffline, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(source, CardImageSourceOnline, StringComparison.OrdinalIgnoreCase);
        }

        public static string NormalizeCardImageSource(string input)
        {
            var s = (input ?? "").Trim().ToLowerInvariant();
            if (s == "offline" || s == "lan" || s == "local" || s == "局域网" || s == "离线") return CardImageSourceOffline;
            if (s == "online" || s == "internet" || s == "p-locale" || s == "互联网" || s == "在线") return CardImageSourceOnline;
            throw new InvalidOperationException("卡图资源模式只支持 offline（局域网离线镜像）或 online（p-locale 在线资源）。");
        }

        public static string GetOfflineCardImageManifestUrl(string serverUrl)
        {
            var url = NormalizeServerUrl(serverUrl);
            var baseUrl = url.Substring(0, url.Length - "/services.json".Length);
            string loopbackUrl;
            var gameBase = GameServicesUrlFor(baseUrl, out loopbackUrl);
            if (loopbackUrl != null) return loopbackUrl.TrimEnd('/') + OfflineCardImageManifestPath;
            return gameBase.TrimEnd('/') + OfflineCardImageManifestPath;
        }

        private string CardImageManifestUrlForSource()
        {
            return string.Equals(CardImageSource, CardImageSourceOffline, StringComparison.OrdinalIgnoreCase)
                ? GetOfflineCardImageManifestUrl(ServerUrl)
                : DefaultOnlineCardImageManifestUrl;
        }

        public static string FindRepoRootFrom(string exeDir)
        {
            var dir = exeDir;
            for (var i = 0; i < 4 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "payload", "plugins")) ||
                    Directory.Exists(Path.Combine(dir, "payload", "plugin")) ||
                    Directory.Exists(Path.Combine(dir, "payload", "bepinex")) ||
                    Directory.Exists(Path.Combine(dir, "build", "out", "plugins", PluginFolderName)) ||
                    Directory.Exists(Path.Combine(dir, "translations", "zh-CN")))
                {
                    return dir;
                }
                dir = Path.GetDirectoryName(dir);
            }
            return exeDir;
        }

        // ---------------- settings ----------------

        public void LoadSettings()
        {
            ProxyUrl = "";
            NoProxy = "";
            ServerUrl = "";
            GameDirOverride = "";
            CertPath = "";
            CertThumbprint = "";
            CardImageSource = "";
            try
            {
                if (!File.Exists(SettingsFile)) return;
                foreach (var line in File.ReadAllLines(SettingsFile, Encoding.UTF8))
                {
                    var idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    var k = line.Substring(0, idx).Trim();
                    var v = line.Substring(idx + 1).Trim();
                    if (string.Equals(k, "ProxyUrl", StringComparison.OrdinalIgnoreCase)) ProxyUrl = v;
                    else if (string.Equals(k, "NoProxy", StringComparison.OrdinalIgnoreCase)) NoProxy = v;
                    else if (string.Equals(k, "ServerUrl", StringComparison.OrdinalIgnoreCase)) ServerUrl = v;
                    else if (string.Equals(k, "GameDir", StringComparison.OrdinalIgnoreCase)) GameDirOverride = v;
                    else if (string.Equals(k, "CertPath", StringComparison.OrdinalIgnoreCase)) CertPath = v;
                    else if (string.Equals(k, "CertThumbprint", StringComparison.OrdinalIgnoreCase)) CertThumbprint = v;
                    else if (string.Equals(k, "CardImageSource", StringComparison.OrdinalIgnoreCase)) CardImageSource = v;
                }
            }
            catch { }
        }

        public void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(DataRoot);
                var sb = new StringBuilder();
                sb.AppendLine("ProxyUrl=" + (ProxyUrl ?? ""));
                sb.AppendLine("NoProxy=" + (NoProxy ?? ""));
                sb.AppendLine("ServerUrl=" + (ServerUrl ?? ""));
                sb.AppendLine("GameDir=" + (GameDirOverride ?? ""));
                sb.AppendLine("CertPath=" + (CertPath ?? ""));
                sb.AppendLine("CertThumbprint=" + (CertThumbprint ?? ""));
                sb.AppendLine("CardImageSource=" + (CardImageSource ?? ""));
                File.WriteAllText(SettingsFile, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        public void SetGameDirOverride(string dir)
        {
            dir = (dir ?? "").Trim();
            if (!string.IsNullOrEmpty(dir) && !IsGameDir(dir))
            {
                throw new InvalidOperationException("所选目录不是 Pokemon TCG Live 游戏目录（需要包含 Pokemon TCG Live.exe 和 Pokemon TCG Live_Data\\Managed）。");
            }
            GameDirOverride = dir;
            SaveSettings();
        }

        // ---------------- discovery ----------------

        public string FindGameDir()
        {
            if (!string.IsNullOrWhiteSpace(GameDirOverride) && IsGameDir(GameDirOverride.Trim()))
            {
                return GameDirOverride.Trim();
            }

            try
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var publisher = Directory.GetDirectories(home, "The Pok*mon Company International").FirstOrDefault();
                if (publisher != null)
                {
                    var game = Directory.GetDirectories(publisher, "Pok*mon Trading Card Game Live").FirstOrDefault();
                    if (game != null && IsGameDir(game)) return game;
                }
            }
            catch { }
            return null;
        }

        public static bool IsGameDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            try
            {
                return File.Exists(Path.Combine(dir, "Pokemon TCG Live.exe")) &&
                       Directory.Exists(Path.Combine(dir, "Pokemon TCG Live_Data", "Managed"));
            }
            catch { return false; }
        }

        public static bool IsGameRunning()
        {
            try { return Process.GetProcessesByName(GameProcessName).Length > 0; }
            catch { return false; }
        }

        private string RequireGameDir()
        {
            var dir = FindGameDir();
            if (dir == null)
            {
                throw new InvalidOperationException("未找到 Pokemon TCG Live 游戏目录。请点击“选择目录”手动指定包含 Pokemon TCG Live.exe 的目录。");
            }
            return dir;
        }

        private void RequireNotRunning()
        {
            if (IsGameRunning())
            {
                throw new InvalidOperationException("检测到 Pokemon TCG Live 正在运行，请先完全关闭游戏后再操作。");
            }
        }

        // ---------------- config (ini) ----------------

        public static string PluginDir(string gameDir)
        {
            return Path.Combine(gameDir, "BepInEx", "plugins", PluginFolderName);
        }

        public static string BridgeDir(string gameDir)
        {
            return Path.Combine(gameDir, "BepInEx", "plugins", BridgeFolderName);
        }

        public static string ConfigPath(string gameDir)
        {
            return Path.Combine(gameDir, "BepInEx", "config", ZhConfigFileName);
        }

        public static string LanConfigPath(string gameDir)
        {
            return Path.Combine(gameDir, "BepInEx", "config", LanConfigFileName);
        }

        public static Dictionary<string, Dictionary<string, string>> ReadIniFile(string path)
        {
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return result;
            string section = "";
            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }
                var idx = line.IndexOf('=');
                if (idx <= 0) continue;
                var key = line.Substring(0, idx).Trim();
                var val = line.Substring(idx + 1).Trim();
                Dictionary<string, string> sec;
                if (!result.TryGetValue(section, out sec))
                {
                    sec = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    result[section] = sec;
                }
                sec[key] = val;
            }
            return result;
        }

        public static Dictionary<string, Dictionary<string, string>> ReadConfig(string gameDir)
        {
            return ReadIniFile(ConfigPath(gameDir));
        }

        public static string ReadIniValue(string file, string section, string key)
        {
            try
            {
                var cfg = ReadIniFile(file);
                string v;
                if (TryGetIni(cfg, section, key, out v)) return v ?? "";
            }
            catch { }
            return "";
        }

        private static bool TryGetIni(Dictionary<string, Dictionary<string, string>> cfg, string section, string key, out string value)
        {
            value = null;
            Dictionary<string, string> sec;
            if (cfg.TryGetValue(section, out sec) && sec.TryGetValue(key, out value))
            {
                return true;
            }
            value = null;
            return false;
        }

        private static void SetIni(Dictionary<string, Dictionary<string, string>> cfg, string section, string key, string value)
        {
            Dictionary<string, string> sec;
            if (!cfg.TryGetValue(section, out sec))
            {
                sec = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                cfg[section] = sec;
            }
            sec[key] = value;
        }

        private static void WriteIniFile(string path, Dictionary<string, Dictionary<string, string>> cfg, string header, string[] preferredSections)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(header)) sb.Append(header);
            var sections = new List<string>();
            if (preferredSections != null) sections.AddRange(preferredSections);
            foreach (var s in cfg.Keys)
            {
                if (!sections.Contains(s, StringComparer.OrdinalIgnoreCase)) sections.Add(s);
            }
            foreach (var s in sections)
            {
                Dictionary<string, string> sec;
                if (!cfg.TryGetValue(s, out sec)) continue;
                sb.AppendLine("[" + s + "]");
                foreach (var kv in sec) sb.AppendLine(kv.Key + " = " + kv.Value);
                sb.AppendLine();
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public void WriteConfig(string gameDir, bool uiEnabled, bool cardEnabled, string proxyUrl, string noProxy)
        {
            WriteConfig(gameDir, uiEnabled, cardEnabled, proxyUrl, noProxy, null);
        }

        public void WriteConfig(string gameDir, bool uiEnabled, bool cardEnabled, string proxyUrl, string noProxy, string cardImageManifestUrl)
        {
            var path = ConfigPath(gameDir);
            var cfg = ReadConfig(gameDir);
            if (!cfg.ContainsKey("CardImages"))
            {
                SetIni(cfg, "CardImages", "EnableCardImageLocalization", "true");
                SetIni(cfg, "CardImages", "CardImageManifestUrl",
                    string.IsNullOrWhiteSpace(cardImageManifestUrl) ? DefaultOnlineCardImageManifestUrl : cardImageManifestUrl);
            }
            else if (!string.IsNullOrWhiteSpace(cardImageManifestUrl))
            {
                SetIni(cfg, "CardImages", "EnableCardImageLocalization", "true");
                SetIni(cfg, "CardImages", "CardImageManifestUrl", cardImageManifestUrl);
            }
            SetIni(cfg, "General", "EnableUiLocalization", uiEnabled ? "true" : "false");
            SetIni(cfg, "General", "EnableCardLocalization", cardEnabled ? "true" : "false");
            if (!cfg.ContainsKey("Diagnostics")) cfg["Diagnostics"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!cfg["Diagnostics"].ContainsKey("LogUntranslatedText")) cfg["Diagnostics"]["LogUntranslatedText"] = "true";
            SetIni(cfg, "Network", "ProxyUrl", proxyUrl ?? "");
            SetIni(cfg, "Network", "NoProxy", noProxy ?? "");

            WriteIniFile(path, cfg, CardImagesSectionHeader, new[] { "Diagnostics", "General", "Network", "CardImages" });
        }

        private void WriteCardImagesConfig(string gameDir, bool offline)
        {
            var path = ConfigPath(gameDir);
            var cfg = ReadConfig(gameDir);
            SetIni(cfg, "CardImages", "EnableCardImageLocalization", "true");
            SetIni(cfg, "CardImages", "CardImageManifestUrl",
                offline ? GetOfflineCardImageManifestUrl(ServerUrl) : DefaultOnlineCardImageManifestUrl);
            WriteIniFile(path, cfg, CardImagesSectionHeader, new[] { "Diagnostics", "General", "Network", "CardImages" });
        }

        private static void WriteLanConfig(string gameDir, string serverUrl, string partyId)
        {
            var path = LanConfigPath(gameDir);
            var cfg = ReadIniFile(path);
            SetIni(cfg, "Lan", "ServicesUrl", serverUrl);
            SetIni(cfg, "Lan", "PartyId", string.IsNullOrWhiteSpace(partyId) ? "lan" : partyId.Trim());
            if (!cfg["Lan"].ContainsKey("GameVersion")) SetIni(cfg, "Lan", "GameVersion", "");
            const string header =
                "## Settings file for plugin PTCGL LAN Bridge\r\n" +
                "## Plugin GUID: ptcgl.lan.bridge\r\n\r\n";
            WriteIniFile(path, cfg, header, new[] { "Lan" });
        }

        // ---------------- status ----------------

        public ManagerStatus GetStatus()
        {
            var st = new ManagerStatus();
            st.GameDir = FindGameDir();
            st.GameFound = st.GameDir != null;
            st.GameRunning = IsGameRunning();
            st.ProxyUrl = ProxyUrl ?? "";
            st.NoProxy = NoProxy ?? "";
            st.ServerUrl = string.IsNullOrWhiteSpace(ServerUrl) ? DefaultServerUrl : ServerUrl;
            FillCertStatus(st, ResolveCertPath(), CertThumbprint);
            st.PayloadAvailable = File.Exists(Path.Combine(PluginSource, "PTCGL.Plugin.dll")) &&
                                  File.Exists(Path.Combine(BepInExSource, "winhttp.dll"));
            st.PrivatePayloadAvailable = st.PayloadAvailable &&
                                         File.Exists(ResolveBridgeFile("PTCGL.LanBridge.dll")) &&
                                         File.Exists(ResolveBridgeFile("Quaxly.PartyConnector.Core.dll")) &&
                                         File.Exists(ResolveBridgeFile("Quaxly.PatchRuntime.dll"));
            if (!st.GameFound)
            {
                st.StateText = "未找到游戏目录";
                return st;
            }

            st.InjectionEnabled = File.Exists(Path.Combine(st.GameDir, EnabledLoaderName));
            st.InjectionDisabled = File.Exists(Path.Combine(st.GameDir, DisabledLoaderName));
            st.BepInExInstalled = File.Exists(Path.Combine(st.GameDir, "BepInEx", "core", "BepInEx.dll")) ||
                                  st.InjectionEnabled || st.InjectionDisabled;
            st.PluginInstalled = File.Exists(Path.Combine(PluginDir(st.GameDir), "PTCGL.Plugin.dll"));
            st.DisabledMarker = File.Exists(Path.Combine(PluginDir(st.GameDir), DisabledFileName));
            st.BridgeInstalled = File.Exists(Path.Combine(BridgeDir(st.GameDir), "PTCGL.LanBridge.dll"));

            var cfg = ReadConfig(st.GameDir);
            string v;
            st.UiEnabled = !TryGetIni(cfg, "General", "EnableUiLocalization", out v) || !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);
            st.CardEnabled = !TryGetIni(cfg, "General", "EnableCardLocalization", out v) || !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);
            st.ActiveServerUrl = ReadIniValue(LanConfigPath(st.GameDir), "Lan", "ServicesUrl");
            st.CardImageSource = CardImageSource;
            TryGetIni(cfg, "CardImages", "CardImageManifestUrl", out v);
            st.ActiveCardImageManifestUrl = v ?? "";

            var manifestPath = Path.Combine(PluginDir(st.GameDir), "translations", "zh-CN", "manifest.json");
            if (File.Exists(manifestPath))
            {
                try
                {
                    var text = File.ReadAllText(manifestPath);
                    var idx = text.IndexOf("\"generatedAt\"");
                    if (idx >= 0)
                    {
                        var q1 = text.IndexOf('"', idx + 13);
                        var q2 = q1 >= 0 ? text.IndexOf('"', q1 + 1) : -1;
                        if (q1 >= 0 && q2 > q1) st.TranslationVersion = text.Substring(q1 + 1, q2 - q1 - 1);
                    }
                }
                catch { }
            }

            if (st.InjectionDisabled)
            {
                st.StateText = "已临时停用 BepInEx（官方原版模式）";
            }
            else if (!st.InjectionEnabled)
            {
                st.StateText = (st.PluginInstalled || st.BridgeInstalled)
                    ? "组件已安装，但 BepInEx 注入未启用"
                    : "官方原版（未安装）";
            }
            else if (st.BridgeInstalled && st.PluginInstalled)
            {
                st.StateText = (st.DisabledMarker || !st.UiEnabled || !st.CardEnabled)
                    ? "私服模式（汉化已停用）"
                    : "汉化 + 自建私服";
            }
            else if (st.BridgeInstalled)
            {
                st.StateText = "私服模式（未安装汉化）";
            }
            else if (st.PluginInstalled)
            {
                st.StateText = (st.DisabledMarker || !st.UiEnabled || !st.CardEnabled)
                    ? "汉化 + 代理（汉化已停用）"
                    : "汉化 + 代理";
            }
            else
            {
                st.StateText = "BepInEx 已启用（未安装功能插件）";
            }
            return st;
        }

        // ---------------- URL helpers / LAN HTTP loopback forwarding ----------------

        private static bool IsLoopbackHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return false;
            host = host.Trim().Trim('[', ']');
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
            IPAddress ip;
            return IPAddress.TryParse(host, out ip) && IPAddress.IsLoopback(ip);
        }

        /// <summary>
        /// UnityWebRequest refuses plain HTTP for non-loopback hosts. For HTTP LAN
        /// servers the manager transparently writes a 127.0.0.1 services URL into the
        /// bridge config and ensures a Windows portproxy rule forwards it to the server.
        /// </summary>
        private static string GameServicesUrlFor(string serverUrl, out string loopbackUrl)
        {
            loopbackUrl = null;
            var uri = new Uri(serverUrl);
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                IsLoopbackHost(uri.Host))
            {
                return serverUrl;
            }
            var builder = new UriBuilder(uri) { Host = "127.0.0.1" };
            loopbackUrl = builder.Uri.AbsoluteUri;
            return loopbackUrl;
        }

        private static bool HasPortProxyRule(string remoteHost, int port)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "netsh",
                    Arguments = "interface portproxy show v4tov4",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return false;
                    var text = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(5000);
                    foreach (var raw in text.Split('\n'))
                    {
                        var m = Regex.Match(raw.Trim(), @"^(\S+)\s+(\d+)\s+(\S+)\s+(\d+)$");
                        if (!m.Success) continue;
                        if (m.Groups[1].Value == "127.0.0.1" &&
                            m.Groups[2].Value == port.ToString() &&
                            string.Equals(m.Groups[3].Value, remoteHost, StringComparison.OrdinalIgnoreCase) &&
                            m.Groups[4].Value == port.ToString())
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static void EnsureHttpLoopbackForward(string remoteHost, int port)
        {
            if (string.IsNullOrWhiteSpace(remoteHost)) throw new InvalidOperationException("远程服务器地址为空。");
            remoteHost = remoteHost.Trim().Trim('[', ']');
            if (port <= 0 || port > 65535) throw new InvalidOperationException("服务器端口无效：" + port);
            if (!Regex.IsMatch(remoteHost, @"^[A-Za-z0-9.\-]+$"))
            {
                throw new InvalidOperationException("HTTP 本机转发仅支持 IPv4 或普通主机名：" + remoteHost);
            }
            if (HasPortProxyRule(remoteHost, port)) return;

            var args = "/c netsh interface portproxy delete v4tov4 listenaddress=127.0.0.1 listenport=" + port +
                       " >nul 2>&1 & netsh interface portproxy add v4tov4 listenaddress=127.0.0.1 listenport=" + port +
                       " connectaddress=" + remoteHost + " connectport=" + port +
                       " >nul 2>&1 & sc start iphlpsvc >nul 2>&1 & exit /b 0";
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = args,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(30000);
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new InvalidOperationException("配置局域网 HTTP 本机转发需要管理员权限（UAC 授权被取消或失败）：" + ex.Message, ex);
            }
            if (!HasPortProxyRule(remoteHost, port))
            {
                throw new InvalidOperationException("本机 HTTP 转发配置未生效：127.0.0.1:" + port + " -> " + remoteHost + ":" + port +
                    "\r\n请确认已同意管理员授权，并检查 Windows 服务 iphlpsvc 是否正常。");
            }
        }

        private static string PrepareGameServicesUrl(string serverUrl, List<string> messages)
        {
            string loopbackUrl;
            var gameUrl = GameServicesUrlFor(serverUrl, out loopbackUrl);
            if (loopbackUrl != null)
            {
                var uri = new Uri(serverUrl);
                EnsureHttpLoopbackForward(uri.Host, uri.Port);
                messages.Add("已配置本机 HTTP 转发：127.0.0.1:" + uri.Port + " -> " + uri.Host + ":" + uri.Port);
                messages.Add("游戏实际使用：" + loopbackUrl);
            }
            return gameUrl;
        }

        // ---------------- HTTPS certificate (LocalMachine Root trust) ----------------

        public string ResolveCertPath()
        {
            if (!string.IsNullOrWhiteSpace(CertPath) && File.Exists(CertPath.Trim())) return CertPath.Trim();
            var def = DefaultCertPath;
            return string.IsNullOrWhiteSpace(def) ? (CertPath ?? "").Trim() : def;
        }

        public void SetCertPath(string path)
        {
            path = (path ?? "").Trim();
            if (path.Length > 0)
            {
                path = Path.GetFullPath(path);
                if (!File.Exists(path)) throw new InvalidOperationException("证书文件不存在：" + path);
            }
            CertPath = path;
            SaveSettings();
        }

        private static X509Certificate2 TryLoadCertificate(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            try { return new X509Certificate2(path); } catch { }
            try
            {
                var text = File.ReadAllText(path);
                const string begin = "-----BEGIN CERTIFICATE-----";
                const string end = "-----END CERTIFICATE-----";
                int a = text.IndexOf(begin, StringComparison.Ordinal);
                int b = a >= 0 ? text.IndexOf(end, a + begin.Length, StringComparison.Ordinal) : -1;
                if (a >= 0 && b > a)
                {
                    var b64 = text.Substring(a + begin.Length, b - a - begin.Length)
                        .Replace("\r", "").Replace("\n", "").Replace(" ", "");
                    return new X509Certificate2(Convert.FromBase64String(b64));
                }
            }
            catch { }
            return null;
        }

        private static bool IsThumbprintInstalledInRoot(string thumbprint)
        {
            if (string.IsNullOrWhiteSpace(thumbprint)) return false;
            try
            {
                using (var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine))
                {
                    store.Open(OpenFlags.ReadOnly);
                    foreach (var c in store.Certificates)
                    {
                        if (string.Equals(c.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static void FillCertStatus(ManagerStatus st, string certPath, string savedThumbprint)
        {
            st.CertPath = certPath ?? "";
            var cert = TryLoadCertificate(st.CertPath);
            if (cert != null)
            {
                st.CertFileExists = true;
                st.CertThumbprint = cert.Thumbprint;
                st.CertSubject = cert.Subject;
                st.CertInstalled = IsThumbprintInstalledInRoot(cert.Thumbprint);
            }
            else
            {
                st.CertThumbprint = savedThumbprint ?? "";
                st.CertInstalled = IsThumbprintInstalledInRoot(st.CertThumbprint);
            }
        }

        private static void RunElevatedCertUtil(string arguments, string action)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "certutil.exe",
                    Arguments = arguments,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null && !p.WaitForExit(30000))
                    {
                        throw new InvalidOperationException(action + "超时（30 秒）。");
                    }
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new InvalidOperationException(action + "需要管理员权限（UAC 授权被取消或失败）：" + ex.Message, ex);
            }
        }

        public string InstallCertificate()
        {
            return InstallCertificate(ResolveCertPath());
        }

        public string InstallCertificate(string certPath)
        {
            certPath = (certPath ?? "").Trim();
            if (string.IsNullOrWhiteSpace(certPath) && !string.IsNullOrWhiteSpace(CertPath)) certPath = CertPath.Trim();
            if (string.IsNullOrWhiteSpace(certPath)) certPath = ResolveCertPath();
            if (string.IsNullOrWhiteSpace(certPath) || !File.Exists(certPath))
            {
                throw new InvalidOperationException("未找到证书文件。请先点击“选择证书”选择 .cer / .crt / .pem 证书文件（客户端 payload\\certs\\lan-cert.cer）。");
            }
            certPath = Path.GetFullPath(certPath);
            var cert = TryLoadCertificate(certPath);
            if (cert == null) throw new InvalidOperationException("无法解析证书文件：" + certPath);

            CertPath = certPath;
            CertThumbprint = cert.Thumbprint;
            SaveSettings();

            if (IsThumbprintInstalledInRoot(cert.Thumbprint))
            {
                return "证书已在本机受信任的根证书颁发机构中，无需重复安装。\r\n指纹：" + cert.Thumbprint + "\r\n主题：" + cert.Subject;
            }

            var temp = Path.Combine(Path.GetTempPath(), "ptcgl-lan-cert-" + Guid.NewGuid().ToString("N") + ".cer");
            try
            {
                File.WriteAllBytes(temp, cert.Export(X509ContentType.Cert));
                RunElevatedCertUtil("-addstore -f Root \"" + temp + "\"", "安装证书");
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }

            if (!IsThumbprintInstalledInRoot(cert.Thumbprint))
            {
                throw new InvalidOperationException("证书安装后未在“受信任的根证书颁发机构”中找到，请检查 certutil 输出或重试。");
            }
            return "证书已安装到本机受信任的根证书颁发机构（LocalMachine\\Root）。\r\n指纹：" + cert.Thumbprint + "\r\n主题：" + cert.Subject + "\r\n重启游戏后生效。";
        }

        public string UninstallCertificate(string certPath = null)
        {
            var path = ResolveCertPath();
            if (!string.IsNullOrWhiteSpace(certPath) && File.Exists(certPath.Trim())) path = certPath.Trim();
            var cert = TryLoadCertificate(path);
            var thumbprint = cert != null ? cert.Thumbprint : (CertThumbprint ?? "").Trim();
            if (string.IsNullOrWhiteSpace(thumbprint))
            {
                throw new InvalidOperationException("未找到已选择的证书文件或已保存的证书指纹，无法卸载。");
            }
            if (!IsThumbprintInstalledInRoot(thumbprint))
            {
                return "该证书当前未安装在本机受信任的根证书颁发机构中。\r\n指纹：" + thumbprint;
            }
            RunElevatedCertUtil("-delstore Root " + thumbprint, "卸载证书");
            if (IsThumbprintInstalledInRoot(thumbprint))
            {
                throw new InvalidOperationException("证书卸载未生效，请重试或打开 certlm.msc 手动检查“受信任的根证书颁发机构”。");
            }
            return "证书已从本机受信任的根证书颁发机构卸载。\r\n指纹：" + thumbprint;
        }

        public static string NormalizeServerUrl(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                throw new InvalidOperationException("服务器地址不能为空。");
            }
            var url = input.Trim();
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("服务器地址必须以 http:// 或 https:// 开头。\r\n例如：http://192.168.100.107:19240/services.json");
            }
            url = url.TrimEnd('/');
            if (url.EndsWith("/login", StringComparison.OrdinalIgnoreCase))
            {
                url = url.Substring(0, url.Length - "/login".Length).TrimEnd('/');
            }
            if (!url.EndsWith("/services.json", StringComparison.OrdinalIgnoreCase))
            {
                url += "/services.json";
            }
            Uri parsed;
            if (!Uri.TryCreate(url, UriKind.Absolute, out parsed))
            {
                throw new InvalidOperationException("服务器地址格式无效：" + input);
            }
            if (!string.Equals(parsed.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(parsed.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("服务器地址只支持 http:// 或 https://。");
            }
            return url;
        }

        public static string GetLoginUrl(string servicesUrl)
        {
            var url = NormalizeServerUrl(servicesUrl);
            return url.Substring(0, url.Length - "/services.json".Length) + "/login";
        }

        public string TestServerConnection(string input)
        {
            var url = NormalizeServerUrl(input);
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 4000;
                req.ReadWriteTimeout = 4000;
                req.UserAgent = "PTCGL-ClientManager/" + ClientVersion;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    return "连接成功：HTTP " + (int)resp.StatusCode + "\r\n" + url;
                }
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp != null)
                {
                    return "服务器有响应，但返回 HTTP " + (int)resp.StatusCode + "。\r\n" + url;
                }
                return "连接失败：" + ex.Message + "\r\n" + url;
            }
            catch (Exception ex)
            {
                return "连接失败：" + ex.Message + "\r\n" + url;
            }
        }

        // ---------------- filesystem helpers ----------------

        private static bool FilesEqual(string a, string b)
        {
            var fa = new FileInfo(a);
            var fb = new FileInfo(b);
            if (fa.Length != fb.Length) return false;
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var sa = File.OpenRead(a))
            using (var sb = File.OpenRead(b))
            {
                var ha = sha.ComputeHash(sa);
                var hb = sha.ComputeHash(sb);
                for (var i = 0; i < ha.Length; i++)
                {
                    if (ha[i] != hb[i]) return false;
                }
                return true;
            }
        }

        public static void CopyDirectory(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                var rel = dir.Substring(source.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                Directory.CreateDirectory(Path.Combine(target, rel));
            }
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var rel = file.Substring(source.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var dst = Path.Combine(target, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(file, dst, true);
            }
        }

        private static void DeleteDirectoryForce(string path)
        {
            if (!Directory.Exists(path)) return;
            foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
            }
            foreach (var dir in Directory.GetDirectories(path, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(dir, FileAttributes.Normal); } catch { }
            }
            Directory.Delete(path, true);
        }

        private void EnsureBepInEx(string gameDir, List<string> messages)
        {
            var core = Path.Combine(gameDir, "BepInEx", "core", "BepInEx.dll");
            if (!File.Exists(core))
            {
                var src = BepInExSource;
                if (!File.Exists(Path.Combine(src, "winhttp.dll")))
                {
                    throw new InvalidOperationException("未找到 BepInEx 5.4.23.6 安装文件（payload\\bepinex 或 .tools\\bepinex\\unpacked）。请确认客户端压缩包完整解压。");
                }
                foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    var rel = file.Substring(src.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (string.Equals(rel, "changelog.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    var dst = Path.Combine(gameDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(file, dst, true);
                }
                var marker = Path.Combine(gameDir, "BepInEx", BepInExMarkerName);
                Directory.CreateDirectory(Path.GetDirectoryName(marker));
                if (!File.Exists(marker))
                {
                    File.WriteAllText(marker,
                        "installedBy=PTCGL.ClientManager\r\ninstalledAt=" + DateTime.UtcNow.ToString("o") + "\r\nbepinex=5.4.23.6\r\n",
                        new UTF8Encoding(false));
                }
                messages.Add("已安装 BepInEx 运行时。");
            }

            // Make sure injection is enabled (rename a disabled loader back, or restore
            // missing loader files from the payload).
            var loader = Path.Combine(gameDir, EnabledLoaderName);
            var disabled = Path.Combine(gameDir, DisabledLoaderName);
            if (!File.Exists(loader) && File.Exists(disabled))
            {
                File.Move(disabled, loader);
            }
            else if (!File.Exists(loader))
            {
                foreach (var name in new[] { EnabledLoaderName, "doorstop_config.ini", ".doorstop_version" })
                {
                    var s = Path.Combine(BepInExSource, name);
                    if (File.Exists(s)) File.Copy(s, Path.Combine(gameDir, name), true);
                }
            }
            if (File.Exists(disabled)) File.Delete(disabled);
        }

        private void CopyPluginFresh(string gameDir, List<string> messages)
        {
            var source = PluginSource;
            if (!File.Exists(Path.Combine(source, "PTCGL.Plugin.dll")))
            {
                throw new InvalidOperationException("未找到汉化插件安装文件（payload\\plugins\\PTCGL.ChineseMod 或 payload\\plugin）。请确认客户端压缩包完整解压。");
            }
            var pluginDir = PluginDir(gameDir);

            // Keep the downloaded Chinese card-image cache across plugin updates.
            string cacheBackup = null;
            var cacheDir = Path.Combine(pluginDir, "cards-cache");
            if (Directory.Exists(cacheDir))
            {
                try
                {
                    cacheBackup = pluginDir + ".cards-cache.tmp";
                    if (Directory.Exists(cacheBackup)) Directory.Delete(cacheBackup, true);
                    Directory.Move(cacheDir, cacheBackup);
                }
                catch { cacheBackup = null; }
            }

            if (Directory.Exists(pluginDir))
            {
                try
                {
                    var backupRoot = Path.Combine(DataRoot, "backups", "manager-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                    Directory.CreateDirectory(backupRoot);
                    CopyDirectory(pluginDir, Path.Combine(backupRoot, PluginFolderName));
                }
                catch { }
                DeleteDirectoryForce(pluginDir);
            }
            CopyDirectory(source, pluginDir);
            messages.Add("已安装汉化插件。");

            if (cacheBackup != null)
            {
                try
                {
                    if (!Directory.Exists(cacheDir)) Directory.Move(cacheBackup, cacheDir);
                }
                catch { }
            }
        }

        private void EnsurePlugin(string gameDir, List<string> messages)
        {
            var installed = Path.Combine(PluginDir(gameDir), "PTCGL.Plugin.dll");
            var source = Path.Combine(PluginSource, "PTCGL.Plugin.dll");
            if (!File.Exists(source))
            {
                throw new InvalidOperationException("未找到汉化插件安装文件（payload\\plugins\\PTCGL.ChineseMod 或 payload\\plugin）。请确认客户端压缩包完整解压。");
            }
            if (!File.Exists(installed))
            {
                CopyPluginFresh(gameDir, messages);
                return;
            }
            try
            {
                if (!FilesEqual(installed, source))
                {
                    CopyPluginFresh(gameDir, messages);
                }
                else
                {
                    messages.Add("汉化插件已是最新版本。");
                }
            }
            catch
            {
                CopyPluginFresh(gameDir, messages);
            }
        }

        private void CopyBridgeFresh(string gameDir, List<string> messages)
        {
            var files = new[] { "PTCGL.LanBridge.dll", "Quaxly.PartyConnector.Core.dll", "Quaxly.PatchRuntime.dll" };
            foreach (var name in files)
            {
                if (!File.Exists(ResolveBridgeFile(name)))
                {
                    throw new InvalidOperationException("未找到完整的私服桥接组件（需要 PTCGL.LanBridge.dll、Quaxly.PartyConnector.Core.dll、Quaxly.PatchRuntime.dll）。请使用完整客户端压缩包，或先运行 ptcgl-lan-server\\client\\build-lanbridge.ps1。");
                }
            }
            var dst = BridgeDir(gameDir);
            if (Directory.Exists(dst)) DeleteDirectoryForce(dst);
            Directory.CreateDirectory(dst);
            foreach (var name in files)
            {
                File.Copy(ResolveBridgeFile(name), Path.Combine(dst, name), true);
            }
            messages.Add("已安装私服桥接组件。");
        }

        private static bool HasOtherPluginDlls(string pluginsDir)
        {
            try
            {
                return Directory.Exists(pluginsDir) &&
                       Directory.GetFiles(pluginsDir, "*.dll", SearchOption.AllDirectories).Length > 0;
            }
            catch { return true; }
        }

        private bool TryRemoveManagedBepInEx(string gameDir, List<string> messages)
        {
            var marker = Path.Combine(gameDir, "BepInEx", BepInExMarkerName);
            if (!File.Exists(marker))
            {
                if (Directory.Exists(Path.Combine(gameDir, "BepInEx")))
                {
                    messages.Add("BepInEx 不是由本管理器安装（缺少安装标记），已保留 BepInEx 运行时。");
                }
                return false;
            }
            if (HasOtherPluginDlls(Path.Combine(gameDir, "BepInEx", "plugins")))
            {
                messages.Add("检测到其他 BepInEx 插件，已保留 BepInEx 运行时。");
                return false;
            }

            var removed = new List<string>();
            foreach (var name in new[] { EnabledLoaderName, DisabledLoaderName, "doorstop_config.ini", ".doorstop_version" })
            {
                var p = Path.Combine(gameDir, name);
                if (File.Exists(p))
                {
                    File.Delete(p);
                    removed.Add(name);
                }
            }
            var bepDir = Path.Combine(gameDir, "BepInEx");
            if (Directory.Exists(bepDir))
            {
                DeleteDirectoryForce(bepDir);
                removed.Add("BepInEx\\");
            }
            try
            {
                foreach (var log in Directory.GetFiles(gameDir, "preloader_*.log", SearchOption.TopDirectoryOnly))
                {
                    File.Delete(log);
                    removed.Add(Path.GetFileName(log));
                }
            }
            catch { }
            if (removed.Count > 0)
            {
                messages.Add("已移除由本管理器安装的 BepInEx 运行时（" + string.Join(", ", removed.ToArray()) + "）。");
            }
            return true;
        }

        private static void RemoveOurPluginDirs(string gameDir, bool removeLocalization, bool removeBridge, List<string> messages)
        {
            if (removeBridge)
            {
                var bridgeDir = BridgeDir(gameDir);
                if (Directory.Exists(bridgeDir))
                {
                    DeleteDirectoryForce(bridgeDir);
                    messages.Add("已移除私服桥接组件。");
                }
                var lanCfg = LanConfigPath(gameDir);
                if (File.Exists(lanCfg))
                {
                    try { File.Delete(lanCfg); } catch { }
                }
            }
            if (removeLocalization)
            {
                var pluginDir = PluginDir(gameDir);
                if (Directory.Exists(pluginDir))
                {
                    DeleteDirectoryForce(pluginDir);
                    messages.Add("已移除汉化插件。");
                }
                var zhCfg = ConfigPath(gameDir);
                if (File.Exists(zhCfg))
                {
                    try { File.Delete(zhCfg); } catch { }
                }
            }
        }

        // ---------------- operations: mode 1 (localization + proxy) ----------------

        public string InstallLocalizationProxy()
        {
            return InstallLocalizationProxy(ProxyUrl, NoProxy);
        }

        public string InstallLocalizationProxy(string proxyUrl, string noProxy)
        {
            RequireNotRunning();
            var gameDir = RequireGameDir();
            ProxyUrl = (proxyUrl ?? "").Trim();
            NoProxy = (noProxy ?? "").Trim();
            SaveSettings();

            var messages = new List<string>();
            EnsureBepInEx(gameDir, messages);
            EnsurePlugin(gameDir, messages);

            var disabledMarker = Path.Combine(PluginDir(gameDir), DisabledFileName);
            if (File.Exists(disabledMarker)) File.Delete(disabledMarker);

            // Mode 1 targets official servers through the optional proxy: remove the private
            // server bridge if it was installed previously.
            var bridgeDir = BridgeDir(gameDir);
            if (Directory.Exists(bridgeDir))
            {
                DeleteDirectoryForce(bridgeDir);
                messages.Add("已移除私服桥接组件（切换到汉化 + 代理模式）。");
            }
            var lanCfg = LanConfigPath(gameDir);
            if (File.Exists(lanCfg))
            {
                try { File.Delete(lanCfg); } catch { }
            }

            WriteConfig(gameDir, true, true, ProxyUrl, NoProxy, DefaultOnlineCardImageManifestUrl);
            messages.Add("已写入汉化与代理配置（卡图资源：在线 p-locale）。");
            messages.Add("服务器：官方服务器（通过游戏内代理设置）");
            messages.Add("游戏目录：" + gameDir);
            return string.Join("\r\n", messages.ToArray()) +
                   "\r\n\r\n安装完成。请直接启动 Pokemon TCG Live.exe（或点击管理器中的“启动游戏”）。";
        }

        public string UninstallLocalizationProxy()
        {
            RequireNotRunning();
            var gameDir = RequireGameDir();
            var messages = new List<string>();
            RemoveOurPluginDirs(gameDir, true, false, messages);
            if (!Directory.Exists(BridgeDir(gameDir)))
            {
                TryRemoveManagedBepInEx(gameDir, messages);
            }
            else
            {
                messages.Add("检测到私服桥接组件仍在，已保留 BepInEx 运行时。");
            }
            if (messages.Count == 0) messages.Add("未发现需要卸载的汉化 + 代理组件。");
            return string.Join("\r\n", messages.ToArray());
        }

        // ---------------- operations: mode 2 (localization + private server) ----------------

        public string InstallPrivateServer()
        {
            return InstallPrivateServer(ServerUrl, null);
        }

        public string InstallPrivateServer(string serverUrl)
        {
            return InstallPrivateServer(serverUrl, null);
        }

        public string InstallPrivateServer(string serverUrl, string cardImageSource)
        {
            RequireNotRunning();
            var gameDir = RequireGameDir();
            var url = NormalizeServerUrl(serverUrl);
            if (!string.IsNullOrWhiteSpace(cardImageSource))
            {
                CardImageSource = NormalizeCardImageSource(cardImageSource);
            }
            ServerUrl = url;
            SaveSettings();

            var messages = new List<string>();
            var gameUrl = PrepareGameServicesUrl(url, messages);
            EnsureBepInEx(gameDir, messages);
            EnsurePlugin(gameDir, messages);
            CopyBridgeFresh(gameDir, messages);

            var disabledMarker = Path.Combine(PluginDir(gameDir), DisabledFileName);
            if (File.Exists(disabledMarker)) File.Delete(disabledMarker);

            WriteZhConfigForPrivate(gameDir);
            WriteLanConfig(gameDir, gameUrl, "lan");

            messages.Add("服务器地址：" + url);
            if (gameUrl != url) messages.Add("游戏内地址：" + gameUrl + "（已自动转发到 " + new Uri(url).Host + "）");
            messages.Add(string.Equals(CardImageSource, CardImageSourceOffline, StringComparison.OrdinalIgnoreCase)
                ? "卡图资源：离线（局域网镜像 " + CardImageManifestUrlForSource() + "）"
                : "卡图资源：在线（" + DefaultOnlineCardImageManifestUrl + "）");
            messages.Add("游戏目录：" + gameDir);
            return string.Join("\r\n", messages.ToArray()) +
                   "\r\n\r\n安装完成。请先启动服务端（Docker），再启动 Pokemon TCG Live.exe（或点击“启动游戏”）。";
        }

        private void WriteZhConfigForPrivate(string gameDir)
        {
            // Mode 2 is localization + private server; the HTTP proxy is intentionally
            // disabled here so private LAN traffic is never sent through a local proxy.
            WriteConfig(gameDir, true, true, "", "", CardImageManifestUrlForSource());
        }

        public string UninstallPrivateServer()
        {
            RequireNotRunning();
            var gameDir = RequireGameDir();
            var messages = new List<string>();
            RemoveOurPluginDirs(gameDir, true, true, messages);
            TryRemoveManagedBepInEx(gameDir, messages);
            if (messages.Count == 0) messages.Add("未发现需要卸载的汉化 + 私服组件。");
            return string.Join("\r\n", messages.ToArray());
        }

        // ---------------- settings / maintenance ----------------

        public string SaveProxySettings(string proxyUrl, string noProxy)
        {
            ProxyUrl = (proxyUrl ?? "").Trim();
            NoProxy = (noProxy ?? "").Trim();
            SaveSettings();
            var gameDir = FindGameDir();
            if (gameDir != null && File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.dll")))
            {
                var cfg = ReadConfig(gameDir);
                string v;
                var ui = !TryGetIni(cfg, "General", "EnableUiLocalization", out v) || !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);
                var cards = !TryGetIni(cfg, "General", "EnableCardLocalization", out v) || !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);
                // Only update the config when the bridge is not the active mode; private
                // mode deliberately runs without a proxy.
                if (!File.Exists(Path.Combine(BridgeDir(gameDir), "PTCGL.LanBridge.dll")))
                {
                    WriteConfig(gameDir, ui, cards, ProxyUrl, NoProxy, DefaultOnlineCardImageManifestUrl);
                    return "代理设置已保存并写入 BepInEx 配置（重启游戏后生效）。";
                }
                return "代理设置已保存；当前为私服模式，代理将在切换到“汉化 + 代理”模式安装时写入。";
            }
            return "代理设置已保存（安装“汉化 + 代理”时会写入配置）。";
        }

        public string SaveServerUrl(string serverUrl)
        {
            var url = NormalizeServerUrl(serverUrl);
            ServerUrl = url;
            SaveSettings();
            var gameDir = FindGameDir();
            if (gameDir != null && Directory.Exists(Path.Combine(gameDir, "BepInEx")))
            {
                var messages = new List<string>();
                var gameUrl = PrepareGameServicesUrl(url, messages);
                var existingParty = ReadIniValue(LanConfigPath(gameDir), "Lan", "PartyId");
                WriteLanConfig(gameDir, gameUrl, string.IsNullOrWhiteSpace(existingParty) ? "lan" : existingParty.Trim());
                var imageNote = "";
                if (string.Equals(CardImageSource, CardImageSourceOffline, StringComparison.OrdinalIgnoreCase))
                {
                    WriteCardImagesConfig(gameDir, true);
                    imageNote = "\r\n卡图资源：离线（" + CardImageManifestUrlForSource() + "）";
                }
                var detail = messages.Count > 0 ? "\r\n" + string.Join("\r\n", messages.ToArray()) : "";
                return "服务器地址已保存：\r\n" + url + detail + imageNote + "\r\n已写入 BepInEx 配置，重启游戏后生效。";
            }
            return "服务器地址已保存：\r\n" + url + "\r\n安装“汉化 + 私服”时会写入 BepInEx 配置。";
        }

        public string SaveCardImageSource(bool offline)
        {
            return SaveCardImageSource(offline ? CardImageSourceOffline : CardImageSourceOnline);
        }

        public string SaveCardImageSource(string source)
        {
            var normalized = NormalizeCardImageSource(source);
            if (IsGameRunning())
            {
                throw new InvalidOperationException("游戏正在运行，请先关闭游戏再切换卡图资源模式。");
            }
            var offline = string.Equals(normalized, CardImageSourceOffline, StringComparison.OrdinalIgnoreCase);
            CardImageSource = normalized;
            SaveSettings();
            var manifestUrl = offline ? GetOfflineCardImageManifestUrl(ServerUrl) : DefaultOnlineCardImageManifestUrl;
            var gameDir = FindGameDir();
            var written = false;
            if (gameDir != null && (File.Exists(ConfigPath(gameDir)) || Directory.Exists(Path.Combine(gameDir, "BepInEx"))))
            {
                WriteCardImagesConfig(gameDir, offline);
                written = true;
            }
            var label = offline ? "离线（局域网镜像）" : "在线（互联网 p-locale）";
            return "卡图资源模式已切换为：" + label + "\r\n清单地址：" + manifestUrl +
                   (written ? "\r\n已写入 BepInEx 配置，重启游戏后生效。" : "\r\n已保存；安装“汉化 + 私服”时会写入配置。");
        }

        public string RestoreOfficialClean()
        {
            RequireNotRunning();
            var gameDir = RequireGameDir();
            var removed = new List<string>();
            foreach (var name in new[] { EnabledLoaderName, DisabledLoaderName, "doorstop_config.ini", ".doorstop_version" })
            {
                var p = Path.Combine(gameDir, name);
                if (File.Exists(p))
                {
                    File.Delete(p);
                    removed.Add(name);
                }
            }
            var bepDir = Path.Combine(gameDir, "BepInEx");
            if (Directory.Exists(bepDir))
            {
                DeleteDirectoryForce(bepDir);
                removed.Add("BepInEx\\");
            }
            try
            {
                foreach (var log in Directory.GetFiles(gameDir, "preloader_*.log", SearchOption.TopDirectoryOnly))
                {
                    File.Delete(log);
                    removed.Add(Path.GetFileName(log));
                }
            }
            catch { }

            if (removed.Count == 0)
            {
                return "没有发现私服 / 汉化 / BepInEx 文件，游戏已经是官方原版。";
            }
            return "已彻底恢复官方原版，删除：\r\n" + string.Join("\r\n", removed.ToArray());
        }

        public string LaunchGame()
        {
            var gameDir = RequireGameDir();
            RequireNotRunning();
            var exe = Path.Combine(gameDir, "Pokemon TCG Live.exe");
            if (!File.Exists(exe))
            {
                throw new InvalidOperationException("未找到游戏可执行文件：" + exe);
            }
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = gameDir,
                UseShellExecute = true
            });
            return "已启动游戏。";
        }
    }
}
