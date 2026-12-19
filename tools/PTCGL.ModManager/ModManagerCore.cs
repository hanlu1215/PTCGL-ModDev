using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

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
        public string TranslationVersion;
        public string StateText;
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
        public const string ClientVersion = "0.4.0";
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
        public const string DefaultServerUrl = "http://127.0.0.1:18080/services.json";

        private const string DefaultZhConfig =
            "[General]\r\n" +
            "EnableUiLocalization = true\r\n" +
            "EnableCardLocalization = true\r\n" +
            "\r\n" +
            "[CardImages]\r\n" +
            "EnableCardImageLocalization = true\r\n" +
            "CardImageManifestUrl = https://p-locale.mivm.cn/windows/manifest.json\r\n";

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
                return Path.Combine(RepoRoot, "build", "client-payload", "plugins", BridgeFolderName);
            }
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

        public string ProxyUrl = "";
        public string NoProxy = "";
        public string ServerUrl = "";
        public string GameDirOverride = "";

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
                var gameDir = FindGameDir();
                if (gameDir != null)
                {
                    var cfg = ReadConfig(gameDir);
                    string v;
                    if (TryGetIni(cfg, "Network", "ProxyUrl", out v) && !string.IsNullOrWhiteSpace(v)) ProxyUrl = v.Trim();
                    if (TryGetIni(cfg, "Network", "NoProxy", out v) && !string.IsNullOrWhiteSpace(v)) NoProxy = v.Trim();
                    var active = ReadIniValue(ConfigPath(gameDir), "Lan", "ServicesUrl");
                    if (!string.IsNullOrWhiteSpace(active)) ServerUrl = active.Trim();
                }
                SaveSettings();
            }
            if (ProxyUrl == null) ProxyUrl = "";
            if (NoProxy == null) NoProxy = "";
            if (ServerUrl == null) ServerUrl = "";
            if (GameDirOverride == null) GameDirOverride = "";
            if (string.IsNullOrWhiteSpace(ServerUrl)) ServerUrl = DefaultServerUrl;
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
            var path = ConfigPath(gameDir);
            var cfg = ReadConfig(gameDir);
            if (!cfg.ContainsKey("CardImages"))
            {
                SetIni(cfg, "CardImages", "EnableCardImageLocalization", "true");
                SetIni(cfg, "CardImages", "CardImageManifestUrl", "https://p-locale.mivm.cn/windows/manifest.json");
            }
            SetIni(cfg, "General", "EnableUiLocalization", uiEnabled ? "true" : "false");
            SetIni(cfg, "General", "EnableCardLocalization", cardEnabled ? "true" : "false");
            if (!cfg.ContainsKey("Diagnostics")) cfg["Diagnostics"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!cfg["Diagnostics"].ContainsKey("LogUntranslatedText")) cfg["Diagnostics"]["LogUntranslatedText"] = "true";
            SetIni(cfg, "Network", "ProxyUrl", proxyUrl ?? "");
            SetIni(cfg, "Network", "NoProxy", noProxy ?? "");

            const string header =
                "## Settings file for plugin PTCGL Simplified Chinese Mod\r\n" +
                "## Plugin GUID: ptcgl.zh-cn.mod\r\n\r\n";
            WriteIniFile(path, cfg, header, new[] { "Diagnostics", "General", "Network", "CardImages" });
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
            st.PayloadAvailable = File.Exists(Path.Combine(PluginSource, "PTCGL.Plugin.dll")) &&
                                  File.Exists(Path.Combine(BepInExSource, "winhttp.dll"));
            st.PrivatePayloadAvailable = st.PayloadAvailable &&
                                         File.Exists(Path.Combine(BridgeSource, "PTCGL.LanBridge.dll")) &&
                                         File.Exists(Path.Combine(BridgeSource, "Quaxly.PartyConnector.Core.dll")) &&
                                         File.Exists(Path.Combine(BridgeSource, "Quaxly.PatchRuntime.dll"));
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

        // ---------------- URL helpers ----------------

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
                throw new InvalidOperationException("服务器地址必须以 http:// 或 https:// 开头。\r\n例如：http://127.0.0.1:18080/services.json");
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
            var source = BridgeSource;
            if (!File.Exists(Path.Combine(source, "PTCGL.LanBridge.dll")) ||
                !File.Exists(Path.Combine(source, "Quaxly.PartyConnector.Core.dll")) ||
                !File.Exists(Path.Combine(source, "Quaxly.PatchRuntime.dll")))
            {
                throw new InvalidOperationException("未找到完整的私服桥接组件（payload\\plugins\\LanBridge，需要 PTCGL.LanBridge.dll、Quaxly.PartyConnector.Core.dll、Quaxly.PatchRuntime.dll）。请重新解压完整客户端压缩包。");
            }
            var dst = BridgeDir(gameDir);
            if (Directory.Exists(dst)) DeleteDirectoryForce(dst);
            CopyDirectory(source, dst);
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

            WriteConfig(gameDir, true, true, ProxyUrl, NoProxy);
            messages.Add("已写入汉化与代理配置。");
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
            return InstallPrivateServer(ServerUrl);
        }

        public string InstallPrivateServer(string serverUrl)
        {
            RequireNotRunning();
            var gameDir = RequireGameDir();
            var url = NormalizeServerUrl(serverUrl);
            ServerUrl = url;
            SaveSettings();

            var messages = new List<string>();
            EnsureBepInEx(gameDir, messages);
            EnsurePlugin(gameDir, messages);
            CopyBridgeFresh(gameDir, messages);

            var disabledMarker = Path.Combine(PluginDir(gameDir), DisabledFileName);
            if (File.Exists(disabledMarker)) File.Delete(disabledMarker);

            WriteZhConfigForPrivate(gameDir);
            WriteLanConfig(gameDir, url, "lan");

            messages.Add("服务器地址：" + url);
            messages.Add("游戏目录：" + gameDir);
            return string.Join("\r\n", messages.ToArray()) +
                   "\r\n\r\n安装完成。请先启动服务端（Docker），再启动 Pokemon TCG Live.exe（或点击“启动游戏”）。";
        }

        private void WriteZhConfigForPrivate(string gameDir)
        {
            // Mode 2 is localization + private server; the HTTP proxy is intentionally
            // disabled here so private LAN traffic is never sent through a local proxy.
            WriteConfig(gameDir, true, true, "", "");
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
                    WriteConfig(gameDir, ui, cards, ProxyUrl, NoProxy);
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
                var existingParty = ReadIniValue(LanConfigPath(gameDir), "Lan", "PartyId");
                WriteLanConfig(gameDir, url, string.IsNullOrWhiteSpace(existingParty) ? "lan" : existingParty.Trim());
                return "服务器地址已保存：\r\n" + url + "\r\n已写入 BepInEx 配置，重启游戏后生效。";
            }
            return "服务器地址已保存：\r\n" + url + "\r\n安装“汉化 + 私服”时会写入 BepInEx 配置。";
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
