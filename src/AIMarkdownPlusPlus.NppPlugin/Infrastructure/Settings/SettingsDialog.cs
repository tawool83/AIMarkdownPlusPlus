using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using AIMarkdownPlusPlus.Infrastructure.Hosting;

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
        private static readonly string[] ThemeNames = { "Notepad++ 따라가기", "라이트", "다크" };
        private static readonly string[] OrientationNames = { "세로", "가로" };
        private static readonly string[] MarginNames = { "왼쪽", "위", "오른쪽", "아래" };

        private readonly ComboBox _theme = NewDropDown();
        private readonly CheckBox _syncScroll = NewCheckBox("스크롤 동기화");
        private readonly TextBox _extensions = new TextBox { Width = 260 };
        private readonly CheckBox _includeNewFiles = NewCheckBox("저장 전 새 문서도 미리보기");
        private readonly CheckBox _remoteImages = NewCheckBox("원격 이미지 표시");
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
        private readonly CheckBox _openPdf = NewCheckBox("PDF를 내보낸 뒤 열기");
        private readonly CheckBox _openHtml = NewCheckBox("HTML을 내보낸 뒤 열기");

        private readonly CheckBox _aiEnabled = NewCheckBox("AI 기능 사용");
        private readonly ComboBox _provider = NewDropDown();
        private readonly TextBox _claudeModel = new TextBox { Width = 260 };

        // 저장된 키는 보여주지 않는다. 새로 입력한 값이 있을 때만 바꾼다. Design Ref: workspace-chat §14.6
        private readonly TextBox _claudeKey = new TextBox { Width = 260, UseSystemPasswordChar = true };
        private readonly Label _claudeKeyStatus = new Label { AutoSize = true, ForeColor = SystemColors.GrayText };
        private readonly Button _clearClaudeKey = new Button { Text = "지우기", AutoSize = true };
        private readonly List<string> _providerNames = new List<string>();
        private bool _claudeKeyStored;
        private bool _claudeKeyCleared;

        public SettingsDialog(PluginSettings current)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));

            Text = PluginInfo.Name + " 설정";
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
            _orientation.Items.AddRange(OrientationNames);
            foreach (object size in Enum.GetValues(typeof(PdfPageSize))) _pageSize.Items.Add(size.ToString());
            for (int i = 0; i < _margins.Length; i++)
            {
                _margins[i] = new NumericUpDown { Minimum = 0, Maximum = 100, Width = 56 };
            }

            var tabs = new TabControl { Size = new Size(530, 410), Margin = new Padding(0, 0, 0, 8) };
            tabs.TabPages.Add(BuildGeneralPage());
            tabs.TabPages.Add(BuildExportPage());
            tabs.TabPages.Add(BuildAiPage());

            var ok = new Button { Text = "확인", DialogResult = DialogResult.OK, Size = new Size(84, 26) };
            var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Size = new Size(84, 26) };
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
        }

        /// <summary>창의 값을 설정에 옮긴다. ISettingsStore.Update 안에서 부른다.</summary>
        public void ApplyTo(PluginSettings settings)
        {
            settings.Theme = (ThemeMode)Math.Max(_theme.SelectedIndex, 0);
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
            settings.AiProvider = _providerNames[Math.Max(_provider.SelectedIndex, 0)];
            settings.ClaudeModel = _claudeModel.Text.Trim();

            string key = _claudeKey.Text.Trim();
            if (key.Length > 0)
            {
                settings.ProtectedKeys[PluginSettings.ClaudeProviderName] = SecretProtector.Protect(key);
            }
            else if (_claudeKeyCleared)
            {
                settings.ProtectedKeys.Remove(PluginSettings.ClaudeProviderName);
            }
        }

        /// <summary>테스트용: 키 입력란에 값을 넣는다.</summary>
        internal void TypeClaudeKey(string key)
        {
            _claudeKey.Text = key;
        }

        /// <summary>테스트용: [지우기]를 누른다.</summary>
        internal void ClearClaudeKey()
        {
            _claudeKeyCleared = true;
            _claudeKey.Text = "";
            ShowKeyStatus();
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

        private void ShowKeyStatus()
        {
            bool stored = _claudeKeyStored && !_claudeKeyCleared;
            _claudeKeyStatus.Text = stored
                ? "저장됨 (바꾸려면 새 키를 입력하세요)"
                : _claudeKeyCleared && _claudeKeyStored ? "확인을 누르면 저장된 키를 지웁니다" : "저장된 키 없음";
            _clearClaudeKey.Enabled = stored;
        }

        private void Fill(PluginSettings settings)
        {
            _theme.SelectedIndex = (int)settings.Theme;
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
            _provider.Items.Add("선택 안 함");
            _providerNames.Add(PluginSettings.ClaudeProviderName);
            _provider.Items.Add("Claude (Anthropic)");
            string provider = settings.AiProvider ?? "";
            if (!_providerNames.Contains(provider))
            {
                // 이 창이 모르는 값(설정 파일을 직접 고친 경우)도 지우지 않고 그대로 둔다.
                _providerNames.Add(provider);
                _provider.Items.Add(provider);
            }
            _provider.SelectedIndex = _providerNames.IndexOf(provider);

            _claudeModel.Text = settings.ClaudeModel ?? "";
            string stored;
            _claudeKeyStored = settings.ProtectedKeys != null &&
                               settings.ProtectedKeys.TryGetValue(PluginSettings.ClaudeProviderName, out stored) &&
                               !string.IsNullOrEmpty(stored);
            ShowKeyStatus();
        }

        // ── 화면 구성 ────────────────────────────────────────────────────────

        private TabPage BuildGeneralPage()
        {
            TableLayoutPanel grid = NewGrid();
            AddRow(grid, "테마", _theme);
            AddRow(grid, null, _syncScroll);
            AddRow(grid, "미리보기할 확장자", _extensions);
            AddRow(grid, null, NewHint("쉼표로 구분합니다 (예: md, markdown). 비워 두면 모든 파일을 미리보기합니다."));
            AddRow(grid, null, _includeNewFiles);
            AddRow(grid, null, _remoteImages);
            AddRow(grid, null, NewHint("켜면 문서의 http, https 이미지를 인터넷에서 받아 옵니다. 꺼 두면 외부로 나가는 요청이 없습니다."));
            AddRow(grid, "사용자 CSS", _customCss);
            return NewPage("일반", grid);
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
            AddRow(grid, "PDF 방향", _orientation);
            AddRow(grid, "PDF 용지", _pageSize);
            AddRow(grid, "PDF 여백 (mm)", margins);
            AddRow(grid, null, _openPdf);
            AddRow(grid, null, _openHtml);
            return NewPage("내보내기", grid);
        }

        private TabPage BuildAiPage()
        {
            TableLayoutPanel grid = NewGrid();
            AddRow(grid, null, _aiEnabled);
            AddRow(grid, null, NewHint(
                "켜면 채팅 패널과 작업 폴더 메뉴가 생깁니다.\r\n" +
                "작업 폴더는 자주 바뀌므로 여기에 두지 않습니다. 플러그인 메뉴나 채팅 패널에서 지정합니다."));

            AddRow(grid, "AI 공급자", _provider);
            AddRow(grid, "Claude 모델", _claudeModel);
            AddRow(grid, null, NewHint("모델 ID를 적습니다 (예: " + PluginSettings.DefaultClaudeModel + ")."));

            _clearClaudeKey.Click += (sender, e) => ClearClaudeKey();
            _claudeKey.TextChanged += (sender, e) =>
            {
                // 새 키를 적기 시작하면 [지우기]는 없던 일로 한다.
                if (_claudeKey.Text.Length > 0 && _claudeKeyCleared)
                {
                    _claudeKeyCleared = false;
                    ShowKeyStatus();
                }
            };
            var keyRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            _claudeKey.Margin = new Padding(0, 1, 6, 0);
            _clearClaudeKey.Margin = new Padding(0);
            keyRow.Controls.Add(_claudeKey);
            keyRow.Controls.Add(_clearClaudeKey);
            AddRow(grid, "Claude API 키", keyRow);
            AddRow(grid, null, _claudeKeyStatus);
            AddRow(grid, null, NewHint(
                "키는 이 PC의 Windows 계정으로 암호화해 저장합니다. 저장한 키는 다시 보여주지 않고, " +
                "설정 파일을 다른 PC로 옮기면 키를 다시 입력해야 합니다.\r\n" +
                "질문과 함께 붙인 내용은 고른 공급자의 서버로 전송됩니다."));
            return NewPage("AI", grid);
        }

        private static TabPage NewPage(string title, Control content)
        {
            var page = new TabPage(title) { Padding = new Padding(10), UseVisualStyleBackColor = true };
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

        private static void AddRow(TableLayoutPanel grid, string label, Control control)
        {
            int row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            if (label != null)
            {
                grid.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 7, 10, 0) }, 0, row);
            }
            control.Margin = new Padding(0, 3, 0, 5);
            grid.Controls.Add(control, 1, row);
        }

        private static ComboBox NewDropDown()
        {
            return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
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
