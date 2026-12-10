using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using AIMarkdownPlusPlus.Chat;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Docking;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.NppAdapters;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using AIMarkdownPlusPlus.Infrastructure.Web;
using AIMarkdownPlusPlus.Viewer;
using Kbg.NppPluginNET.PluginInfrastructure;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus
{
    /// <summary>
    /// 플러그인의 조립 지점.
    /// Design Ref: §2.3 — Infrastructure, Viewer, Chat을 모두 참조할 수 있는 유일한 곳이다.
    /// Design Ref: §9.2 — 객체를 직접 만들어 생성자로 넘긴다. DI 컨테이너는 쓰지 않는다.
    ///
    /// 하는 일: 객체 생성, 메뉴 등록과 메뉴 명령 처리, Notepad++ 알림을 정규화해 모듈로 분배,
    /// app.* 메시지(초기 상태, 탭, 테마) 처리.
    /// </summary>
    internal sealed class PluginRoot
    {
        /// <summary>이 환경 변수가 1이면 시작 직후 패널을 열고 SmokeProbe의 확인을 마친 뒤 Notepad++를 닫는다. scripts/smoke-test.ps1이 쓴다.</summary>
        private const string SmokeTestVariable = "AIMDPP_SMOKE";

        public static readonly PluginRoot Instance = new PluginRoot();

        private readonly List<IFeatureModule> _modules = new List<IFeatureModule>();

        private int _togglePanelCommand;
        private int _openChatCommand;
        private int _syncScrollCommand;
        private bool _menuReady;
        private string _configDirectory;
        private JsonSettingsStore _settings;
        private NppHost _host;
        private UiDispatcher _ui;
        private MessageRouter _router;
        private DockPanelForm _panel;
        private WebViewHost _webHost;
        private ViewerModule _viewer;
        private SmokeProbe _smokeProbe;
        private string _lastTheme;
        private Exception _startupError;

        private PluginRoot()
        {
        }

        private static bool IsSmokeTest =>
            Environment.GetEnvironmentVariable(SmokeTestVariable) == "1";

        /// <summary>Notepad++가 setInfo를 호출했다. 메뉴 명령은 여기서만 등록할 수 있다.</summary>
        public void OnSetInfo()
        {
            _configDirectory = NppSession.GetPluginConfigDirectory();
            Logger.Initialize(_configDirectory);
            Logger.Info(PluginInfo.Name + " " + PluginInfo.Version + " loading from " + PluginInfo.PluginDirectory);

            // Design Ref: §6.1 — 의존 DLL(Markdig, Newtonsoft.Json 등)이 빠져 있어도 메뉴는 등록하고,
            // 패널을 열면 안내문을 보여준다. 그래서 의존 타입을 쓰는 코드는 CreateServices에 모아 따로 감싼다.
            // (빠진 DLL의 타입을 쓰는 메서드는 호출되는 순간 예외가 난다.)
            bool syncScroll = true;
            try
            {
                syncScroll = CreateServices();
            }
            catch (Exception ex)
            {
                MarkStartupFailed(ex);
            }

            RegisterMenu(syncScroll);
        }

        /// <returns>메뉴의 "스크롤 동기화"에 처음 표시할 체크 상태.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool CreateServices()
        {
            _settings = new JsonSettingsStore(_configDirectory);
            _host = new NppHost(_configDirectory);
            _ui = new UiDispatcher();
            _router = new MessageRouter(json =>
            {
                if (_webHost != null) _webHost.PostJson(json);
            });

            _router.On(MessageRouter.ReadyType, OnWebReady);
            _router.On("app.initialized", OnWebInitialized);
            _router.On("app.tabChanged", OnTabChanged);
            _router.On("app.error", OnWebError);

            var editor = new EditorGateway();
            var context = new ModuleContext(
                _host, editor, _router, new WebPageProxy(() => _webHost), _settings,
                new ClipboardService(), new DialogService(), _ui);

            _viewer = new ViewerModule();
            if (IsSmokeTest)
            {
                _smokeProbe = new SmokeProbe(_ui, editor, context.Page, _viewer, _settings, _configDirectory);
                _viewer.Rendered += _smokeProbe.OnViewerRendered;
            }
            _modules.Add(_viewer);
            _modules.Add(new ChatModule());
            foreach (IFeatureModule module in _modules)
            {
                IFeatureModule current = module;
                SafeCall.Run(current.Name + ".Initialize", () => current.Initialize(context));
            }

            _settings.Changed += OnSettingsChanged;
            return _settings.Current.SyncScroll;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RegisterMenu(bool syncScroll)
        {
            // Design Ref: §5.1 플러그인 메뉴. 기본 단축키는 지정하지 않는다 (원본의 Ctrl+Shift+M과 겹치지 않게).
            _togglePanelCommand = NppSession.AddCommand("미리보기 열기/닫기", TogglePanel);
            _openChatCommand = NppSession.AddCommand("채팅 열기", OpenChat);
            NppSession.AddSeparator();
            _syncScrollCommand = NppSession.AddCommand("스크롤 동기화", ToggleSyncScroll, syncScroll);
            NppSession.AddSeparator();
            NppSession.AddCommand("HTML로 내보내기...", () => RunExport("ExportHtml", () => _viewer.ExportHtmlAsync()));
            NppSession.AddCommand("PDF로 내보내기...", () => RunExport("ExportPdf", () => _viewer.ExportPdfAsync()));
            NppSession.AddCommand("HTML로 클립보드에 복사", () => RunExport("CopyHtml", () => _viewer.CopyHtmlAsync()));
            NppSession.AddSeparator();
            NppSession.AddCommand("설정...", ShowSettings);
            NppSession.AddCommand("정보", ShowAbout);
            Logger.Info("Menu registered" + (_startupError != null ? " (startup failed)" : ""));
        }

        // ── 시작 실패 (Design Ref: §6.1 의존 DLL 로드 실패) ──────────────────

        private void MarkStartupFailed(Exception error)
        {
            _startupError = error;
            _modules.Clear();
            Logger.Error("Startup failed. A dependency DLL may be missing from " + PluginInfo.PluginDirectory, error);
        }

        private static bool IsMissingDependency(Exception error)
        {
            return error is FileNotFoundException || error is FileLoadException ||
                   error is TypeLoadException || error is BadImageFormatException;
        }

        private string StartupErrorText()
        {
            return PluginInfo.Name + "을(를) 시작하지 못했습니다.\r\n\r\n" +
                   "플러그인 폴더의 DLL이 빠졌거나 손상됐을 수 있습니다. 플러그인을 다시 설치해 주세요.\r\n" +
                   PluginInfo.PluginDirectory + "\r\n\r\n" +
                   "자세한 내용: " + Logger.FilePath;
        }

        /// <summary>
        /// WebView2 호스트를 정리한다. WebView2 DLL이 빠져 있으면 호스트의 타입을 쓰는 것만으로 예외가 나므로
        /// 그 코드를 따로 떼어 감싼다.
        /// </summary>
        private void DisposeWebHost()
        {
            try
            {
                DisposeWebHostCore();
            }
            catch (Exception ex) when (IsMissingDependency(ex))
            {
                // 호스트가 WebView2 컨트롤을 만든 적이 없으므로 정리할 것도 없다.
                // 원인은 MarkStartupFailed가 이미 로그에 남겼다.
                _webHost = null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DisposeWebHostCore()
        {
            if (_webHost == null) return;

            _webHost.Dispose();
            _webHost = null;
        }

        /// <summary>시작에 실패했으면 알리고 true를 돌려준다. 메뉴 명령의 첫 줄에서 부른다.</summary>
        private bool StartupFailed()
        {
            if (_startupError == null) return false;

            MessageBox.Show(new NppWindow(), StartupErrorText(), PluginInfo.Name,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return true;
        }

        /// <summary>미리보기 대신 안내문만 있는 패널을 열거나 닫는다.</summary>
        private void ToggleStartupErrorPanel()
        {
            DisposeWebHost();
            if (_panel == null)
            {
                _panel = new DockPanelForm(_togglePanelCommand);
                _panel.ClosedByUser += () => NppSession.SetCommandChecked(_togglePanelCommand, false);
            }

            if (_panel.IsShown)
            {
                _panel.HidePanel();
                NppSession.SetCommandChecked(_togglePanelCommand, false);
                return;
            }

            _panel.Controls.Clear();
            _panel.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                Text = StartupErrorText(),
            });
            _panel.ShowPanel();
            NppSession.SetCommandChecked(_togglePanelCommand, true);
        }

        /// <summary>
        /// Notepad++와 Scintilla의 알림을 모듈이 쓰는 형태로 옮겨 분배한다.
        /// 이 메서드는 화면을 그릴 때마다 호출되므로, 관심 없는 알림은 바로 돌려보낸다.
        /// </summary>
        public void OnNotification(ScNotification notification)
        {
            uint code = notification.Header.Code;
            if (_startupError != null)
            {
                // 시작에 실패했으면 알림을 처리할 모듈이 없다. 쓸 수 없는 "채팅 열기"만 메뉴에서 뺀다.
                if (code == (uint)NppMsg.NPPN_READY)
                {
                    SafeCall.Run("PluginRoot.HideChatCommand", () =>
                        PluginMenu.SetCommandVisible(_openChatCommand, _togglePanelCommand, false));
                }
                return;
            }

            NppNotification normalized;

            if (code == (uint)SciMsg.SCN_MODIFIED)
            {
                const int textChange = (int)SciMsg.SC_MOD_INSERTTEXT | (int)SciMsg.SC_MOD_DELETETEXT;
                if ((notification.ModificationType & textChange) == 0) return;
                normalized = new NppNotification(NppNotificationKind.TextChanged);
            }
            else if (code == (uint)SciMsg.SCN_UPDATEUI)
            {
                if ((notification.Updated & (int)SciMsg.SC_UPDATE_V_SCROLL) == 0) return;
                normalized = new NppNotification(NppNotificationKind.VerticalScroll);
            }
            else if (code == (uint)NppMsg.NPPN_BUFFERACTIVATED)
            {
                normalized = new NppNotification(NppNotificationKind.BufferActivated, BufferIdOf(notification));
            }
            else if (code == (uint)NppMsg.NPPN_FILESAVED)
            {
                normalized = new NppNotification(NppNotificationKind.FileSaved, BufferIdOf(notification));
            }
            else if (code == (uint)NppMsg.NPPN_FILERENAMED)
            {
                normalized = new NppNotification(NppNotificationKind.FileRenamed, BufferIdOf(notification));
            }
            else if (code == (uint)NppMsg.NPPN_DARKMODECHANGED)
            {
                normalized = new NppNotification(NppNotificationKind.DarkModeChanged);
                PostThemeIfChanged();
            }
            else if (code == (uint)NppMsg.NPPN_READY)
            {
                Logger.Info("Notepad++ ready");
                normalized = new NppNotification(NppNotificationKind.Ready);
                // 이제 Notepad++가 메뉴를 만들었다. 설정에 맞게 맞춘다.
                _menuReady = true;
                SafeCall.Run("PluginRoot.SyncMenu", () => SyncMenu(_settings.Current));
                if (IsSmokeTest) TogglePanel();
            }
            else
            {
                return;
            }

            ForEachModule("OnNotification", module => module.OnNotification(normalized));
        }

        public void OnShutdown()
        {
            Logger.Info("Shutting down");
            ForEachModule("Shutdown", module => module.Shutdown());

            DisposeWebHost();
            if (_panel != null) _panel.Dispose();
            if (_ui != null) _ui.Dispose();
        }

        private static string BufferIdOf(ScNotification notification)
        {
            return notification.Header.IdFrom.ToInt64().ToString();
        }

        private void ForEachModule(string operation, Action<IFeatureModule> action)
        {
            // 모듈 하나의 실패가 다른 모듈이나 Notepad++에 번지지 않게 따로 감싼다.
            foreach (IFeatureModule module in _modules)
            {
                IFeatureModule current = module;
                SafeCall.Run(current.Name + "." + operation, () => action(current));
            }
        }

        // ── 패널 ─────────────────────────────────────────────────────────────

        private void TogglePanel()
        {
            SafeCall.Run("PluginRoot.TogglePanel", () =>
            {
                if (_startupError != null)
                {
                    ToggleStartupErrorPanel();
                    return;
                }

                try
                {
                    if (_panel != null && _panel.IsShown)
                    {
                        _panel.HidePanel();
                        OnPanelVisibilityChanged(false);
                        return;
                    }

                    ShowPanel();
                }
                catch (Exception ex) when (IsMissingDependency(ex))
                {
                    // WebView2 DLL이 빠진 경우는 패널을 처음 만들 때 드러난다.
                    MarkStartupFailed(ex);
                    if (_panel != null && _panel.IsShown) _panel.HidePanel();
                    ToggleStartupErrorPanel();
                }
            });
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ShowPanel()
        {
            if (_panel == null) CreatePanel();
            if (_panel.IsShown) return;

            _panel.ShowPanel();
            OnPanelVisibilityChanged(true);

            _webHost.RetryIfFailed();
            if (_webHost.State == WebViewState.NotStarted)
            {
                // 결과는 호스트가 로그와 안내문으로 남긴다.
                var ignored = _webHost.InitializeAsync();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void CreatePanel()
        {
            _panel = new DockPanelForm(_togglePanelCommand);
            _panel.ClosedByUser += () => OnPanelVisibilityChanged(false);

            _webHost = new WebViewHost(
                _panel,
                Path.Combine(_configDirectory, "WebView2"),
                () => _settings.Current.DevToolsEnabled,
                () => _host.GetCurrentDocument().Directory,
                () => _settings.Current.AllowRemoteImages);
            _webHost.MessageReceived += json => _router.Dispatch(json);
            _webHost.PageLoading += () => _router.Reset();
        }

        private void OnPanelVisibilityChanged(bool visible)
        {
            NppSession.SetCommandChecked(_togglePanelCommand, visible);
            ForEachModule("OnPanelVisibilityChanged", module => module.OnPanelVisibilityChanged(visible));
        }

        // ── app.* 메시지 ─────────────────────────────────────────────────────

        /// <summary>
        /// 웹 페이지가 준비됐다. 초기 상태를 보낸 뒤 모듈에 알린다.
        /// 라우터는 이 처리기가 끝난 뒤에 그동안 쌓인 메시지를 보낸다.
        /// </summary>
        private void OnWebReady(JObject payload)
        {
            if (_webHost != null) _webHost.NotifyPageReady();

            PluginSettings settings = _settings.Current;
            _lastTheme = ResolveTheme(settings);

            _router.Post("app.init", new
            {
                theme = _lastTheme,
                customCss = settings.CustomCss,
                aiEnabled = settings.AiEnabled,
                activeTab = ActiveTabFor(settings),
                pluginName = PluginInfo.Name,
                version = PluginInfo.Version,
            });

            ForEachModule("OnWebReady", module => module.OnWebReady());
        }

        /// <summary>웹이 app.init을 적용했다. 호스트와 웹 사이의 왕복이 끝났다는 뜻이다.</summary>
        private void OnWebInitialized(JObject payload)
        {
            Logger.Info("Web initialized: theme=" + (string)payload["theme"] +
                        ", aiEnabled=" + (string)payload["aiEnabled"] +
                        ", activeTab=" + (string)payload["activeTab"]);
        }

        private void OnTabChanged(JObject payload)
        {
            string tab = (string)payload["tab"];
            if (tab != PluginSettings.ViewerTab && tab != PluginSettings.ChatTab) return;
            if (tab == _settings.Current.ActiveTab) return;

            _settings.Update(settings => settings.ActiveTab = tab);
        }

        private static void OnWebError(JObject payload)
        {
            Logger.Error("Web error: " + (string)payload["message"] +
                         " at " + (string)payload["source"] + ":" + (string)payload["line"]);
        }

        private void OnSettingsChanged(PluginSettings settings)
        {
            SafeCall.Run("PluginRoot.OnSettingsChanged", () =>
            {
                SyncMenu(settings);
                if (_webHost != null) _webHost.ApplyDevToolsSetting();

                _lastTheme = ResolveTheme(settings);
                _router.Post("app.theme", new { theme = _lastTheme, customCss = settings.CustomCss });
                _router.Post("app.config", new { aiEnabled = settings.AiEnabled, activeTab = ActiveTabFor(settings) });
            });

            ForEachModule("OnSettingsChanged", module => module.OnSettingsChanged(settings));
        }

        private void PostThemeIfChanged()
        {
            string theme = ResolveTheme(_settings.Current);
            if (theme == _lastTheme) return;

            _lastTheme = theme;
            _router.Post("app.theme", new { theme, customCss = _settings.Current.CustomCss });
        }

        /// <summary>Design Ref: §4.3 테마 — "Notepad++ 따라가기"이면 Notepad++의 다크 모드를 따른다.</summary>
        private string ResolveTheme(PluginSettings settings)
        {
            bool dark = settings.Theme == ThemeMode.Dark ||
                        (settings.Theme == ThemeMode.FollowNpp && _host.IsDarkMode());
            return dark ? "dark" : "light";
        }

        /// <summary>AI가 꺼져 있으면 채팅 탭이 없으므로 항상 미리보기 탭이다. Plan FR-12</summary>
        private static string ActiveTabFor(PluginSettings settings)
        {
            return settings.AiEnabled ? settings.ActiveTab : PluginSettings.ViewerTab;
        }

        // ── 메뉴 명령 ────────────────────────────────────────────────────────

        /// <summary>
        /// 메뉴를 설정에 맞춘다: 스크롤 동기화의 체크 표시, "채팅 열기"의 유무.
        /// Design Ref: §4.3 탭과 AI 토글 — AI가 꺼져 있으면 "채팅 열기"를 메뉴에서 뺀다.
        /// </summary>
        private void SyncMenu(PluginSettings settings)
        {
            if (!_menuReady) return;

            NppSession.SetCommandChecked(_syncScrollCommand, settings.SyncScroll);
            PluginMenu.SetCommandVisible(_openChatCommand, _togglePanelCommand, settings.AiEnabled);
        }

        /// <summary>패널을 열고 채팅 탭으로 간다.</summary>
        private void OpenChat()
        {
            SafeCall.Run("PluginRoot.OpenChat", () =>
            {
                if (StartupFailed()) return;
                // 메뉴에서 빠져 있어도 단축키로는 불릴 수 있다.
                if (!_settings.Current.AiEnabled) return;

                ShowPanel();
                if (_settings.Current.ActiveTab != PluginSettings.ChatTab)
                {
                    _settings.Update(settings => settings.ActiveTab = PluginSettings.ChatTab);
                }
            });
        }

        private void ToggleSyncScroll()
        {
            SafeCall.Run("PluginRoot.ToggleSyncScroll", () =>
            {
                if (StartupFailed()) return;
                _settings.Update(settings => settings.SyncScroll = !settings.SyncScroll);
            });
        }

        /// <summary>
        /// 내보내기는 비동기로 돈다. 실패는 뷰어 모듈이 사용자에게 알리므로 여기서는 시작만 한다.
        /// </summary>
        private void RunExport(string name, Func<Task> export)
        {
            SafeCall.Run("PluginRoot." + name, () =>
            {
                if (StartupFailed()) return;

                Task task = export();
                task.ContinueWith(
                    finished => Logger.Error("Export task failed: " + name, finished.Exception),
                    TaskContinuationOptions.OnlyOnFaulted);
            });
        }

        private void ShowSettings()
        {
            SafeCall.Run("PluginRoot.ShowSettings", () =>
            {
                if (StartupFailed()) return;

                using (var dialog = new SettingsDialog(_settings.Current))
                {
                    if (dialog.ShowDialog(new NppWindow()) != DialogResult.OK) return;
                    _settings.Update(dialog.ApplyTo);
                }
            });
        }

        private void ShowAbout()
        {
            SafeCall.Run("PluginRoot.ShowAbout", () =>
            {
                MessageBox.Show(
                    new NppWindow(),
                    PluginInfo.Name + " " + PluginInfo.Version + "\r\n" +
                    "Notepad++용 Markdown 뷰어 + AI 채팅 플러그인\r\n\r\n" +
                    "MarkdownViewer++ (Savas Ziplies, MIT)에서 출발했습니다.\r\n\r\n" +
                    "사용한 라이브러리\r\n" +
                    "  Markdig (BSD-2-Clause)\r\n" +
                    "  highlight.js (BSD-3-Clause)\r\n" +
                    "  Microsoft Edge WebView2 SDK (BSD-3-Clause)\r\n" +
                    "  Newtonsoft.Json (MIT)\r\n" +
                    "  NppCSharpPluginPack (Apache-2.0)\r\n" +
                    "라이선스 전문: " + System.IO.Path.Combine(PluginInfo.PluginDirectory, "licenses") + "\r\n\r\n" +
                    "설정과 로그: " + _configDirectory,
                    PluginInfo.Name + " 정보", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }
    }
}
