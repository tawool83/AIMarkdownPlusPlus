using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using AIMarkdownPlusPlus.Chat;
using AIMarkdownPlusPlus.Core;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Docking;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.NppAdapters;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using AIMarkdownPlusPlus.Infrastructure.Web;
using AIMarkdownPlusPlus.Viewer;
using Kbg.NppPluginNET.PluginInfrastructure;
using AIMarkdownPlusPlus.Infrastructure.Localization;

namespace AIMarkdownPlusPlus
{
    /// <summary>
    /// 플러그인의 조립 지점.
    /// Design Ref: §2.3 — Infrastructure, Viewer, Chat을 모두 참조할 수 있는 유일한 곳이다.
    /// Design Ref: §9.2 — 객체를 직접 만들어 생성자로 넘긴다. DI 컨테이너는 쓰지 않는다.
    /// Design Ref: workspace-chat §2.1 — 모듈의 선언(ModuleManifest)을 돌며 메뉴와 패널을 만든다.
    /// 어떤 패널과 명령이 있는지는 모듈이 정하고, 여기서는 모듈 이름으로 분기하지 않는다.
    ///
    /// 하는 일: 객체 생성, 메뉴 등록과 명령 분배, 패널 여닫기, Notepad++ 알림을 정규화해 모듈로 분배,
    /// 테마와 설정 변경 전달.
    /// </summary>
    internal sealed class PluginRoot
    {
        /// <summary>이 환경 변수가 1이면 시작 직후 패널을 열고 SmokeProbe의 확인을 마친 뒤 Notepad++를 닫는다. scripts/smoke-test.ps1이 쓴다.</summary>
        private const string SmokeTestVariable = "AIMDPP_SMOKE";

        private const string SettingsCommand = "settings";
        private const string AboutCommand = "about";

        public static readonly PluginRoot Instance = new PluginRoot();

        /// <summary>모듈 하나의 자리: 선언, 모듈, 패널, 메뉴 명령의 순번.</summary>
        private sealed class ModuleSlot
        {
            private readonly Func<ModuleManifest> _manifest;
            private ModuleManifest _value;

            public ModuleSlot(Func<ModuleManifest> manifest)
            {
                _manifest = manifest;
            }

            /// <summary>
            /// 선언은 처음 읽을 때 만든다. 메뉴 이름과 패널 제목이 OnSetInfo에서 정한 언어로 붙어야 하는데,
            /// 이 자리들은 그보다 먼저(PluginRoot를 만들 때) 생긴다.
            /// </summary>
            public ModuleManifest Manifest => _value ?? (_value = _manifest());

            /// <summary>시작에 실패했으면 null.</summary>
            public IFeatureModule Module { get; set; }

            /// <summary>패널이 없는 모듈이거나 시작에 실패했으면 null.</summary>
            public PanelHost Panel { get; set; }

            /// <summary>패널의 폼. 처음 열 때 만든다.</summary>
            public DockPanelForm Form { get; set; }

            public Dictionary<string, int> Commands { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

            /// <summary>모듈이 정한 체크 표시. 메뉴가 만들어지기 전에 정한 것도 여기 남는다.</summary>
            public Dictionary<string, bool> Checked { get; } = new Dictionary<string, bool>(StringComparer.Ordinal);

            public int ToggleCommand =>
                Manifest.Panel != null ? Commands[Manifest.Panel.ToggleCommandKey] : -1;
        }

        /// <summary>모듈에 넘기는 IAppCommands.</summary>
        private sealed class AppCommands : IAppCommands
        {
            private readonly PluginRoot _root;

            public AppCommands(PluginRoot root)
            {
                _root = root;
            }

            public void OpenSettings()
            {
                _root.RunRootCommand(SettingsCommand);
            }
        }

        /// <summary>모듈에 넘기는 IModuleMenu.</summary>
        private sealed class SlotMenu : IModuleMenu
        {
            private readonly PluginRoot _root;
            private readonly ModuleSlot _slot;

            public SlotMenu(PluginRoot root, ModuleSlot slot)
            {
                _root = root;
                _slot = slot;
            }

