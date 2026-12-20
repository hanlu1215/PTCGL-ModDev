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
                    case "--install-localization":
                        if (args.Length > 1)
                        {
                            var noProxy = args.Length > 2 ? args[2] : "";
                            Console.WriteLine(core.InstallLocalizationProxy(args[1], noProxy));
                        }
                        else
                        {
                            Console.WriteLine(core.InstallLocalizationProxy());
                        }
                        return 0;
                    case "--uninstall":
                    case "--uninstall-all":
                    case "--uninstall-localization":
                        Console.WriteLine(core.UninstallLocalizationProxy());
                        return 0;
                    case "--install-private":
                        {
                            var url = args.Length > 1 ? args[1] : core.ServerUrl;
                            var cardSource = args.Length > 2 ? args[2] : null;
                            Console.WriteLine(core.InstallPrivateServer(url, cardSource));
                            return 0;
                        }
                    case "--uninstall-private":
                        Console.WriteLine(core.UninstallPrivateServer());
                        return 0;
                    case "--set-proxy":
                        Console.WriteLine(core.SaveProxySettings(args.Length > 1 ? args[1] : "", args.Length > 2 ? args[2] : ""));
                        return 0;
                    case "--set-server":
                        Console.WriteLine(core.SaveServerUrl(args.Length > 1 ? args[1] : ""));
                        return 0;
                    case "--set-card-source":
                        Console.WriteLine(core.SaveCardImageSource(args.Length > 1 ? args[1] : "offline"));
                        return 0;
                    case "--install-cert":
                        Console.WriteLine(args.Length > 1 ? core.InstallCertificate(args[1]) : core.InstallCertificate());
                        return 0;
                    case "--uninstall-cert":
                        Console.WriteLine(core.UninstallCertificate(args.Length > 1 ? args[1] : null));
                        return 0;
                    case "--restore-official":
                        Console.WriteLine(core.RestoreOfficialClean());
                        return 0;
                    case "--launch":
                        Console.WriteLine(core.LaunchGame());
                        return 0;
                    case "--help":
                    case "-h":
                        Console.WriteLine("用法: PTCGL.ClientManager.exe [选项]");
                        Console.WriteLine("  --status                                    显示当前安装状态");
                        Console.WriteLine("  --install-localization [proxy] [noProxy]    一键安装：汉化 + 代理");
                        Console.WriteLine("  --uninstall-localization                    一键卸载：汉化 + 代理");
                        Console.WriteLine("  --install-private <servicesUrl> [offline|online]");
                        Console.WriteLine("                                               一键安装：汉化 + 自建私服（可选卡图源：局域网离线/在线 p-locale）");
                        Console.WriteLine("  --uninstall-private                         一键卸载：汉化 + 自建私服");
                        Console.WriteLine("  --set-proxy <url> <noProxy>                 保存代理设置");
                        Console.WriteLine("  --set-server <servicesUrl>                  保存私服地址");
                        Console.WriteLine("  --set-card-source <offline|online>          切换私服中文卡图来源（局域网镜像 / p-locale 在线）");
                        Console.WriteLine("  --install-cert [certPath]                   安装 HTTPS 证书到本机受信任根（需 UAC）");
                        Console.WriteLine("  --uninstall-cert [certPath]                 卸载已安装的 HTTPS 证书（需 UAC）");
                        Console.WriteLine("  --restore-official                          彻底恢复官方原版");
                        Console.WriteLine("  --launch                                    启动游戏");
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
            Console.WriteLine("CLIENT_VERSION=" + ModManagerCore.ClientVersion);
            Console.WriteLine("GAME_DIR=" + (st.GameDir ?? ""));
            Console.WriteLine("GAME_FOUND=" + st.GameFound);
            Console.WriteLine("GAME_RUNNING=" + st.GameRunning);
            Console.WriteLine("BEPINEX_INSTALLED=" + st.BepInExInstalled);
            Console.WriteLine("INJECTION_ENABLED=" + st.InjectionEnabled);
            Console.WriteLine("INJECTION_DISABLED=" + st.InjectionDisabled);
            Console.WriteLine("PLUGIN_INSTALLED=" + st.PluginInstalled);
            Console.WriteLine("DISABLED_MARKER=" + st.DisabledMarker);
            Console.WriteLine("BRIDGE_INSTALLED=" + st.BridgeInstalled);
            Console.WriteLine("UI_ENABLED=" + st.UiEnabled);
            Console.WriteLine("CARD_ENABLED=" + st.CardEnabled);
            Console.WriteLine("PROXY_URL=" + (st.ProxyUrl ?? ""));
            Console.WriteLine("NO_PROXY=" + (st.NoProxy ?? ""));
            Console.WriteLine("SERVER_URL=" + (st.ServerUrl ?? ""));
            Console.WriteLine("ACTIVE_SERVER_URL=" + (st.ActiveServerUrl ?? ""));
            Console.WriteLine("CARD_IMAGE_SOURCE=" + (st.CardImageSource ?? ""));
            Console.WriteLine("ACTIVE_CARD_IMAGE_MANIFEST_URL=" + (st.ActiveCardImageManifestUrl ?? ""));
            Console.WriteLine("PAYLOAD_AVAILABLE=" + st.PayloadAvailable);
            Console.WriteLine("PRIVATE_PAYLOAD_AVAILABLE=" + st.PrivatePayloadAvailable);
            Console.WriteLine("TRANSLATION_VERSION=" + (st.TranslationVersion ?? ""));
            Console.WriteLine("STATE=" + (st.StateText ?? ""));
            Console.WriteLine("CERT_PATH=" + (st.CertPath ?? ""));
            Console.WriteLine("CERT_FILE_EXISTS=" + st.CertFileExists);
            Console.WriteLine("CERT_INSTALLED=" + st.CertInstalled);
            Console.WriteLine("CERT_THUMBPRINT=" + (st.CertThumbprint ?? ""));
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly ModManagerCore _core;
        private readonly Timer _timer;

        private Label _lblGameDir, _lblProcess, _lblComponents, _lblMode, _lblProxy, _lblServer, _lblMessage, _lblCertStatus;
        private TextBox _txtProxy, _txtNoProxy, _txtServer, _txtCert;
        private Button _btnChooseDir, _btnOpenDir, _btnInstallLocal, _btnUninstallLocal, _btnSaveProxy;
        private Button _btnSaveServer, _btnLocalPreset, _btnTestServer, _btnOpenLogin;
        private Button _btnInstallPrivate, _btnUninstallPrivate;
        private Button _btnChooseCert, _btnInstallCert, _btnUninstallCert;
        private Button _btnStartGame, _btnOpenLog, _btnRefresh, _btnCleanOfficial, _btnExit;
        private RadioButton _rbCardOffline, _rbCardOnline;
        private bool _initializedInputs;
        private bool _updatingCardSource;

        public MainForm(ModManagerCore core)
        {
            _core = core;
            try
            {
                var exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) Icon = exeIcon;
            }
            catch { }

            BuildUi();
            RefreshStatus(true);

            _timer = new Timer { Interval = 4000 };
            _timer.Tick += delegate { RefreshStatus(false); };
            _timer.Start();
            FormClosed += delegate { try { _timer.Stop(); _timer.Dispose(); } catch { } };
            Activated += delegate { RefreshStatus(false); };
        }

        private void BuildUi()
        {
            Text = "PTCGL 客户端管理器 v" + ModManagerCore.ClientVersion;
            Font = new Font("Microsoft YaHei UI", 9.5f);
            var noteFont = new Font("Microsoft YaHei UI", 8.5f);
            ClientSize = new Size(920, 798);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            var header = new Label
            {
                Text = "Pokémon TCG Live · 客户端管理器（绿色便携版）",
                Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
                Location = new Point(20, 12),
                AutoSize = true
            };
            Controls.Add(header);

            var subtitle = new Label
            {
                Text = "一个客户端，两种模式：① 仅汉化 + 代理（官方服务器）　② 汉化 + 自建私服（Docker 服务端）",
                Location = new Point(20, 40),
                Size = new Size(880, 20),
                ForeColor = Color.DimGray
            };
            Controls.Add(subtitle);

            // ---------------- status ----------------
            var statusBox = new GroupBox { Text = "当前状态", Location = new Point(20, 62), Size = new Size(880, 172) };
            Controls.Add(statusBox);

            _lblGameDir = AddRow(statusBox, "游戏目录：", 24, 556);
            _btnChooseDir = MakeButton(statusBox, "选择目录", new Point(684, 20), new Size(86, 28), delegate { ChooseGameDir(); });
            _btnOpenDir = MakeButton(statusBox, "打开目录", new Point(778, 20), new Size(86, 28), delegate { OpenGameDir(); });

            _lblProcess = AddRow(statusBox, "游戏进程：", 48, 740);
            _lblComponents = AddRow(statusBox, "已安装组件：", 72, 740);
            _lblMode = AddRow(statusBox, "当前模式：", 96, 740);
            _lblMode.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            _lblProxy = AddRow(statusBox, "代理配置：", 120, 740);
            _lblServer = AddRow(statusBox, "服务器配置：", 144, 740);

            // ---------------- mode 1 ----------------
            var mode1 = new GroupBox
            {
                Text = "模式一：汉化 + 代理（连接官方服务器）",
                Location = new Point(20, 244),
                Size = new Size(432, 292)
            };
            Controls.Add(mode1);

            mode1.Controls.Add(new Label { Text = "代理地址：", Location = new Point(16, 54), AutoSize = true });
            _txtProxy = new TextBox { Location = new Point(88, 50), Size = new Size(328, 26) };
            mode1.Controls.Add(_txtProxy);

            mode1.Controls.Add(new Label { Text = "绕过直连：", Location = new Point(16, 88), AutoSize = true });
            _txtNoProxy = new TextBox { Location = new Point(88, 84), Size = new Size(328, 26) };
            mode1.Controls.Add(_txtNoProxy);

            mode1.Controls.Add(new Label
            {
                Text = "代理仅作用于游戏进程，留空 = 关闭代理；多个域名用逗号分隔。\r\n例：http://127.0.0.1:7890　·　cdn.studio-prod.pokemon.com",
                Location = new Point(16, 112),
                Size = new Size(408, 40),
                Font = noteFont,
                ForeColor = Color.DimGray
            });

            _btnInstallLocal = MakePrimaryButton(mode1, "一键安装：汉化 + 代理", new Point(16, 160), new Size(192, 40), delegate
            {
                RunAction(delegate { return _core.InstallLocalizationProxy(_txtProxy.Text, _txtNoProxy.Text); }, "一键安装：汉化 + 代理", true);
            });
            _btnUninstallLocal = MakeButton(mode1, "一键卸载", new Point(216, 160), new Size(192, 40), delegate
            {
                ConfirmRun(
                    "将卸载“汉化 + 代理”模式：\r\n" +
                    "- 移除汉化插件 PTCGL.ChineseMod 及其配置\r\n" +
                    "- 若没有其他插件，同时移除由本管理器安装的 BepInEx\r\n" +
                    "游戏本体官方文件不会被删除。确定继续？",
                    delegate { return _core.UninstallLocalizationProxy(); },
                    "一键卸载：汉化 + 代理");
            });
            _btnSaveProxy = MakeButton(mode1, "仅保存代理设置", new Point(16, 212), new Size(124, 28), delegate
            {
                RunAction(delegate { return _core.SaveProxySettings(_txtProxy.Text, _txtNoProxy.Text); }, "保存代理设置", true);
            });
            mode1.Controls.Add(new Label
            {
                Text = "安装时会自动移除私服桥接组件。\r\n卸载前请先关闭游戏。",
                Location = new Point(150, 210),
                Size = new Size(266, 38),
                Font = noteFont,
                ForeColor = Color.DimGray
            });

            // ---------------- mode 2 ----------------
            var mode2 = new GroupBox
            {
                Text = "模式二：汉化 + 自建私服（Docker 服务端）",
                Location = new Point(466, 244),
                Size = new Size(434, 292)
            };
            Controls.Add(mode2);

            mode2.Controls.Add(new Label { Text = "服务器地址：", Location = new Point(16, 54), AutoSize = true });
            _txtServer = new TextBox { Location = new Point(96, 50), Size = new Size(248, 26), Font = new Font("Consolas", 8.25f) };
            mode2.Controls.Add(_txtServer);
            _btnSaveServer = MakeButton(mode2, "保存地址", new Point(348, 48), new Size(78, 28), delegate
            {
                RunAction(delegate
                {
                    var msg = _core.SaveServerUrl(_txtServer.Text);
                    _txtServer.Text = _core.ServerUrl;
                    return msg;
                }, "保存服务器地址", true);
            });

            _btnLocalPreset = MakeButton(mode2, "默认服务器", new Point(16, 86), new Size(96, 28), delegate
            {
                _txtServer.Text = ModManagerCore.DefaultServerUrl;
                SetMessage("已填入默认服务器地址，点击“保存地址”或“一键安装：汉化 + 私服”。");
            });
            _btnTestServer = MakeButton(mode2, "检测连接", new Point(118, 86), new Size(88, 28), delegate
            {
                Cursor = Cursors.WaitCursor;
                try
                {
                    var result = _core.TestServerConnection(_txtServer.Text);
                    SetMessage(result.Replace("\r\n", "  "));
                    MessageBox.Show(this, result, "服务器连接检测", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "服务器连接检测", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally { Cursor = Cursors.Default; }
            });
            _btnOpenLogin = MakeButton(mode2, "打开注册 / 登录页", new Point(212, 86), new Size(132, 28), delegate
            {
                OpenLoginPage();
            });

            mode2.Controls.Add(new Label
            {
                Text = "例：https://172.25.5.156:19240/services.json\r\n先安装下方证书信任；局域网 IP 同样适用",
                Location = new Point(16, 120),
                Size = new Size(406, 36),
                Font = noteFont,
                ForeColor = Color.DimGray
            });

            _btnInstallPrivate = MakePrimaryButton(mode2, "一键安装：汉化 + 私服", new Point(16, 162), new Size(192, 40), delegate
            {
                RunAction(delegate
                {
                    var msg = _core.InstallPrivateServer(_txtServer.Text);
                    _txtServer.Text = _core.ServerUrl;
                    return msg;
                }, "一键安装：汉化 + 私服", true);
            });
            _btnUninstallPrivate = MakeButton(mode2, "一键卸载", new Point(216, 162), new Size(192, 40), delegate
            {
                ConfirmRun(
                    "将卸载“汉化 + 自建私服”模式：\r\n" +
                    "- 移除私服桥接组件 LanBridge\r\n" +
                    "- 移除汉化插件 PTCGL.ChineseMod 及其配置\r\n" +
                    "- 若没有其他插件，同时移除由本管理器安装的 BepInEx\r\n" +
                    "游戏本体官方文件不会被删除。确定继续？",
                    delegate { return _core.UninstallPrivateServer(); },
                    "一键卸载：汉化 + 自建私服");
            });
            mode2.Controls.Add(new Label
            {
                Text = "卡图资源：",
                Location = new Point(16, 215),
                AutoSize = true,
                ForeColor = Color.DimGray
            });
            _rbCardOffline = new RadioButton
            {
                Text = "离线（局域网）",
                Location = new Point(88, 211),
                Size = new Size(132, 24),
                Checked = true
            };
            _rbCardOnline = new RadioButton
            {
                Text = "在线（互联网）",
                Location = new Point(222, 211),
                Size = new Size(132, 24)
            };
            _rbCardOffline.CheckedChanged += OnCardImageSourceChanged;
            _rbCardOnline.CheckedChanged += OnCardImageSourceChanged;
            mode2.Controls.Add(_rbCardOffline);
            mode2.Controls.Add(_rbCardOnline);
            mode2.Controls.Add(new Label
            {
                Text = "离线：局域网私服镜像；在线：互联网 p-locale 卡图；重启游戏生效。",
                Location = new Point(16, 242),
                Size = new Size(406, 34),
                Font = noteFont,
                ForeColor = Color.DimGray
            });

            // ---------------- HTTPS certificate ----------------
            var certBox = new GroupBox
            {
                Text = "HTTPS 证书（自签名 HTTPS 私服可选，HTTP 模式无需安装）",
                Location = new Point(20, 546),
                Size = new Size(880, 94)
            };
            Controls.Add(certBox);

            certBox.Controls.Add(new Label { Text = "证书文件：", Location = new Point(16, 27), AutoSize = true });
            _txtCert = new TextBox { Location = new Point(88, 23), Size = new Size(410, 26), Font = new Font("Consolas", 8.5f) };
            certBox.Controls.Add(_txtCert);
            _btnChooseCert = MakeButton(certBox, "选择证书...", new Point(508, 22), new Size(90, 28), delegate { ChooseCertFile(); });
            _btnInstallCert = MakeButton(certBox, "安装证书（信任）", new Point(606, 22), new Size(132, 28), delegate
            {
                RunAction(delegate
                {
                    var msg = _core.InstallCertificate(_txtCert.Text);
                    _txtCert.Text = _core.ResolveCertPath();
                    return msg;
                }, "安装证书", true);
            });
            _btnUninstallCert = MakeButton(certBox, "卸载证书", new Point(746, 22), new Size(94, 28), delegate
            {
                ConfirmRun(
                    "将从本机“受信任的根证书颁发机构”（LocalMachine\\Root）卸载该证书。\r\n" +
                    "卸载后，连接使用该自签名证书的 HTTPS 私服会失败（除非改回 HTTP 或重新安装）。\r\n确定继续？",
                    delegate { return _core.UninstallCertificate(_txtCert.Text); },
                    "卸载证书");
            });
            _lblCertStatus = new Label
            {
                Location = new Point(88, 58),
                Size = new Size(756, 22),
                AutoEllipsis = true,
                ForeColor = Color.DimGray,
                Text = "未选择证书"
            };
            certBox.Controls.Add(_lblCertStatus);

            // ---------------- actions ----------------
            var actions = new GroupBox { Text = "操作", Location = new Point(20, 648), Size = new Size(880, 100) };
            Controls.Add(actions);

            _btnStartGame = MakePrimaryButton(actions, "启动游戏", new Point(16, 24), new Size(160, 42), delegate
            {
                RunAction(delegate { return _core.LaunchGame(); }, "启动游戏", false);
            });
            _btnOpenLog = MakeButton(actions, "打开 BepInEx 日志", new Point(190, 28), new Size(136, 34), delegate { OpenLog(); });
            _btnRefresh = MakeButton(actions, "刷新状态", new Point(338, 28), new Size(90, 34), delegate { RefreshStatus(false); });
            _btnCleanOfficial = MakeButton(actions, "彻底恢复官方原版", new Point(734, 24), new Size(130, 42), delegate
            {
                ConfirmRun(
                    "将删除游戏目录中的 BepInEx 注入文件与所有插件（包括汉化、私服和可能存在的其他 BepInEx 插件）：\r\n" +
                    "winhttp.dll（及其 .disabled）、doorstop_config.ini、.doorstop_version、BepInEx 文件夹。\r\n" +
                    "游戏本体官方文件不会被删除。\r\n\r\n确定彻底恢复官方原版？",
                    delegate { return _core.RestoreOfficialClean(); },
                    "彻底恢复官方原版");
            });
            _btnCleanOfficial.ForeColor = Color.Firebrick;

            actions.Controls.Add(new Label
            {
                Text = "绿色便携：设置与备份均保存在 exe 同目录。\r\n切换模式 / 安装 / 卸载前请先关闭游戏。\r\n模式一连接官方服，模式二连接保存的私服。",
                Location = new Point(446, 20),
                Size = new Size(280, 58),
                Font = noteFont,
                ForeColor = Color.DimGray
            });

            // ---------------- bottom ----------------
            _lblMessage = new Label
            {
                Location = new Point(20, 766),
                Size = new Size(786, 24),
                ForeColor = Color.DimGray,
                Text = "就绪",
                AutoEllipsis = true
            };
            Controls.Add(_lblMessage);

            _btnExit = MakeButton(this, "退出", new Point(820, 760), new Size(80, 30), delegate { Close(); });
        }

        private static Label AddRow(GroupBox box, string caption, int y, int valueWidth)
        {
            var lblCap = new Label
            {
                Text = caption,
                Location = new Point(16, y),
                Size = new Size(96, 22),
                ForeColor = Color.DimGray
            };
            var lblVal = new Label
            {
                Text = "-",
                Location = new Point(114, y),
                Size = new Size(valueWidth, 22),
                AutoEllipsis = true
            };
            box.Controls.Add(lblCap);
            box.Controls.Add(lblVal);
            return lblVal;
        }

        private static Button MakeButton(Control parent, string text, Point location, Size size, EventHandler onClick)
        {
            var btn = new Button
            {
                Text = text,
                Location = location,
                Size = size,
                UseVisualStyleBackColor = true
            };
            btn.Click += onClick;
            parent.Controls.Add(btn);
            return btn;
        }

        private static Button MakePrimaryButton(Control parent, string text, Point location, Size size, EventHandler onClick)
        {
            var btn = new Button
            {
                Text = text,
                Location = location,
                Size = size,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(0, 102, 190);
            btn.Click += onClick;
            parent.Controls.Add(btn);
            return btn;
        }

        private void SetMessage(string text)
        {
            _lblMessage.Text = text ?? "";
            _lblMessage.ForeColor = Color.DimGray;
        }

        private void RefreshStatus(bool loadInputsFromSettings)
        {
            try
            {
                var st = _core.GetStatus();

                _lblGameDir.Text = st.GameFound ? st.GameDir : "未找到（请点击右侧“选择目录”手动指定）";
                _lblGameDir.ForeColor = st.GameFound ? SystemColors.ControlText : Color.Firebrick;

                _lblProcess.Text = st.GameRunning ? "运行中（安装 / 卸载 / 启动前请先关闭游戏）" : "未运行";
                _lblProcess.ForeColor = st.GameRunning ? Color.Firebrick : Color.DarkGreen;

                var parts = new System.Collections.Generic.List<string>();
                if (st.BepInExInstalled) parts.Add("BepInEx");
                if (st.PluginInstalled) parts.Add("汉化" + (st.DisabledMarker ? "(禁用标记)" : ""));
                if (st.BridgeInstalled) parts.Add("私服桥接 LanBridge");
                _lblComponents.Text = parts.Count == 0 ? "未安装（官方原版）" : string.Join(" + ", parts.ToArray());
                _lblComponents.ForeColor = parts.Count == 0 ? Color.DimGray : Color.DarkGreen;

                _lblMode.Text = st.StateText;
                if (st.StateText == "汉化 + 代理" || st.StateText == "汉化 + 自建私服") _lblMode.ForeColor = Color.DarkGreen;
                else if (st.StateText.StartsWith("官方原版")) _lblMode.ForeColor = Color.DimGray;
                else _lblMode.ForeColor = Color.DarkOrange;

                _lblProxy.Text = string.IsNullOrWhiteSpace(st.ProxyUrl)
                    ? "未启用（留空）"
                    : st.ProxyUrl + (string.IsNullOrWhiteSpace(st.NoProxy) ? "" : "  ·  绕过：" + st.NoProxy);

                var savedServer = string.IsNullOrWhiteSpace(st.ServerUrl) ? ModManagerCore.DefaultServerUrl : st.ServerUrl;
                var cfgServer = string.IsNullOrWhiteSpace(st.ActiveServerUrl) ? "未写入" : st.ActiveServerUrl;
                _lblServer.Text = string.Equals(savedServer, cfgServer, StringComparison.OrdinalIgnoreCase)
                    ? "已保存：" + savedServer + "  ·  游戏内：一致"
                    : "已保存：" + savedServer + "  ·  游戏内：" + cfgServer;

                if (st.PayloadAvailable && st.PrivatePayloadAvailable)
                {
                    // Payload is complete; no extra status needed.
                }
                else
                {
                    _lblComponents.Text += "  ⚠ 安装包缺少 payload 文件";
                    _lblComponents.ForeColor = Color.DarkOrange;
                }

                if (!_initializedInputs || loadInputsFromSettings)
                {
                    if (!_txtProxy.Focused) _txtProxy.Text = st.ProxyUrl ?? "";
                    if (!_txtNoProxy.Focused) _txtNoProxy.Text = st.NoProxy ?? "";
                    if (!_txtServer.Focused) _txtServer.Text = savedServer;
                    if (!_txtCert.Focused) _txtCert.Text = st.CertPath ?? "";
                    _initializedInputs = true;
                }

                _updatingCardSource = true;
                var offlineSource = string.Equals(st.CardImageSource, ModManagerCore.CardImageSourceOffline, StringComparison.OrdinalIgnoreCase);
                _rbCardOffline.Checked = offlineSource;
                _rbCardOnline.Checked = !offlineSource;
                _updatingCardSource = false;

                bool canOperate = st.GameFound && !st.GameRunning;
                _btnChooseDir.Enabled = true;
                _btnOpenDir.Enabled = st.GameFound;
                _btnInstallLocal.Enabled = canOperate && st.PayloadAvailable;
                _btnUninstallLocal.Enabled = canOperate;
                _btnSaveProxy.Enabled = true;
                _btnSaveServer.Enabled = true;
                _btnLocalPreset.Enabled = true;
                _btnTestServer.Enabled = true;
                _btnOpenLogin.Enabled = true;
                _btnInstallPrivate.Enabled = canOperate && st.PrivatePayloadAvailable;
                _btnUninstallPrivate.Enabled = canOperate;
                _rbCardOffline.Enabled = !st.GameRunning;
                _rbCardOnline.Enabled = !st.GameRunning;
                _btnStartGame.Enabled = canOperate;
                _btnOpenLog.Enabled = st.GameFound;
                _btnCleanOfficial.Enabled = canOperate && (st.BepInExInstalled || st.PluginInstalled || st.BridgeInstalled || st.InjectionEnabled || st.InjectionDisabled);

                if (st.CertInstalled)
                {
                    _lblCertStatus.Text = "已安装信任（LocalMachine\\Root） · " + (st.CertSubject ?? "") + (string.IsNullOrEmpty(st.CertThumbprint) ? "" : " · " + st.CertThumbprint);
                    _lblCertStatus.ForeColor = Color.DarkGreen;
                }
                else if (!string.IsNullOrWhiteSpace(st.CertPath) && !st.CertFileExists)
                {
                    _lblCertStatus.Text = "未找到证书文件：" + st.CertPath;
                    _lblCertStatus.ForeColor = Color.Firebrick;
                }
                else if (!string.IsNullOrWhiteSpace(st.CertPath))
                {
                    _lblCertStatus.Text = "未安装信任 · 点击“安装证书（信任）”写入本机根证书存储（需管理员授权）";
                    _lblCertStatus.ForeColor = Color.DarkOrange;
                }
                else
                {
                    _lblCertStatus.Text = "未选择证书（HTTPS 模式需要；HTTP 模式不用）";
                    _lblCertStatus.ForeColor = Color.DimGray;
                }
                _btnChooseCert.Enabled = true;
                _btnInstallCert.Enabled = st.CertFileExists;
                _btnUninstallCert.Enabled = st.CertInstalled;
            }
            catch (Exception ex)
            {
                _lblMessage.Text = "读取状态失败：" + ex.Message;
                _lblMessage.ForeColor = Color.Firebrick;
            }
        }

        private void OnCardImageSourceChanged(object sender, EventArgs e)
        {
            if (_updatingCardSource || !_initializedInputs) return;
            bool offline;
            if (_rbCardOffline.Checked) offline = true;
            else if (_rbCardOnline.Checked) offline = false;
            else return;
            var wanted = offline ? ModManagerCore.CardImageSourceOffline : ModManagerCore.CardImageSourceOnline;
            if (string.Equals(_core.CardImageSource, wanted, StringComparison.OrdinalIgnoreCase)) return;
            RunAction(delegate { return _core.SaveCardImageSource(offline); }, "切换卡图资源模式", true);
        }

        private void ChooseCertFile()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 HTTPS 证书文件（.cer / .crt / .pem）";
                dlg.Filter = "证书文件 (*.cer;*.crt;*.pem)|*.cer;*.crt;*.pem|所有文件 (*.*)|*.*";
                dlg.CheckFileExists = true;
                var current = _core.ResolveCertPath();
                if (!string.IsNullOrEmpty(current) && File.Exists(current))
                {
                    try { dlg.InitialDirectory = Path.GetDirectoryName(current); dlg.FileName = Path.GetFileName(current); } catch { }
                }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    _core.SetCertPath(dlg.FileName);
                    RefreshStatus(false);
                    SetMessage("已选择证书：" + dlg.FileName + "，点击“安装证书（信任）”完成安装。");
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "选择证书", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void ChooseGameDir()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "请选择 Pokemon TCG Live 游戏目录（包含 Pokemon TCG Live.exe）";
                var current = _core.FindGameDir();
                if (!string.IsNullOrEmpty(current)) dlg.SelectedPath = current;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    _core.SetGameDirOverride(dlg.SelectedPath);
                    RefreshStatus(false);
                    var st = _core.GetStatus();
                    if (st.GameFound) SetMessage("已设置游戏目录：" + st.GameDir);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "选择游戏目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void OpenGameDir()
        {
            var dir = _core.FindGameDir();
            if (string.IsNullOrEmpty(dir))
            {
                MessageBox.Show(this, "未找到游戏目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            OpenPath(dir);
        }

        private void OpenLog()
        {
            var dir = _core.FindGameDir();
            if (string.IsNullOrEmpty(dir))
            {
                MessageBox.Show(this, "未找到游戏目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var logPath = Path.Combine(dir, "BepInEx", "LogOutput.log");
            if (!File.Exists(logPath))
            {
                MessageBox.Show(this, "暂未找到 BepInEx 日志：\r\n" + logPath + "\r\n\r\n安装并启动一次游戏后会自动生成。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            OpenPath(logPath);
        }

        private void OpenLoginPage()
        {
            try
            {
                var url = ModManagerCore.GetLoginUrl(_txtServer.Text);
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
                SetMessage("已在浏览器打开：" + url);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "打开注册 / 登录页", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static void OpenPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || (!File.Exists(path) && !Directory.Exists(path)))
                {
                    MessageBox.Show("路径不存在：" + (path ?? ""), "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RunAction(Func<string> action, string title, bool showDialog)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                var msg = action();
                Cursor = Cursors.Default;
                RefreshStatus(false);
                SetMessage(msg.Replace("\r\n", "  "));
                if (showDialog)
                {
                    MessageBox.Show(this, msg, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                RefreshStatus(false);
                _lblMessage.Text = ex.Message.Replace("\r\n", " ");
                _lblMessage.ForeColor = Color.Firebrick;
                MessageBox.Show(this, ex.Message, title + " - 失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ConfirmRun(string question, Func<string> action, string title)
        {
            if (MessageBox.Show(this, question, "确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                RunAction(action, title, true);
            }
        }
    }
}
