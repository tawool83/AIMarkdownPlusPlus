using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Localization;

namespace AIMarkdownPlusPlus.Infrastructure.Settings
{
    /// <summary>
    /// 설정 창. Design Ref: §5.1 — 디자이너 없이 코드로 만든 모달 WinForms 창이다.
    ///
    /// 쓰는 법: 현재 설정으로 만들고, ShowDialog가 OK를 돌려주면 ApplyTo로 설정에 옮긴다.
    /// 취소하면 아무것도 바뀌지 않는다. 설정 창에 없는 항목(DevToolsEnabled 등)은 건드리지 않는다.
    /// </summary>
    internal sealed class SettingsDialog : Form
    {
        private static string[] ThemeNames => new[]
        {
            UiText.T("Notepad++ 따라가기", "Follow Notepad++"),
            UiText.T("라이트", "Light"),
            UiText.T("다크", "Dark"),
        };

        private static string[] OrientationNames => new[]
        {
            UiText.T("세로", "Portrait"),
            UiText.T("가로", "Landscape"),
        };

        private static string[] MarginNames => new[]
        {
            UiText.T("왼쪽", "Left"),
            UiText.T("위", "Top"),
            UiText.T("오른쪽", "Right"),
            UiText.T("아래", "Bottom"),
        };

        /// <summary>언어 목록의 설정값. 이름(LanguageNames)과 같은 순서다.</summary>
        private static readonly string[] LanguageCodes = { UiText.Auto, UiText.Korean, UiText.EnglishCode };

        /// <summary>언어 이름은 번역하지 않는다. 그 언어를 쓰는 사람이 읽어야 한다.</summary>
        private static string[] LanguageNames => new[]
        {
            UiText.T("자동 (Windows 표시 언어)", "Automatic (Windows display language)"),
            "한국어",
            "English",
        };

        private readonly ComboBox _theme = NewDropDown();
        private readonly ComboBox _language = NewDropDown();
        private readonly CheckBox _syncScroll = NewCheckBox(UiText.T("스크롤 동기화", "Synchronize scrolling"));
        private readonly TextBox _extensions = new TextBox { Width = 260 };
        private readonly CheckBox _includeNewFiles = NewCheckBox(UiText.T("저장 전 새 문서도 미리보기", "Preview new documents before they are saved"));
        private readonly CheckBox _remoteImages = NewCheckBox(UiText.T("원격 이미지 표시", "Show remote images"));
        private readonly TextBox _customCss = new TextBox
        {
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            Font = new Font("Consolas", 9F),
            Size = new Size(380, 150),
        };

        private readonly ComboBox _orientation = NewDropDown();
        private readonly ComboBox _pageSize = NewDropDown();
        private readonly NumericUpDown[] _margins = new NumericUpDown[4];
        private readonly CheckBox _openPdf = NewCheckBox(UiText.T("PDF를 내보낸 뒤 열기", "Open the PDF after exporting"));
        private readonly CheckBox _openHtml = NewCheckBox(UiText.T("HTML을 내보낸 뒤 열기", "Open the HTML after exporting"));

        private readonly CheckBox _aiEnabled = NewCheckBox(UiText.T("AI 기능 사용", "Enable AI features"));
        private readonly ComboBox _provider = NewDropDown();
        private readonly List<string> _providerNames = new List<string>();

        // 모델은 목록에서 고르거나 직접 적는다. 목록은 [연결 확인]이 채운다.
        private readonly ComboBox _claudeModel = NewEditableList();
        private readonly TextBox _openAiBaseUrl = new TextBox { Width = 260 };
        private readonly ComboBox _openAiModel = NewEditableList();
        private readonly TextBox _toolExtensions = new TextBox { Width = 260 };
        private readonly NumericUpDown _toolReadLines = new NumericUpDown
        {
            Minimum = PluginSettings.MinToolReadLines,
            Maximum = PluginSettings.MaxToolReadLines,
            Increment = 100,
            ThousandsSeparator = true,
            Width = 90,
        };

        // 저장된 키는 보여주지 않는다. 새로 입력한 값이 있을 때만 바꾼다. Design Ref: workspace-chat §14.6
        private readonly KeyField _claudeKey = new KeyField(PluginSettings.ClaudeProviderName);
        private readonly KeyField _openAiKey = new KeyField(PluginSettings.OpenAiProviderName);