            public void SetChecked(string commandKey, bool isChecked)
            {
                _slot.Checked[commandKey] = isChecked;
                int index;
                if (_root._menuReady && _slot.Commands.TryGetValue(commandKey, out index))
                {
                    NppSession.SetCommandChecked(index, isChecked);
                }
            }
        }

        // 선언은 의존 DLL 없이 읽힌다. 순서는 모듈에 알림을 보내는 순서이기도 하다.
        private readonly List<ModuleSlot> _slots = new List<ModuleSlot>
        {
            new ModuleSlot(() => ViewerManifest.Value),
            new ModuleSlot(() => ChatManifest.Value),
        };

        private bool _menuReady;
        private string _configDirectory;
        private JsonSettingsStore _settings;
        private NppHost _host;
        private UiDispatcher _ui;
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

            // 화면 글의 언어를 메뉴를 등록하기 전에 정한다. 설정을 읽지 못해도(아래 catch) 글은 필요하므로
            // 먼저 Windows 표시 언어를 따라 두고, 설정을 읽으면 그 값으로 다시 정한다. Design Ref: i18n
            UseLanguage(UiText.Auto);

            // Design Ref: §6.1 — 의존 DLL(Markdig, Newtonsoft.Json 등)이 빠져 있어도 메뉴는 등록하고,
            // 패널을 열면 안내문을 보여준다. 그래서 의존 타입을 쓰는 코드는 CreateServices에 모아 따로 감싼다.
            // (빠진 DLL의 타입을 쓰는 메서드는 호출되는 순간 예외가 난다.)
            try
            {
                LoadSettings();
                CreateServices();
            }
            catch (Exception ex)
            {
                MarkStartupFailed(ex);
            }

            RegisterMenu();
        }

        /// <summary>
        /// 설정을 읽고 그 언어를 화면 글에 적용한다. 메뉴와 모듈 선언보다 먼저 와야 한다(이름이 그때 붙는다).
        /// Newtonsoft.Json을 쓰므로 CreateServices와 같이 따로 감싼다.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void LoadSettings()
        {
            _settings = new JsonSettingsStore(_configDirectory);
            UseLanguage(_settings.Current.UiLanguage);
        }

