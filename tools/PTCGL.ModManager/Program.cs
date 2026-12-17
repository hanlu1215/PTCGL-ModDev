using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ptcgl.ModManager
{
    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        private const int AttachParentProcess = -1;

        [STAThread]
        private static int Main(string[] args)
        {
            var exeDir = AppDomain.CurrentDomain.BaseDirectory;
            var core = new ModManagerCore(ModManagerCore.FindRepoRootFrom(exeDir));

            if (args != null && args.Length > 0)
            {
                // Built as a Windows GUI subsystem executable (no console window on normal
                // launch). For command-line use, attach to the calling terminal so output is
                // visible; redirected/piped output keeps working through inherited handles.
                try { AttachConsole(AttachParentProcess); } catch { }
                return RunCli(core, args);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(core));
            return 0;
        }

        private static int RunCli(ModManagerCore core, string[] args)
        {
            try
            {
                switch (args[0].ToLowerInvariant())
                {
                    case "--status":
                        PrintStatus(core.GetStatus());
                        return 0;
                    case "--install":
                    case "--enable":
                        Console.WriteLine(core.InstallLocalization());
                        return 0;
                    case "--uninstall":
                    case "--uninstall-all":
                        Console.WriteLine(core.UninstallAll());
                        return 0;
                    case "--set-proxy":
                        var proxy = args.Length > 1 ? args[1] : "";
                        var noProxy = args.Length > 2 ? args[2] : "";
                        Console.WriteLine(core.SaveProxySettings(proxy, noProxy));
                        return 0;
                    case "--help":
                    case "-h":
                        Console.WriteLine("用法: PTCGL.ModManager.exe [--status | --install | --uninstall | --set-proxy <url> <noProxy>]");
                        Console.WriteLine("不带参数时打开图形界面。");
                        return 0;
                    default:
                        Console.Error.WriteLine("未知参数: " + args[0]);
                        return 2;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("错误: " + ex.Message);
                return 1;
            }
        }

        private static void PrintStatus(ManagerStatus st)
        {
            Console.WriteLine("GAME_DIR=" + (st.GameDir ?? ""));
            Console.WriteLine("GAME_FOUND=" + st.GameFound);
            Console.WriteLine("GAME_RUNNING=" + st.GameRunning);
            Console.WriteLine("BEPINEX_INSTALLED=" + st.BepInExInstalled);
            Console.WriteLine("PLUGIN_INSTALLED=" + st.PluginInstalled);
            Console.WriteLine("DISABLED_MARKER=" + st.DisabledMarker);
            Console.WriteLine("UI_ENABLED=" + st.UiEnabled);
            Console.WriteLine("CARD_ENABLED=" + st.CardEnabled);
            Console.WriteLine("PROXY_URL=" + (st.ProxyUrl ?? ""));
            Console.WriteLine("NO_PROXY=" + (st.NoProxy ?? ""));
            Console.WriteLine("TRANSLATION_VERSION=" + (st.TranslationVersion ?? ""));
            Console.WriteLine("STATE=" + st.StateText);
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly ModManagerCore _core;

        private Label _lblGameDir, _lblProcess, _lblBepInEx, _lblPlugin, _lblState, _lblVersion, _lblMessage;
        private TextBox _txtProxy, _txtNoProxy;
        private Button _btnInstall, _btnUninstall, _btnSaveProxy, _btnOpenDir, _btnOpenLog, _btnRefresh;

        public MainForm(ModManagerCore core)
        {
            _core = core;
            try
            {
                var exeIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) Icon = exeIcon;
            }
            catch { }
            BuildUi();
            RefreshStatus();
        }

        private void BuildUi()
        {
            Text = "PTCGL 简体中文汉化管理器";
            Font = new Font("Microsoft YaHei UI", 9.5f);
            ClientSize = new Size(760, 556);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            var header = new Label
            {
                Text = "Pokémon TCG Live 简体中文汉化 · 安装/卸载管理",
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
                Location = new Point(20, 14),
                AutoSize = true
            };
            Controls.Add(header);

            var statusBox = new GroupBox { Text = "当前状态", Location = new Point(20, 52), Size = new Size(720, 186) };
            Controls.Add(statusBox);

            _lblGameDir = AddRow(statusBox, "游戏目录：", 26);
            _lblProcess = AddRow(statusBox, "游戏进程：", 50);
            _lblBepInEx = AddRow(statusBox, "BepInEx：", 74);
            _lblPlugin = AddRow(statusBox, "汉化插件：", 98);
            _lblVersion = AddRow(statusBox, "词典版本：", 122);
            _lblState = new Label
            {
                Location = new Point(20, 150),
                Size = new Size(680, 34),
                Font = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft
            };
            statusBox.Controls.Add(_lblState);

            var opsBox = new GroupBox { Text = "汉化安装 / 卸载", Location = new Point(20, 248), Size = new Size(720, 86) };
            Controls.Add(opsBox);

            _btnInstall = MakeButton(opsBox, "安装汉化（含 BepInEx）", new Point(18, 28), new Size(220, 36), (s, e) => SafeRun(() => _core.InstallLocalization()));
            _btnUninstall = MakeButton(opsBox, "卸载汉化（含 BepInEx）", new Point(252, 28), new Size(220, 36), (s, e) => ConfirmRun("将删除汉化插件以及由本 Mod 安装的 BepInEx，游戏恢复原版。\r\n（若之后要用 Quaxly，也需要这样完全卸载）\r\n确定继续？", () => _core.UninstallAll()));

            var hint = new Label
            {
                Text = "提示：安装后需重启游戏，直接启动 Pokemon TCG Live.exe。\r\n改用 Quaxly 前请先点击“卸载汉化（含 BepInEx）”。",
                Location = new Point(486, 22),
                Size = new Size(226, 48),
                ForeColor = Color.DimGray
            };
            opsBox.Controls.Add(hint);

            var proxyBox = new GroupBox { Text = "网络代理（可选，仅对游戏进程生效，修改后需重启游戏）", Location = new Point(20, 344), Size = new Size(720, 132) };
            Controls.Add(proxyBox);

            proxyBox.Controls.Add(new Label { Text = "代理地址：", Location = new Point(18, 32), AutoSize = true });
            _txtProxy = new TextBox { Location = new Point(92, 28), Size = new Size(240, 26), Text = _core.ProxyUrl ?? "" };
            proxyBox.Controls.Add(_txtProxy);
            proxyBox.Controls.Add(MakeCopyableExample("例：http://127.0.0.1:7890", new Point(342, 30), new Size(230, 22)));

            proxyBox.Controls.Add(new Label { Text = "绕过直连：", Location = new Point(18, 68), AutoSize = true });
            _txtNoProxy = new TextBox { Location = new Point(92, 64), Size = new Size(240, 26), Text = _core.NoProxy ?? "" };
            proxyBox.Controls.Add(_txtNoProxy);
            proxyBox.Controls.Add(MakeCopyableExample("例：cdn.studio-prod.pokemon.com", new Point(342, 66), new Size(230, 22)));

            proxyBox.Controls.Add(new Label
            {
                Text = "留空=关闭代理；多个绕过域名用逗号分隔。保存后重启游戏生效。",
                Location = new Point(18, 100),
                AutoSize = true,
                ForeColor = Color.DimGray
            });

            _btnSaveProxy = MakeButton(proxyBox, "保存代理设置", new Point(580, 34), new Size(124, 44), (s, e) => SafeRun(() => _core.SaveProxySettings(_txtProxy.Text, _txtNoProxy.Text)));

            _btnOpenDir = MakeButton(this, "打开游戏目录", new Point(20, 492), new Size(120, 32), (s, e) => OpenPath(_core.FindGameDir()));
            _btnOpenLog = MakeButton(this, "打开日志", new Point(148, 492), new Size(100, 32), (s, e) =>
            {
                var dir = _core.FindGameDir();
                if (dir != null) OpenPath(Path.Combine(dir, "BepInEx", "LogOutput.log"));
            });
            _btnRefresh = MakeButton(this, "刷新状态", new Point(256, 492), new Size(100, 32), (s, e) => RefreshStatus());

            _lblMessage = new Label { Location = new Point(370, 498), Size = new Size(370, 24), ForeColor = Color.DimGray, Text = "就绪" };
            Controls.Add(_lblMessage);
        }

        private static TextBox MakeCopyableExample(string text, Point location, Size size)
        {
            // Read-only borderless TextBox instead of a Label so the example can be selected
            // and copied (Ctrl+C / right-click menu).
            return new TextBox
            {
                Text = text,
                Location = location,
                Size = size,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = SystemColors.Control,
                ForeColor = Color.DimGray,
                TabStop = false
            };
        }

        private static Label AddRow(GroupBox box, string caption, int y)
        {
            var lblCap = new Label { Text = caption, Location = new Point(18, y), Size = new Size(110, 22), ForeColor = Color.DimGray };
            var lblVal = new Label { Text = "-", Location = new Point(128, y), Size = new Size(574, 22), AutoEllipsis = true };
            box.Controls.Add(lblCap);
            box.Controls.Add(lblVal);
            return lblVal;
        }

        private static Button MakeButton(Control parent, string text, Point location, Size size, EventHandler onClick)
        {
            var btn = new Button { Text = text, Location = location, Size = size, UseVisualStyleBackColor = true };
            btn.Click += onClick;
            parent.Controls.Add(btn);
            return btn;
        }

        private void RefreshStatus()
        {
            try
            {
                var st = _core.GetStatus();
                _lblGameDir.Text = st.GameFound ? st.GameDir : "未找到（请确认游戏已安装，或先用 scripts\\install.ps1）";
                _lblProcess.Text = st.GameRunning ? "运行中（请先关闭游戏再操作）" : "未运行";
                _lblProcess.ForeColor = st.GameRunning ? Color.Firebrick : Color.DarkGreen;
                _lblBepInEx.Text = st.BepInExInstalled ? "已安装（BepInEx 5.4.23.6）" : "未安装";
                _lblPlugin.Text = st.PluginInstalled
                    ? (st.DisabledMarker ? "已安装（已写入 disabled 禁用标记）" : "已安装")
                    : "未安装";
                _lblVersion.Text = string.IsNullOrEmpty(st.TranslationVersion) ? "-" : st.TranslationVersion;
                _lblState.Text = st.StateText;
                if (!st.PluginInstalled) _lblState.ForeColor = Color.DimGray;
                else if (st.DisabledMarker || !st.UiEnabled || !st.CardEnabled) _lblState.ForeColor = Color.DarkOrange;
                else _lblState.ForeColor = Color.DarkGreen;

                if (!_txtProxy.Focused) _txtProxy.Text = st.ProxyUrl ?? "";
                if (!_txtNoProxy.Focused) _txtNoProxy.Text = st.NoProxy ?? "";
                _lblMessage.Text = "状态已刷新 " + DateTime.Now.ToString("HH:mm:ss");
            }
            catch (Exception ex)
            {
                _lblMessage.Text = "读取状态失败: " + ex.Message;
            }
        }

        private void SafeRun(Func<string> action)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                var msg = action();
                RefreshStatus();
                _lblMessage.Text = "操作完成";
                MessageBox.Show(this, msg, "PTCGL 汉化管理器", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _lblMessage.Text = "操作失败";
                MessageBox.Show(this, ex.Message, "PTCGL 汉化管理器 - 错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void ConfirmRun(string question, Func<string> action)
        {
            if (MessageBox.Show(this, question, "确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                SafeRun(action);
            }
        }

        private void OpenPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || (!File.Exists(path) && !Directory.Exists(path)))
                {
                    MessageBox.Show(this, "路径不存在：" + (path ?? ""), "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