        private readonly Button _check = new Button { Text = UiText.T("연결 확인", "Check connection"), AutoSize = true };
        private readonly Label _checkStatus = new Label { AutoSize = true, MaximumSize = new Size(320, 0) };
        private readonly IAiConnectionProbe _probe;
        private CancellationTokenSource _checkCancellation;

        // 공급자마다 보이는 줄. 고른 공급자의 줄만 보인다.
        private readonly List<Control> _claudeRows = new List<Control>();
        private readonly List<Control> _openAiRows = new List<Control>();
        private readonly List<Control> _checkRows = new List<Control>();
        private bool _openAiRowsShown;   // 창을 띄우기 전에는 Control.Visible이 늘 false라 따로 둔다

        /// <summary>API 키 입력란 하나. 저장된 키는 보여주지 않고, 상태 글과 [지우기]만 있다.</summary>
        private sealed class KeyField
        {
            public KeyField(string provider)
            {
                Provider = provider;
                Clear.Click += (sender, e) => ClearStored();
                Box.TextChanged += (sender, e) =>
                {
                    // 새 키를 적기 시작하면 [지우기]는 없던 일로 한다.
                    if (Box.Text.Length > 0 && Cleared)
                    {
                        Cleared = false;
                        ShowStatus();
                    }
                };
                Box.Margin = new Padding(0, 1, 6, 0);
                Clear.Margin = new Padding(0);
                Row.Controls.Add(Box);
                Row.Controls.Add(Clear);
            }

            public string Provider { get; }

            /// <summary>저장된 키가 없을 때의 글. OpenAI 호환은 키 없이도 쓴다.</summary>
            public string EmptyText => Provider == PluginSettings.OpenAiProviderName
                ? UiText.T("저장된 키 없음 (Ollama, LM Studio는 키 없이 씁니다)", "No key stored (Ollama and LM Studio need none)")
                : UiText.T("저장된 키 없음", "No key stored");

            public TextBox Box { get; } = new TextBox { Width = 260, UseSystemPasswordChar = true };
            public Label Status { get; } = new Label { AutoSize = true, ForeColor = SystemColors.GrayText };
            public Button Clear { get; } = new Button { Text = UiText.T("지우기", "Clear"), AutoSize = true };
            public FlowLayoutPanel Row { get; } = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            public string StoredCipher { get; private set; }
            public bool Cleared { get; private set; }

            public void Load(PluginSettings settings)
            {
                string stored;
                StoredCipher = settings.ProtectedKeys != null && settings.ProtectedKeys.TryGetValue(Provider, out stored) &&
                               !string.IsNullOrEmpty(stored) ? stored : null;
                ShowStatus();
            }

            public void ClearStored()
            {
                Cleared = true;
                Box.Text = "";
                ShowStatus();
            }

            /// <summary>[연결 확인]에 쓸 저장된 키. 지우기로 했으면 없다.</summary>
            public string EffectiveStored => Cleared ? null : StoredCipher;

            public void ApplyTo(PluginSettings settings)
            {
                string key = Box.Text.Trim();
                if (key.Length > 0)
                {
                    settings.ProtectedKeys[Provider] = SecretProtector.Protect(key);
                }
                else if (Cleared)
                {
                    settings.ProtectedKeys.Remove(Provider);
                }
            }

            private void ShowStatus()
            {
                bool stored = StoredCipher != null && !Cleared;
                Status.Text = stored
                    ? UiText.T("저장됨 (바꾸려면 새 키를 입력하세요)", "Stored (type a new key to replace it)")
                    : Cleared && StoredCipher != null
                        ? UiText.T("확인을 누르면 저장된 키를 지웁니다", "The stored key is removed when you press OK")
                        : EmptyText;
                Clear.Enabled = stored;
            }
        }

