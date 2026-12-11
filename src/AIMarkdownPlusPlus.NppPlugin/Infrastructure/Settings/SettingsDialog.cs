using System;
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
        private readonly TextBox _workFolder = new TextBox { Width = 290 };
        private readonly Button _browseWorkFolder = new Button { Text = "찾아보기...", AutoSize = true };
        private readonly Func<string, string> _validateWorkFolder;
        private readonly TabControl _tabs;
        private TabPage _aiPage;

        /// <param name="validateWorkFolder">
        /// 작업 폴더 경로를 검사한다. 쓸 수 없으면 이유를, 괜찮으면 null을 돌려준다.
        /// 경로 규칙은 Core에 있고 이 창은 Core를 모르므로 밖에서 받는다.
        /// </param>
        public SettingsDialog(PluginSettings current, Func<string, string> validateWorkFolder = null)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));
            _validateWorkFolder = validateWorkFolder;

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
            _tabs = tabs;
            tabs.TabPages.Add(BuildGeneralPage());
            tabs.TabPages.Add(BuildExportPage());
            tabs.TabPages.Add(BuildAiPage());

            _aiEnabled.CheckedChanged += (sender, e) => SyncAiControls();
            _browseWorkFolder.Click += (sender, e) => BrowseWorkFolder();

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
            settings.WorkFolder = _workFolder.Text.Trim();
        }

        /// <summary>확인을 눌렀을 때 작업 폴더가 쓸 수 없는 경로면 창을 닫지 않고 이유를 보여준다.</summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (DialogResult == DialogResult.OK)
            {
                string problem = WorkFolderProblem();
                if (problem != null)
                {
                    e.Cancel = true;
                    _tabs.SelectedTab = _aiPage;
                    MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _workFolder.Focus();
                }
            }

            base.OnFormClosing(e);
        }

        /// <summary>작업 폴더 입력값의 문제. 없으면 null. 빈 값은 "지정 안 함"이라 문제가 아니다.</summary>
        internal string WorkFolderProblem()
        {
            // AI가 꺼져 있으면 이 칸은 고칠 수 없다. 고칠 수 없는 칸으로 창을 막지 않는다.
            if (!_aiEnabled.Checked) return null;

            string folder = _workFolder.Text.Trim();
            if (folder.Length == 0 || _validateWorkFolder == null) return null;

            return _validateWorkFolder(folder);
        }

        private void SyncAiControls()
        {
            _workFolder.Enabled = _aiEnabled.Checked;
            _browseWorkFolder.Enabled = _aiEnabled.Checked;
        }

        private void BrowseWorkFolder()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "AI 채팅이 다룰 작업 폴더를 고르세요.";
                dialog.SelectedPath = _workFolder.Text.Trim();
                if (dialog.ShowDialog(this) == DialogResult.OK) _workFolder.Text = dialog.SelectedPath;
            }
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
            _workFolder.Text = settings.WorkFolder ?? "";
            SyncAiControls();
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
            var folder = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0), WrapContents = false };
            _workFolder.Margin = new Padding(0, 2, 6, 0);
            _browseWorkFolder.Margin = new Padding(0);
            folder.Controls.Add(_workFolder);
            folder.Controls.Add(_browseWorkFolder);

            TableLayoutPanel grid = NewGrid();
            AddRow(grid, null, _aiEnabled);
            AddRow(grid, null, NewHint("켜면 채팅 패널과 작업 폴더 메뉴가 생깁니다."));
            AddRow(grid, "작업 폴더", folder);
            AddRow(grid, null, NewHint(
                "AI 채팅이 다루는 폴더입니다. Notepad++의 \"폴더를 작업 영역으로\" 창에도 열립니다.\r\n" +
                "비워 두면 지정하지 않은 것입니다. 공급자 설정은 다음 단계에서 추가됩니다."));
            _aiPage = NewPage("AI", grid);
            return _aiPage;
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