        /// <summary>설정값(auto, ko, en)을 플러그인과 Core의 화면 글에 적용한다.</summary>
        private static void UseLanguage(string setting)
        {
            UiText.Use(UiText.Resolve(setting));
            CoreText.English = UiText.English;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void CreateServices()
        {
            _host = new NppHost(_configDirectory);
            _ui = new UiDispatcher();

            var environment = new WebEnvironment(Path.Combine(_configDirectory, "WebView2"));
            var editor = new EditorGateway();
            var clipboard = new ClipboardService();
            var dialogs = new DialogService();
            var folderPanel = new NppFolderPanel(_configDirectory);

            foreach (ModuleSlot slot in _slots)
            {
                if (slot.Manifest.Panel != null) slot.Panel = CreatePanelHost(slot, environment);
            }

            var viewer = new ViewerModule();
            _slots[0].Module = viewer;
            _slots[1].Module = new ChatModule();

            foreach (ModuleSlot slot in _slots)
            {
                PanelHost panel = slot.Panel;

                var context = new ModuleContext(
                    _host, editor, panel.Router, panel.Page, _settings, clipboard, dialogs, _ui,
                    panel, new SlotMenu(this, slot), folderPanel, new AppCommands(this));

                // 예외를 여기서 삼키지 않는다. 한 모듈이라도 초기화하지 못하면(예: Core DLL이 없다) 시작 실패로 본다.
                // 삼키면 반쯤 만들어진 모듈이 메뉴에 남아 누를 때마다 오류가 난다. Design Ref: workspace-chat §4.5
                slot.Module.Initialize(context);
            }

            if (IsSmokeTest)
            {
                // 스모크 프로브만은 모듈을 직접 안다 (Design Ref: workspace-chat §9.2의 예외).
                var chat = (ChatModule)_slots[1].Module;
                _smokeProbe = new SmokeProbe(
                    _ui, editor, _slots[0].Panel.Page, viewer, _settings, _configDirectory,
                    (module, key) => RunModuleCommand(_slots.First(slot => slot.Manifest.Name == module), key),
                    chat.Ask, chat.ActOnLastProposals);
                viewer.Rendered += _smokeProbe.OnViewerRendered;
                chat.Rendered += _smokeProbe.OnChatRendered;
            }

            _settings.Changed += OnSettingsChanged;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private PanelHost CreatePanelHost(ModuleSlot slot, WebEnvironment environment)
        {
            PanelSpec spec = slot.Manifest.Panel;
            var options = new WebViewHostOptions
            {
                Name = slot.Manifest.Name,
                Page = spec.Page,
                ServesDocumentImages = spec.ServesDocumentImages,
                DevToolsEnabled = () => _settings.Current.DevToolsEnabled,
                DocumentDirectory = () => _host.GetCurrentDocument().Directory,
                RemoteImagesAllowed = () => _settings.Current.AllowRemoteImages,
            };

            var panel = new PanelHost(
                slot.Manifest.Name, () => FormOf(slot), environment, options, () => InitPayload(slot));
            panel.VisibilityChanged += visible => OnPanelVisibilityChanged(slot, visible);
            panel.WebReady += () =>
            {
                IFeatureModule module = slot.Module;
                if (module != null) SafeCall.Run(module.Name + ".OnWebReady", module.OnWebReady);
            };
            return panel;
        }

        private void RegisterMenu()
        {
            // Design Ref: workspace-chat §3.2 — 명령은 한 번에 모두 등록한다. 숨기는 것은 NPPN_READY 뒤에 한다.
            IReadOnlyList<MenuEntry> entries = MenuBuilder.Build(
                _slots.Select(slot => slot.Manifest),
                new[]
                {
                    new MenuCommandSpec(SettingsCommand, UiText.T("설정...", "Settings..."), 900),
                    new MenuCommandSpec(AboutCommand, UiText.T("정보", "About"), 910),
                });

            foreach (MenuEntry entry in entries)
            {
                if (entry.IsSeparator)
                {
                    NppSession.AddSeparator();
                    continue;
                }

                string key = entry.Command.Key;
                if (entry.Module == null)
                {
                    NppSession.AddCommand(entry.Command.Text, () => RunRootCommand(key));
                    continue;
                }

                ModuleSlot slot = _slots.First(candidate => candidate.Manifest == entry.Module);
                bool isChecked;
                slot.Checked.TryGetValue(key, out isChecked);
                slot.Commands[key] = NppSession.AddCommand(entry.Command.Text, () => RunModuleCommand(slot, key), isChecked);
            }
            Logger.Info("Menu registered" + (_startupError != null ? " (startup failed)" : ""));
        }

        // ── 시작 실패 (Design Ref: §6.1 의존 DLL 로드 실패) ──────────────────

        private void MarkStartupFailed(Exception error)
        {
            _startupError = error;
            foreach (ModuleSlot slot in _slots) slot.Module = null;
            Logger.Error("Startup failed. A dependency DLL may be missing from " + PluginInfo.PluginDirectory, error);
        }

        private static bool IsMissingDependency(Exception error)
        {
            return error is FileNotFoundException || error is FileLoadException ||
                   error is TypeLoadException || error is BadImageFormatException;
        }

        private string StartupErrorText()
        {
            return PluginInfo.Name + UiText.T("을(를) 시작하지 못했습니다.\r\n\r\n", " could not start.\r\n\r\n") +
                   UiText.T("플러그인 폴더의 DLL이 빠졌거나 손상됐을 수 있습니다. 플러그인을 다시 설치해 주세요.\r\n", "A DLL in the plugin folder may be missing or damaged. Please reinstall the plugin.\r\n") +
                   PluginInfo.PluginDirectory + "\r\n\r\n" +
                   UiText.T("자세한 내용: ", "Details: ") + Logger.FilePath;
        }

        /// <summary>
        /// 패널의 WebView2를 정리한다. 의존 DLL이 빠져 있으면 PanelHost를 쓰는 것만으로 예외가 날 수 있으므로
        /// 그 코드를 따로 떼어 감싼다.
        /// </summary>
        private void DisposePanelWeb(ModuleSlot slot)
        {
            try
            {
                DisposePanelWebCore(slot);
            }
            catch (Exception ex) when (IsMissingDependency(ex))
            {
                // 호스트가 WebView2 컨트롤을 만든 적이 없으므로 정리할 것도 없다.
                // 원인은 MarkStartupFailed가 이미 로그에 남겼다.
                slot.Panel = null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DisposePanelWebCore(ModuleSlot slot)
        {
            if (slot.Panel == null) return;

            slot.Panel.DisposeWeb();
        }

        /// <summary>시작에 실패했음을 알린다.</summary>
        private void ShowStartupError()
        {
            MessageBox.Show(new NppWindow(), StartupErrorText(), PluginInfo.Name,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>패널의 폼. 처음 부를 때 만든다. WinForms만 쓰므로 시작에 실패한 상태에서도 쓸 수 있다.</summary>
        private DockPanelForm FormOf(ModuleSlot slot)
        {
            if (slot.Form == null)
            {
                slot.Form = new DockPanelForm(
                    slot.ToggleCommand, slot.Manifest.Panel.Title,
                    slot.Manifest.Panel.DefaultSide == PanelSide.Bottom);
                slot.Form.ClosedByUser += () => OnPanelVisibilityChanged(slot, false);
            }
            return slot.Form;
        }

        /// <summary>패널의 내용 대신 안내문만 있는 패널을 열거나 닫는다.</summary>
        private void ToggleStartupErrorPanel(ModuleSlot slot)
        {
            DisposePanelWeb(slot);
            DockPanelForm form = FormOf(slot);

            if (form.IsShown)
            {
                form.HidePanel();
                NppSession.SetCommandChecked(slot.ToggleCommand, false);
                return;
            }

            form.Controls.Clear();
            form.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                Text = StartupErrorText(),
            });
            form.ShowPanel();
            NppSession.SetCommandChecked(slot.ToggleCommand, true);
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
                // 시작에 실패했으면 알림을 처리할 모듈이 없다. 쓸 수 없는 AI 명령만 메뉴에서 뺀다.
                if (code == (uint)NppMsg.NPPN_READY)
                {
                    SafeCall.Run("PluginRoot.HideAiCommands", () => SetAiCommandsVisible(false));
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
                if (IsSmokeTest) RunModuleCommand(_slots[0], _slots[0].Manifest.Panel.ToggleCommandKey);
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

            foreach (ModuleSlot slot in _slots)
            {
                DisposePanelWeb(slot);
                if (slot.Form != null) slot.Form.Dispose();
            }
            if (_ui != null) _ui.Dispose();
        }

        private static string BufferIdOf(ScNotification notification)
        {
            return notification.Header.IdFrom.ToInt64().ToString();
        }

        private void ForEachModule(string operation, Action<IFeatureModule> action)
        {
            // 모듈 하나의 실패가 다른 모듈이나 Notepad++에 번지지 않게 따로 감싼다.
            foreach (ModuleSlot slot in _slots)
            {
                IFeatureModule current = slot.Module;
                if (current == null) continue;
                SafeCall.Run(current.Name + "." + operation, () => action(current));
            }
        }

        private void ForEachPanel(Action<PanelHost> action)
        {
            foreach (ModuleSlot slot in _slots)
            {
                if (slot.Panel != null) action(slot.Panel);
            }
        }

        /// <summary>"AI 기능 사용"이 꺼져 있으면 AI 모듈은 쓸 수 없다. Plan FR-04</summary>
        private bool IsAvailable(ModuleSlot slot)
        {
            return !slot.Manifest.RequiresAi || _settings.Current.AiEnabled;
        }

        // ── 메뉴 명령 ────────────────────────────────────────────────────────

        /// <summary>
        /// 사용자가 메뉴에서 고른 명령이다. 실패하면 로그만 남기지 않고 알려 준다. Design Ref: workspace-chat §6.1
        /// </summary>
        private static void ExecuteUserCommand(ModuleSlot slot, string key)
        {
            try
            {
                slot.Module.Execute(key);
            }
            catch (Exception ex)
            {
                Logger.Error("Command failed: " + slot.Manifest.Name + "." + key, ex);
                MessageBox.Show(new NppWindow(),
                    UiText.T("명령을 실행하지 못했습니다.\r\n자세한 내용은 설정 폴더의 로그(plugin.log)를 확인해 주세요.", "The command failed.\r\nSee the log (plugin.log) in the settings folder for details."),
                    PluginInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RunModuleCommand(ModuleSlot slot, string key)
        {
            SafeCall.Run("Command." + slot.Manifest.Name + "." + key, () =>
            {
                bool isToggle = slot.Manifest.Panel != null && slot.Manifest.Panel.ToggleCommandKey == key;

                if (_startupError != null)
                {
                    // Notepad++가 시작하면서 지난번에 열려 있던 패널의 명령을 부를 수 있다.
                    // AI 모듈의 명령은 쓸 수 있는지 알 수 없으므로 조용히 끝낸다.
                    if (slot.Manifest.RequiresAi && isToggle) return;

                    if (isToggle) ToggleStartupErrorPanel(slot);
                    else ShowStartupError();
                    return;
                }

                // 메뉴에서 빠져 있어도 단축키나 패널 복원으로 불릴 수 있다. 아무것도 하지 않는다.
                if (!IsAvailable(slot))
                {
                    Logger.Info("Command ignored, module is off: " + slot.Manifest.Name + "." + key);
                    return;
                }

                if (isToggle) TogglePanel(slot);
                else ExecuteUserCommand(slot, key);
            });
        }

        private void RunRootCommand(string key)
        {
            SafeCall.Run("Command." + key, () =>
            {
                if (key == AboutCommand)
                {
                    ShowAbout();
                    return;
                }

                if (_startupError != null)
                {
                    ShowStartupError();
                    return;
                }
                if (key == SettingsCommand) ShowSettings();
            });
        }

        // ── 패널 ─────────────────────────────────────────────────────────────

        private void TogglePanel(ModuleSlot slot)
        {
            try
            {
                TogglePanelCore(slot);
            }
            catch (Exception ex) when (IsMissingDependency(ex))
            {
                // WebView2 DLL이 빠진 경우는 패널을 처음 만들 때 드러난다.
                MarkStartupFailed(ex);
                if (slot.Form != null && slot.Form.IsShown) slot.Form.HidePanel();
                ToggleStartupErrorPanel(slot);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TogglePanelCore(ModuleSlot slot)
        {
            if (slot.Panel.IsVisible) slot.Panel.Hide();
            else slot.Panel.Show();
        }

        private void OnPanelVisibilityChanged(ModuleSlot slot, bool visible)
        {
            NppSession.SetCommandChecked(slot.ToggleCommand, visible);

            IFeatureModule module = slot.Module;
            if (module != null)
            {
                SafeCall.Run(module.Name + ".OnPanelVisibilityChanged", () => module.OnPanelVisibilityChanged(visible));
            }
        }

        // ── app.* 메시지 ─────────────────────────────────────────────────────

        /// <summary>app.init의 payload. Design Ref: workspace-chat §4.2</summary>
        private object InitPayload(ModuleSlot slot)
        {
            _lastTheme = ResolveTheme(_settings.Current);

            return new
            {
                panel = slot.Manifest.Name,
                theme = _lastTheme,
                language = UiText.Language,
                pluginName = PluginInfo.Name,
                version = PluginInfo.Version,
            };
        }

        private void OnSettingsChanged(PluginSettings settings)
        {
            SafeCall.Run("PluginRoot.OnSettingsChanged", () =>
            {
                SyncMenu(settings);
                HideUnavailablePanels();

                ForEachPanel(panel => panel.ApplyDevToolsSetting());
                PostThemeIfChanged();
            });

            ForEachModule("OnSettingsChanged", module => module.OnSettingsChanged(settings));
        }

        private void PostThemeIfChanged()
        {
            string theme = ResolveTheme(_settings.Current);
            if (theme == _lastTheme) return;

            _lastTheme = theme;
            // 아직 열지 않은 패널에는 보내지 않는다. 열릴 때 app.init이 테마를 싣고 간다.
            ForEachPanel(panel =>
            {
                if (panel.Router.IsReady) panel.Post("app.theme", new { theme });
            });
        }

        /// <summary>Design Ref: §4.3 테마 — "Notepad++ 따라가기"이면 Notepad++의 다크 모드를 따른다.</summary>
        private string ResolveTheme(PluginSettings settings)
        {
            bool dark = settings.Theme == ThemeMode.Dark ||
                        (settings.Theme == ThemeMode.FollowNpp && _host.IsDarkMode());
            return dark ? "dark" : "light";
        }

        // ── 메뉴 상태 ────────────────────────────────────────────────────────

        /// <summary>
        /// 메뉴를 현재 상태에 맞춘다: 모듈이 정한 체크 표시, AI 명령의 유무.
        /// Design Ref: workspace-chat §3.2 — AI가 꺼져 있으면 AI 모듈의 명령을 메뉴에서 뺀다.
        /// </summary>
        private void SyncMenu(PluginSettings settings)
        {
            if (!_menuReady) return;

            foreach (ModuleSlot slot in _slots)
            {
                foreach (KeyValuePair<string, bool> state in slot.Checked)
                {
                    int index;
                    if (slot.Commands.TryGetValue(state.Key, out index)) NppSession.SetCommandChecked(index, state.Value);
                }
            }
            SetAiCommandsVisible(settings.AiEnabled);
        }

        private void SetAiCommandsVisible(bool visible)
        {
            foreach (ModuleSlot slot in _slots)
            {
                if (!slot.Manifest.RequiresAi) continue;

                // 등록 순서대로 넣어야 제자리에 들어간다.
                foreach (int index in slot.Commands.Values.OrderBy(index => index))
                {
                    PluginMenu.SetCommandVisible(index, 0, visible);
                }
            }
        }

        /// <summary>쓸 수 없게 된 모듈의 패널이 열려 있으면 숨긴다. Design Ref: workspace-chat §4.5</summary>
        private void HideUnavailablePanels()
        {
            foreach (ModuleSlot slot in _slots)
            {
                if (slot.Panel != null && !IsAvailable(slot) && slot.Panel.IsVisible) slot.Panel.Hide();
            }
        }

        private void ShowSettings()
        {
            // [연결 확인]은 채팅 모듈의 공급자 묶음이 한다. 설정 창은 공급자를 모른다.
            var chat = _slots[1].Module as ChatModule;
            using (var dialog = new SettingsDialog(_settings.Current, chat != null ? chat.ConnectionProbe : null))
            {
                if (dialog.ShowDialog(new NppWindow()) != DialogResult.OK) return;
                _settings.Update(dialog.ApplyTo);
            }
        }

        private void ShowAbout()
        {
            MessageBox.Show(
                new NppWindow(),
                PluginInfo.Name + " " + PluginInfo.Version + "\r\n" +
                UiText.T("Notepad++용 Markdown 뷰어 + AI 채팅 플러그인\r\n\r\n", "Markdown viewer + AI chat plugin for Notepad++\r\n\r\n") +
                UiText.T("MarkdownViewer++ (Savas Ziplies, MIT)에서 출발했습니다.\r\n\r\n", "Based on MarkdownViewer++ (Savas Ziplies, MIT).\r\n\r\n") +
                UiText.T("사용한 라이브러리\r\n", "Libraries\r\n") +
                "  Markdig (BSD-2-Clause)\r\n" +
                "  highlight.js (BSD-3-Clause)\r\n" +
                "  Microsoft Edge WebView2 SDK (BSD-3-Clause)\r\n" +
                "  Newtonsoft.Json (MIT)\r\n" +
                "  NppCSharpPluginPack (Apache-2.0)\r\n" +
                UiText.T("라이선스 전문: ", "Licenses: ") + System.IO.Path.Combine(PluginInfo.PluginDirectory, "licenses") + "\r\n\r\n" +
                UiText.T("설정과 로그: ", "Settings and log: ") + _configDirectory,
                PluginInfo.Name + UiText.T(" 정보", " - About"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