        /// <param name="probe">[연결 확인]. 없으면 버튼을 보이지 않는다.</param>
        public SettingsDialog(PluginSettings current, IAiConnectionProbe probe = null)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));
            _probe = probe;

            Text = PluginInfo.Name + UiText.T(" 설정", " Settings");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);

            _theme.Items.AddRange(ThemeNames);
            _language.Items.AddRange(LanguageNames);
            _orientation.Items.AddRange(OrientationNames);
            foreach (object size in Enum.GetValues(typeof(PdfPageSize))) _pageSize.Items.Add(size.ToString());
            for (int i = 0; i < _margins.Length; i++)
            {
                _margins[i] = new NumericUpDown { Minimum = 0, Maximum = 100, Width = 56 };
            }

            var tabs = new TabControl { Size = new Size(560, 470), Margin = new Padding(0, 0, 0, 8) };
            tabs.TabPages.Add(BuildGeneralPage());
            tabs.TabPages.Add(BuildExportPage());
            tabs.TabPages.Add(BuildAiPage());

            var ok = new Button { Text = UiText.T("확인", "OK"), DialogResult = DialogResult.OK, Size = new Size(84, 26) };
            var cancel = new Button { Text = UiText.T("취소", "Cancel"), DialogResult = DialogResult.Cancel, Size = new Size(84, 26) };
            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);

            var layout = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 2,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
            };
            layout.Controls.Add(tabs, 0, 0);
            layout.Controls.Add(buttons, 0, 1);
            Controls.Add(layout);

            AcceptButton = ok;
            CancelButton = cancel;

            Fill(current);
            FormClosed += (sender, e) => CancelCheck();
        }

        /// <summary>창의 값을 설정에 옮긴다. ISettingsStore.Update 안에서 부른다.</summary>
        public void ApplyTo(PluginSettings settings)
        {
            settings.Theme = (ThemeMode)Math.Max(_theme.SelectedIndex, 0);
            settings.UiLanguage = LanguageCodes[Math.Max(_language.SelectedIndex, 0)];
            settings.SyncScroll = _syncScroll.Checked;
            settings.FileExtensions = _extensions.Text.Trim();
            settings.IncludeNewFiles = _includeNewFiles.Checked;
            settings.AllowRemoteImages = _remoteImages.Checked;
            settings.CustomCss = _customCss.Text.Replace("\r\n", "\n");

            settings.PdfOrientation = (PdfOrientation)Math.Max(_orientation.SelectedIndex, 0);
            settings.PdfPageSize = (PdfPageSize)Enum.Parse(typeof(PdfPageSize), (string)_pageSize.SelectedItem);
            var margins = new int[_margins.Length];
            for (int i = 0; i < margins.Length; i++) margins[i] = (int)_margins[i].Value;
            settings.PdfMarginsMm = margins;
            settings.OpenPdfAfterExport = _openPdf.Checked;
            settings.OpenHtmlAfterExport = _openHtml.Checked;

            settings.AiEnabled = _aiEnabled.Checked;
            settings.AiProvider = SelectedProvider;
            settings.ClaudeModel = _claudeModel.Text.Trim();
            settings.OpenAiBaseUrl = _openAiBaseUrl.Text.Trim();
            settings.OpenAiModel = _openAiModel.Text.Trim();
            settings.ToolFileExtensions = string.IsNullOrWhiteSpace(_toolExtensions.Text)
                ? PluginSettings.DefaultToolFileExtensions
                : _toolExtensions.Text.Trim();
            settings.ToolReadLines = (int)_toolReadLines.Value;
            _claudeKey.ApplyTo(settings);
            _openAiKey.ApplyTo(settings);
        }

        private string SelectedProvider => _providerNames[Math.Max(_provider.SelectedIndex, 0)];

        /// <summary>테스트용: 키 입력란에 값을 넣는다.</summary>
        internal void TypeClaudeKey(string key)
        {
            _claudeKey.Box.Text = key;
        }

        /// <summary>테스트용: [지우기]를 누른다.</summary>
        internal void ClearClaudeKey()
        {
            _claudeKey.ClearStored();
        }

        /// <summary>테스트용: 공급자를 고른다.</summary>
        internal void SelectProvider(string name)
        {
            _provider.SelectedIndex = _providerNames.IndexOf(name);
        }

        /// <summary>테스트용: OpenAI 호환의 엔드포인트와 키를 적는다.</summary>
        internal void TypeOpenAi(string baseUrl, string key)
        {
            _openAiBaseUrl.Text = baseUrl;
            _openAiKey.Box.Text = key ?? "";
        }

        /// <summary>테스트용: 모델 칸의 목록과 글.</summary>
        internal IReadOnlyList<string> ModelChoices => CurrentModelBox.Items.Cast<string>().ToArray();

        internal string ModelText => CurrentModelBox.Text;

        /// <summary>테스트용: 한 번에 읽을 줄 수.</summary>
        internal decimal ToolReadLinesValue
        {
            get { return _toolReadLines.Value; }
            set { _toolReadLines.Value = value; }
        }

        /// <summary>테스트용: 고른 화면 언어("auto", "ko", "en").</summary>
        internal string LanguageValue
        {
            get { return LanguageCodes[Math.Max(_language.SelectedIndex, 0)]; }
            set { _language.SelectedIndex = Math.Max(Array.IndexOf(LanguageCodes, value), 0); }
        }

        /// <summary>테스트용: AI가 읽을 확장자 입력란.</summary>
        internal string ToolExtensionsText
        {
            get { return _toolExtensions.Text; }
            set { _toolExtensions.Text = value; }
        }

        internal string CheckStatus => _checkStatus.Text;

        /// <summary>고른 공급자의 줄만 보이는가(테스트용).</summary>
        internal bool IsOpenAiVisible => _openAiRowsShown;

        private ComboBox CurrentModelBox => SelectedProvider == PluginSettings.OpenAiProviderName ? _openAiModel : _claudeModel;

        /// <summary>
        /// [연결 확인]: 아직 저장하지 않은 값으로 모델 목록을 불러 본다. 성공하면 모델 칸의 목록을 채운다.
        /// 적어 둔 모델은 지우지 않는다. 비어 있으면 첫 모델을 넣는다. Design Ref: workspace-chat §14.5, §14.6
        /// </summary>
        internal async Task CheckConnectionAsync()
        {
            if (_probe == null) return;

            CancelCheck();
            var cancellation = new CancellationTokenSource();
            _checkCancellation = cancellation;

            string provider = SelectedProvider;
            KeyField keyField = provider == PluginSettings.OpenAiProviderName ? _openAiKey : _claudeKey;
            ComboBox models = CurrentModelBox;
            var info = new AiConnectionInfo
            {
                Provider = provider,
                BaseUrl = _openAiBaseUrl.Text.Trim(),
                TypedKey = keyField.Box.Text.Trim(),
                StoredKey = keyField.EffectiveStored,
            };

            _check.Enabled = false;
            ShowCheck(UiText.T("확인하는 중…", "Checking…"), null);

            AiConnectionResult result;
            try
            {
                result = await _probe.CheckAsync(info, cancellation.Token);
            }
            catch (Exception ex)
            {
                Logger.Error("Connection check failed unexpectedly", ex);
                result = new AiConnectionResult
                {
                    Message = UiText.T(
                        "확인하지 못했습니다. 자세한 내용은 로그를 확인해 주세요.",
                        "The check did not finish. See the log for details."),
                };
            }

            if (IsDisposed || cancellation.IsCancellationRequested) return;
            _checkCancellation = null;
            cancellation.Dispose();
            _check.Enabled = true;
            ShowCheck(result.Message, result.Ok);

            if (!result.Ok) return;
            string typed = models.Text;
            models.Items.Clear();
            foreach (string id in result.Models) models.Items.Add(id);
            models.Text = typed.Length > 0 || result.Models.Count == 0 ? typed : result.Models[0];
        }

        private void ShowCheck(string message, bool? ok)
        {
            _checkStatus.Text = message ?? "";
            _checkStatus.ForeColor = ok == true ? Color.FromArgb(0x1a, 0x7f, 0x37) : ok == false ? Color.FromArgb(0xcf, 0x22, 0x2e) : SystemColors.GrayText;
        }

        private void CancelCheck()
        {
            CancellationTokenSource cancellation = _checkCancellation;
            _checkCancellation = null;
            if (cancellation != null) cancellation.Cancel();
            _check.Enabled = true;
        }

        /// <summary>고른 공급자의 줄만 보인다. 공급자를 바꾸면 앞의 확인 결과는 지운다.</summary>
        private void ShowProviderRows()
        {
            string provider = SelectedProvider;
            foreach (Control control in _claudeRows) control.Visible = provider == PluginSettings.ClaudeProviderName;
            _openAiRowsShown = provider == PluginSettings.OpenAiProviderName;
            foreach (Control control in _openAiRows) control.Visible = _openAiRowsShown;
            bool known = provider == PluginSettings.ClaudeProviderName || provider == PluginSettings.OpenAiProviderName;
            foreach (Control control in _checkRows) control.Visible = known && _probe != null;
            CancelCheck();
            ShowCheck("", null);
        }

        /// <summary>테스트용: 창에 있는 모든 글. 저장된 키가 보이지 않는지 확인한다.</summary>
        internal string VisibleText()
        {
            var text = new System.Text.StringBuilder();
            CollectText(this, text);
            return text.ToString();
        }

        private static void CollectText(Control control, System.Text.StringBuilder text)
        {
            text.Append(control.Text).Append('\n');
            foreach (Control child in control.Controls) CollectText(child, text);
        }

        private void Fill(PluginSettings settings)
        {
            _theme.SelectedIndex = (int)settings.Theme;
            _language.SelectedIndex = Math.Max(Array.IndexOf(LanguageCodes, settings.UiLanguage ?? UiText.Auto), 0);
            _syncScroll.Checked = settings.SyncScroll;
            _extensions.Text = settings.FileExtensions ?? "";
            _includeNewFiles.Checked = settings.IncludeNewFiles;
            _remoteImages.Checked = settings.AllowRemoteImages;
            // 여러 줄 입력란은 CRLF만 줄바꿈으로 보여준다.
            _customCss.Text = (settings.CustomCss ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");

            _orientation.SelectedIndex = (int)settings.PdfOrientation;
            _pageSize.SelectedItem = settings.PdfPageSize.ToString();
            for (int i = 0; i < _margins.Length; i++)
            {
                int value = settings.PdfMarginsMm != null && settings.PdfMarginsMm.Length == _margins.Length
                    ? settings.PdfMarginsMm[i]
                    : 5;
                _margins[i].Value = Math.Max(_margins[i].Minimum, Math.Min(_margins[i].Maximum, value));
            }
            _openPdf.Checked = settings.OpenPdfAfterExport;
            _openHtml.Checked = settings.OpenHtmlAfterExport;

            _aiEnabled.Checked = settings.AiEnabled;

            _providerNames.Add("");
            _provider.Items.Add(UiText.T("선택 안 함", "None"));
            _providerNames.Add(PluginSettings.ClaudeProviderName);
            _provider.Items.Add("Claude (Anthropic)");
            _providerNames.Add(PluginSettings.OpenAiProviderName);
            _provider.Items.Add(UiText.T("OpenAI 호환 (Ollama, LM Studio, OpenAI)", "OpenAI-compatible (Ollama, LM Studio, OpenAI)"));
            string provider = settings.AiProvider ?? "";
            if (!_providerNames.Contains(provider))
            {
                // 이 창이 모르는 값(설정 파일을 직접 고친 경우)도 지우지 않고 그대로 둔다.
                _providerNames.Add(provider);
                _provider.Items.Add(provider);
            }
            _provider.SelectedIndex = _providerNames.IndexOf(provider);

            _claudeModel.Text = settings.ClaudeModel ?? "";
            _openAiBaseUrl.Text = string.IsNullOrEmpty(settings.OpenAiBaseUrl) ? PluginSettings.DefaultOpenAiBaseUrl : settings.OpenAiBaseUrl;
            _openAiModel.Text = settings.OpenAiModel ?? "";
            _toolExtensions.Text = string.IsNullOrWhiteSpace(settings.ToolFileExtensions) ? PluginSettings.DefaultToolFileExtensions : settings.ToolFileExtensions;
            int readLines = settings.ToolReadLines <= 0 ? PluginSettings.DefaultToolReadLines : settings.ToolReadLines;
            _toolReadLines.Value = Math.Max(_toolReadLines.Minimum, Math.Min(_toolReadLines.Maximum, readLines));
            _claudeKey.Load(settings);
            _openAiKey.Load(settings);

            _provider.SelectedIndexChanged += (sender, e) => ShowProviderRows();
            ShowProviderRows();
        }

        // ── 화면 구성 ────────────────────────────────────────────────────────

        private TabPage BuildGeneralPage()
        {
            TableLayoutPanel grid = NewGrid();
            AddRow(grid, UiText.T("테마", "Theme"), _theme);
            AddRow(grid, UiText.T("언어", "Language"), _language);
            AddRow(grid, null, NewHint(UiText.T(
                "Notepad++를 다시 시작하면 적용됩니다 (메뉴 이름이 시작할 때 정해집니다).",
                "Takes effect after you restart Notepad++ (menu names are set at startup).")));
            AddRow(grid, null, _syncScroll);
            AddRow(grid, UiText.T("미리보기할 확장자", "Extensions to preview"), _extensions);
            AddRow(grid, null, NewHint(UiText.T(
                "쉼표로 구분합니다 (예: md, markdown). 비워 두면 모든 파일을 미리보기합니다.",
                "Separate them with commas (for example: md, markdown). Leave it empty to preview every file.")));
            AddRow(grid, null, _includeNewFiles);
            AddRow(grid, null, _remoteImages);
            AddRow(grid, null, NewHint(UiText.T(
                "켜면 문서의 http, https 이미지를 인터넷에서 받아 옵니다. 꺼 두면 외부로 나가는 요청이 없습니다.",
                "When on, http and https images in the document are fetched from the internet. When off, nothing leaves this PC.")));
            AddRow(grid, UiText.T("사용자 CSS", "Custom CSS"), _customCss);
            return NewPage(UiText.T("일반", "General"), grid);
        }

        private TabPage BuildExportPage()
        {
            var margins = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            for (int i = 0; i < _margins.Length; i++)
            {
                margins.Controls.Add(new Label
                {
                    Text = MarginNames[i],
                    AutoSize = true,
                    Margin = new Padding(i == 0 ? 0 : 8, 6, 2, 0),
                });
                margins.Controls.Add(_margins[i]);
            }

            TableLayoutPanel grid = NewGrid();
            AddRow(grid, UiText.T("PDF 방향", "PDF orientation"), _orientation);
            AddRow(grid, UiText.T("PDF 용지", "PDF paper size"), _pageSize);
            AddRow(grid, UiText.T("PDF 여백 (mm)", "PDF margins (mm)"), margins);
            AddRow(grid, null, _openPdf);
            AddRow(grid, null, _openHtml);
            return NewPage(UiText.T("내보내기", "Export"), grid);
        }

        private TabPage BuildAiPage()
        {
            TableLayoutPanel grid = NewGrid();
            AddRow(grid, null, _aiEnabled);
            AddRow(grid, null, NewHint(UiText.T(
                "켜면 채팅 패널과 작업 폴더 메뉴가 생깁니다.\r\n" +
                "작업 폴더는 자주 바뀌므로 여기에 두지 않습니다. 플러그인 메뉴나 채팅 패널에서 지정합니다.",
                "When on, the chat panel and the work folder menu commands appear.\r\n" +
                "The work folder changes often, so it is not set here. Set it from the plugin menu or the chat panel.")));

            AddRow(grid, UiText.T("AI 공급자", "AI provider"), _provider);

            // Claude
            AddRow(grid, UiText.T("API 키", "API key"), _claudeKey.Row, _claudeRows);
            AddRow(grid, null, _claudeKey.Status, _claudeRows);
            AddRow(grid, UiText.T("모델", "Model"), _claudeModel, _claudeRows);
            AddRow(grid, null, NewHint(UiText.T(
                "기본 " + PluginSettings.DefaultClaudeModel + ". [연결 확인]으로 목록을 불러 고를 수 있습니다.",
                "Default: " + PluginSettings.DefaultClaudeModel + ". Use [Check connection] to load the list and pick one.")), _claudeRows);

            // OpenAI 호환
            AddRow(grid, UiText.T("엔드포인트", "Endpoint"), _openAiBaseUrl, _openAiRows);
            AddRow(grid, null, NewHint(UiText.T(
                "/v1까지 적습니다. LM Studio는 :1234/v1, OpenAI는 https://api.openai.com/v1",
                "Include /v1. LM Studio uses :1234/v1, OpenAI uses https://api.openai.com/v1")), _openAiRows);
            AddRow(grid, UiText.T("API 키", "API key"), _openAiKey.Row, _openAiRows);
            AddRow(grid, null, _openAiKey.Status, _openAiRows);
            AddRow(grid, UiText.T("모델", "Model"), _openAiModel, _openAiRows);
            AddRow(grid, null, NewHint(UiText.T(
                "Ollama는 `ollama pull 모델이름`으로 먼저 받아 둡니다.",
                "With Ollama, pull the model first: `ollama pull <model>`.")), _openAiRows);

            _check.Click += async (sender, e) => await CheckConnectionAsync();
            var checkRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0), WrapContents = false };
            _check.Margin = new Padding(0, 0, 8, 0);
            _checkStatus.Margin = new Padding(0, 6, 0, 0);
            checkRow.Controls.Add(_check);
            checkRow.Controls.Add(_checkStatus);
            AddRow(grid, null, checkRow, _checkRows);

            AddRow(grid, UiText.T("AI가 읽을 확장자", "Extensions the AI may read"), _toolExtensions);
            AddRow(grid, null, NewHint(UiText.T(
                "작업 폴더에서 AI가 찾아보고 읽을 파일입니다. 쉼표로 구분합니다.\r\n비우면 기본값(" + PluginSettings.DefaultToolFileExtensions + ")을 씁니다.",
                "The files the AI may search and read in the work folder. Separate them with commas.\r\nLeave it empty to use the default (" + PluginSettings.DefaultToolFileExtensions + ").")));
            AddRow(grid, UiText.T("한 번에 읽을 줄 수", "Lines read at a time"), _toolReadLines);
            AddRow(grid, null, NewHint(UiText.T(
                "기본 " + PluginSettings.DefaultToolReadLines.ToString("N0") + "줄. 더 긴 파일은 AI가 이어서 읽습니다. 크게 하면 한 번에 보내는 내용이 늘어 요금도 늘어납니다.",
                "Default: " + PluginSettings.DefaultToolReadLines.ToString("N0") + " lines. The AI reads longer files in further steps. A larger value sends more at once, which costs more.")));

            AddRow(grid, null, NewHint(UiText.T(
                "키는 이 PC의 Windows 계정으로 암호화해 저장하고 다시 보여주지 않습니다. 다른 PC에서는 다시 입력해야 합니다.\r\n" +
                "질문과 붙인 내용은 고른 서버로 전송됩니다. localhost 서버는 이 PC 밖으로 나가지 않습니다.",
                "Keys are encrypted with this PC's Windows account and never shown again. On another PC you have to type them again.\r\n" +
                "Your questions and whatever you attach are sent to the server you chose. A localhost server never leaves this PC.")));
            return NewPage("AI", grid);
        }

        private static TabPage NewPage(string title, Control content)
        {
            // 공급자마다 줄 수가 달라 넘치면 내려 볼 수 있게 한다.
            var page = new TabPage(title) { Padding = new Padding(10), UseVisualStyleBackColor = true, AutoScroll = true };
            page.Controls.Add(content);
            return page;
        }

        private static TableLayoutPanel NewGrid()
        {
            var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return grid;
        }

        /// <param name="group">이 줄(이름표와 칸)을 함께 보이고 숨길 묶음. 없으면 늘 보인다.</param>
        private static void AddRow(TableLayoutPanel grid, string label, Control control, List<Control> group = null)
        {
            int row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            if (label != null)
            {
                var name = new Label { Text = label, AutoSize = true, Margin = new Padding(0, 7, 10, 0) };
                grid.Controls.Add(name, 0, row);
                if (group != null) group.Add(name);
            }
            control.Margin = new Padding(0, 3, 0, 5);
            grid.Controls.Add(control, 1, row);
            if (group != null) group.Add(control);
        }

        private static ComboBox NewEditableList()
        {
            return new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 260 };
        }

        private static ComboBox NewDropDown()
        {
            return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
        }

        private static CheckBox NewCheckBox(string text)
        {
            return new CheckBox { Text = text, AutoSize = true };
        }

        private static Label NewHint(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                MaximumSize = new Size(320, 0),
                ForeColor = SystemColors.GrayText,
            };
        }
    }
}
