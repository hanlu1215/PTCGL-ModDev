using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Ptcgl.ModManager
{
    public sealed class ManagerStatus
    {
        public string GameDir;
        public bool GameFound;
        public bool GameRunning;
        public bool BepInExInstalled;
        public bool PluginInstalled;
        public bool DisabledMarker;
        public bool UiEnabled;
        public bool CardEnabled;
        public string ProxyUrl;
        public string NoProxy;
        public string TranslationVersion;
        public string StateText;
    }

    /// <summary>
    /// Core install / switch / uninstall operations for the PTCGL Chinese mod.
    /// Everything lives under the mod's own folders; original game files are never touched.
    /// </summary>
    public sealed class ModManagerCore
    {
        public const string PluginFolderName = "PTCGL.ChineseMod";
        public const string BepInExMarkerName = ".installed-by-ptcgl-zh-mod";
        public const string ConfigFileName = "ptcgl.zh-cn.mod.cfg";
        public const string DisabledFileName = "disabled";
        public const string GameProcessName = "Pokemon TCG Live";

        public string RepoRoot { get; private set; }

        /// <summary>
        /// Portable release layout: &lt;exe dir&gt;\payload\plugin and \payload\bepinex ship next to
        /// the exe, so users only unzip and run without the source tree or toolchain.
        /// Development checkout layout: build\out\plugins\... and .tools\bepinex\unpacked.
        /// </summary>
        public bool IsPortable
        {
            get
            {
                return Directory.Exists(Path.Combine(RepoRoot, "payload", "plugin"))
                    || Directory.Exists(Path.Combine(RepoRoot, "payload", "bepinex"));
            }
        }

        private string DataRoot
        {
            get
            {
                if (IsPortable)
                {
                    // Green/portable: settings live next to the exe, so deleting the manager
                    // folder removes everything the manager itself created.
                    return RepoRoot;
                }
                return Path.Combine(RepoRoot, "build", "manager");
            }
        }

        public string SettingsFile { get { return Path.Combine(DataRoot, "settings.ini"); } }

        public string PluginSource
        {
            get
            {
                var portable = Path.Combine(RepoRoot, "payload", "plugin");
                if (Directory.Exists(portable)) return portable;
                return Path.Combine(RepoRoot, "build", "out", "plugins", PluginFolderName);
            }
        }

        public string BepInExSource
        {
            get
            {
                var portable = Path.Combine(RepoRoot, "payload", "bepinex");
                if (Directory.Exists(portable)) return portable;
                return Path.Combine(RepoRoot, ".tools", "bepinex", "unpacked");
            }
        }

        public const string DefaultProxyUrl = "http://127.0.0.1:7890";
        public const string DefaultNoProxy = "cdn.studio-prod.pokemon.com";

        public string ProxyUrl = "";
        public string NoProxy = "";
        public string GameDirOverride = "";

        public ModManagerCore(string repoRoot)
        {
            RepoRoot = repoRoot;
            var hadSettings = File.Exists(SettingsFile);
            if (hadSettings)
            {
                LoadSettings();
            }
            else
            {
                // First run on a new machine: use the built-in proxy preset. If the game
                // already has a plugin config with non-empty Network values, inherit those so
                // existing users keep their own settings.
                ProxyUrl = DefaultProxyUrl;
                NoProxy = DefaultNoProxy;
                var gameDir = FindGameDir();
                if (gameDir != null)
                {
                    var cfg = ReadConfig(gameDir);
                    string v;
                    if (TryGetIni(cfg, "Network", "ProxyUrl", out v) && !string.IsNullOrWhiteSpace(v)) ProxyUrl = v.Trim();
                    if (TryGetIni(cfg, "Network", "NoProxy", out v) && !string.IsNullOrWhiteSpace(v)) NoProxy = v.Trim();
                }
            }

            // Older versions could save an empty settings.ini (e.g. inherited from a blank
            // plugin config); always fall back to the built-in preset when values are empty.
            if (string.IsNullOrWhiteSpace(ProxyUrl)) ProxyUrl = DefaultProxyUrl;
            if (string.IsNullOrWhiteSpace(NoProxy)) NoProxy = DefaultNoProxy;
            SaveSettings();
        }

        public static string FindRepoRootFrom(string exeDir)
        {
            var dir = exeDir;
            for (var i = 0; i < 4 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "build", "out", "plugins", PluginFolderName)) ||
                    Directory.Exists(Path.Combine(dir, "payload", "plugin")) ||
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
                    if (k == "ProxyUrl") ProxyUrl = v;
                    else if (k == "NoProxy") NoProxy = v;
                    else if (k == "GameDir") GameDirOverride = v;
                }
            }
            catch { }
        }

        public void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
                var sb = new StringBuilder();
                sb.AppendLine("ProxyUrl=" + (ProxyUrl ?? ""));
                sb.AppendLine("NoProxy=" + (NoProxy ?? ""));
                sb.AppendLine("GameDir=" + (GameDirOverride ?? ""));
                File.WriteAllText(SettingsFile, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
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
            return File.Exists(Path.Combine(dir, "Pokemon TCG Live.exe")) &&
                   Directory.Exists(Path.Combine(dir, "Pokemon TCG Live_Data", "Managed"));
        }

        public static bool IsGameRunning()
        {
            try { return Process.GetProcessesByName(GameProcessName).Length > 0; }
            catch { return false; }
        }

        // ---------------- status ----------------

        public ManagerStatus GetStatus()
        {
            var st = new ManagerStatus();
            st.GameDir = FindGameDir();
            st.GameFound = st.GameDir != null;
            st.GameRunning = IsGameRunning();
            st.ProxyUrl = ProxyUrl;
            st.NoProxy = NoProxy;
            if (!st.GameFound)
            {
                st.StateText = "未找到游戏目录";
                return st;
            }

            st.BepInExInstalled = File.Exists(Path.Combine(st.GameDir, "BepInEx", "core", "BepInEx.dll")) &&
                                  File.Exists(Path.Combine(st.GameDir, "winhttp.dll"));
            var pluginDir = PluginDir(st.GameDir);
            st.PluginInstalled = File.Exists(Path.Combine(pluginDir, "PTCGL.Plugin.dll"));
            st.DisabledMarker = File.Exists(Path.Combine(pluginDir, DisabledFileName));

            var cfg = ReadConfig(st.GameDir);
            string v;
            st.UiEnabled = !TryGetIni(cfg, "General", "EnableUiLocalization", out v) || !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);
            st.CardEnabled = !TryGetIni(cfg, "General", "EnableCardLocalization", out v) || !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);

            string cfgProxy, cfgNoProxy;
            if (TryGetIni(cfg, "Network", "ProxyUrl", out cfgProxy) && !string.IsNullOrEmpty(cfgProxy) && string.IsNullOrEmpty(ProxyUrl)) st.ProxyUrl = cfgProxy;
            if (TryGetIni(cfg, "Network", "NoProxy", out cfgNoProxy) && !string.IsNullOrEmpty(cfgNoProxy) && string.IsNullOrEmpty(NoProxy)) st.NoProxy = cfgNoProxy;

            var manifestPath = Path.Combine(pluginDir, "translations", "zh-CN", "manifest.json");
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

            if (!st.PluginInstalled) st.StateText = st.BepInExInstalled ? "未安装汉化插件（原版）" : "未安装（原版）";
            else if (st.DisabledMarker || !st.UiEnabled || !st.CardEnabled) st.StateText = "汉化已关闭（原版模式）";
            else st.StateText = "汉化已启用";
            return st;
        }

        public static string PluginDir(string gameDir)
        {
            return Path.Combine(gameDir, "BepInEx", "plugins", PluginFolderName);
        }

        public static string ConfigPath(string gameDir)
        {
            return Path.Combine(gameDir, "BepInEx", "config", ConfigFileName);
        }

        // ---------------- config (ini) ----------------

        public static Dictionary<string, Dictionary<string, string>> ReadConfig(string gameDir)
        {
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            var path = ConfigPath(gameDir);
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

        public void WriteConfig(string gameDir, bool uiEnabled, bool cardEnabled)
        {
            var cfg = ReadConfig(gameDir);
            SetIni(cfg, "General", "EnableUiLocalization", uiEnabled ? "true" : "false");
            SetIni(cfg, "General", "EnableCardLocalization", cardEnabled ? "true" : "false");
            if (!cfg.ContainsKey("Diagnostics")) cfg["Diagnostics"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!cfg["Diagnostics"].ContainsKey("LogUntranslatedText")) cfg["Diagnostics"]["LogUntranslatedText"] = "true";
            SetIni(cfg, "Network", "ProxyUrl", ProxyUrl ?? "");
            SetIni(cfg, "Network", "NoProxy", NoProxy ?? "");

            var path = ConfigPath(gameDir);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var sb = new StringBuilder();
            sb.AppendLine("## Settings file for plugin PTCGL Simplified Chinese Mod");
            sb.AppendLine("## Plugin GUID: ptcgl.zh-cn.mod");
            sb.AppendLine();
            var order = new[] { "Diagnostics", "General", "Network" };
            var sections = new List<string>(order);
            foreach (var s in cfg.Keys) if (!sections.Contains(s, StringComparer.OrdinalIgnoreCase)) sections.Add(s);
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

        // ---------------- operations ----------------

        private void RequireNotRunning()
        {
            if (IsGameRunning())
            {
                throw new InvalidOperationException("游戏正在运行，请先完全关闭 Pokémon TCG Live 后再操作。");
            }
        }

        private string RequireGameDir()
        {
            var dir = FindGameDir();
            if (dir == null) throw new InvalidOperationException("未找到 Pokémon TCG Live 安装目录。");
            return dir;
        }

        private void EnsureBepInEx(string gameDir)
        {
            var core = Path.Combine(gameDir, "BepInEx", "core", "BepInEx.dll");
            if (File.Exists(core) && File.Exists(Path.Combine(gameDir, "winhttp.dll"))) return;
            if (!File.Exists(Path.Combine(BepInExSource, "winhttp.dll")))
            {
                throw new InvalidOperationException("未找到 BepInEx 5.4.23.6 安装包（payload\\bepinex 或 .tools\\bepinex\\unpacked）。请确认发布包完整解压，或开发环境下 .tools 目录完整。");
            }

            foreach (var file in Directory.GetFiles(BepInExSource, "*", SearchOption.AllDirectories))
            {
                var rel = file.Substring(BepInExSource.Length + 1);
                if (string.Equals(rel, "changelog.txt", StringComparison.OrdinalIgnoreCase)) continue;
                var dst = Path.Combine(gameDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(file, dst, true);
            }
            var marker = Path.Combine(gameDir, "BepInEx", BepInExMarkerName);
            Directory.CreateDirectory(Path.GetDirectoryName(marker));
            if (!File.Exists(marker))
            {
                File.WriteAllText(marker, "installedBy=PTCGL.ModManager\r\ninstalledAt=" + DateTime.UtcNow.ToString("o") + "\r\nbepinex=5.4.23.6\r\n", new UTF8Encoding(false));
            }
        }

        private void CopyPluginFresh(string gameDir)
        {
            if (!File.Exists(Path.Combine(PluginSource, "PTCGL.Plugin.dll")))
            {
                throw new InvalidOperationException("未找到已构建的插件（payload\\plugin 或 build\\out\\plugins\\PTCGL.ChineseMod）。请确认发布包完整解压，或先运行 scripts\\build.ps1。");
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
                    var backupBase = IsPortable
                        ? Path.Combine(RepoRoot, "backups")
                        : Path.Combine(RepoRoot, "build", "backups");
                    var backupRoot = Path.Combine(backupBase, "manager-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                    Directory.CreateDirectory(backupRoot);
                    CopyDirectory(pluginDir, Path.Combine(backupRoot, PluginFolderName));
                }
                catch { }
                Directory.Delete(pluginDir, true);
            }
            CopyDirectory(PluginSource, pluginDir);

            if (cacheBackup != null)
            {
                try
                {
                    if (!Directory.Exists(cacheDir)) Directory.Move(cacheBackup, cacheDir);
                }
                catch { }
            }
        }

        private void EnsurePlugin(string gameDir)
        {
            var pluginDir = PluginDir(gameDir);
            var installed = Path.Combine(pluginDir, "PTCGL.Plugin.dll");
            var source = Path.Combine(PluginSource, "PTCGL.Plugin.dll");
            if (!File.Exists(installed))
            {
                CopyPluginFresh(gameDir);
                return;
            }

            // Already installed: only overwrite when the payload is a different build.
            // This keeps cards-cache / untranslated diagnostics intact for same-version reinstalls.
            try
            {
                if (!File.Exists(source) || !FilesEqual(installed, source))
                {
                    CopyPluginFresh(gameDir);
                }
            }
            catch
            {
                CopyPluginFresh(gameDir);
            }
        }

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
                Directory.CreateDirectory(dir.Replace(source, target));
            }
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var dst = file.Replace(source, target);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(file, dst, true);
            }
        }

        /// <summary>安装汉化：必要时安装 BepInEx 与插件（负载版本变化时更新插件），并启用配置。</summary>
        public string InstallLocalization()
        {
            RequireNotRunning();
            var gameDir = RequireGameDir();
            SaveSettings();
            EnsureBepInEx(gameDir);
            EnsurePlugin(gameDir);
            var marker = Path.Combine(PluginDir(gameDir), DisabledFileName);
            if (File.Exists(marker)) File.Delete(marker);
            WriteConfig(gameDir, true, true);
            return "汉化已安装并启用。请直接启动 Pokemon TCG Live.exe（不要经由 Quaxly 启动器）。";
        }

        /// <summary>卸载汉化（含 BepInEx）：移除插件目录，并移除由本工具/脚本安装的 BepInEx 文件（依赖标记文件）。</summary>
        public string UninstallAll()
        {
            RequireNotRunning();
            var gameDir = RequireGameDir();
            SaveSettings();
            var messages = new List<string>();
            var pluginDir = PluginDir(gameDir);
            if (Directory.Exists(pluginDir))
            {
                Directory.Delete(pluginDir, true);
                messages.Add("已删除汉化插件。");
            }

            var marker = Path.Combine(gameDir, "BepInEx", BepInExMarkerName);
            if (File.Exists(marker))
            {
                foreach (var rel in new[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "BepInEx" })
                {
                    var p = Path.Combine(gameDir, rel);
                    if (File.Exists(p)) { File.Delete(p); messages.Add("已删除 " + rel); }
                    else if (Directory.Exists(p)) { Directory.Delete(p, true); messages.Add("已删除 " + rel + "\\"); }
                }
                messages.Add("已移除由本 Mod 安装的 BepInEx。原始游戏文件未被修改。");
            }
            else if (Directory.Exists(Path.Combine(gameDir, "BepInEx")))
            {
                messages.Add("未发现本 Mod 的 BepInEx 安装标记（可能是自行安装的 BepInEx），已保留 BepInEx 文件。");
            }
            else
            {
                messages.Add("未发现需要移除的 BepInEx。");
            }
            return string.Join("\r\n", messages);
        }

        public string SaveProxySettings(string proxyUrl, string noProxy)
        {
            RequireNotRunning();
            ProxyUrl = (proxyUrl ?? "").Trim();
            NoProxy = (noProxy ?? "").Trim();
            SaveSettings();
            var gameDir = FindGameDir();
            if (gameDir != null && File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.dll")))
            {
                var pluginDir = PluginDir(gameDir);
                var cfg = ReadConfig(gameDir);
                string v;
                var ui = !TryGetIni(cfg, "General", "EnableUiLocalization", out v) || !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);
                var cards = !TryGetIni(cfg, "General", "EnableCardLocalization", out v) || !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);
                WriteConfig(gameDir, ui, cards);
                return "代理设置已保存并写入 BepInEx 配置（重启游戏后生效）。";
            }
            return "代理设置已保存（首次开启/安装汉化时会写入配置）。";
        }
    }
}
