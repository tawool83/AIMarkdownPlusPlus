using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;

namespace AIMarkdownPlusPlus.Infrastructure.NppAdapters
{
    /// <summary>Notepad++ 창을 대화상자의 부모로 쓰기 위한 래퍼.</summary>
    internal sealed class NppWindow : IWin32Window
    {
        public IntPtr Handle => NppSession.Handle;
    }

    internal sealed class ClipboardService : IClipboardService
    {
        public void SetText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                Clipboard.Clear();
                return;
            }
            Clipboard.SetText(text, TextDataFormat.UnicodeText);
        }

        public void SetHtml(string cfHtml, string plainText)
        {
            // CF_HTML은 UTF-8 바이트이고 헤더의 오프셋도 바이트 기준이다.
            // 문자열로 넘기면 인코딩을 WinForms에 맡기게 되므로 바이트를 직접 넣는다.
            var data = new DataObject();
            data.SetData(DataFormats.Html, new MemoryStream(Encoding.UTF8.GetBytes((cfHtml ?? "") + "\0")));
            data.SetData(DataFormats.UnicodeText, plainText ?? "");
            Clipboard.SetDataObject(data, true);
        }
    }

    internal sealed class DialogService : IDialogService
    {
        private readonly IWin32Window _owner = new NppWindow();

        public string ShowSaveFile(string defaultFileName, string initialDirectory, string filter)
        {
            using (var dialog = new SaveFileDialog())
            {
                dialog.FileName = defaultFileName ?? "";
                dialog.Filter = filter ?? "";
                if (!string.IsNullOrEmpty(initialDirectory)) dialog.InitialDirectory = initialDirectory;

                return dialog.ShowDialog(_owner) == DialogResult.OK ? dialog.FileName : null;
            }
        }

        public string ShowFolderPicker(string description, string initialDirectory)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = description ?? "";
                dialog.ShowNewFolderButton = true;
                if (!string.IsNullOrEmpty(initialDirectory)) dialog.SelectedPath = initialDirectory;

                return dialog.ShowDialog(_owner) == DialogResult.OK ? dialog.SelectedPath : null;
            }
        }

        public bool Confirm(string message)
        {
            DialogResult result = MessageBox.Show(
                _owner, message, PluginInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            return result == DialogResult.Yes;
        }

        public void ShowInfo(string message)
        {
            MessageBox.Show(_owner, message, PluginInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        public void ShowError(string message)
        {
            MessageBox.Show(_owner, message, PluginInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>
    /// UI 스레드에서 만든 숨은 컨트롤로 작업을 UI 스레드에 넘긴다.
    /// Control.BeginInvoke는 창 메시지로 동작하므로 Notepad++의 메시지 루프에서도 처리된다.
    /// </summary>
    internal sealed class UiDispatcher : IUiDispatcher, IDisposable
    {
        private readonly Control _marshal;

        /// <summary>UI 스레드에서 만들어야 한다.</summary>
        public UiDispatcher()
        {
            _marshal = new Control();
            _marshal.CreateControl();
            IntPtr unused = _marshal.Handle;   // 창 핸들을 지금 이 스레드에서 만든다
        }

        public void Post(Action action)
        {
            if (action == null) return;
            if (_marshal.IsDisposed) return;

            try
            {
                _marshal.BeginInvoke((Action)(() => SafeCall.Run("UiDispatcher.Post", action)));
            }
            catch (ObjectDisposedException)
            {
                // 종료 중에 도착한 작업은 버린다.
            }
            catch (InvalidOperationException)
            {
                // 창 핸들이 이미 파괴됐다.
            }
        }

        public IUiTimer CreateTimer()
        {
            return new UiTimer();
        }

        public void Dispose()
        {
            _marshal.Dispose();
        }
    }

    /// <summary>
    /// WinForms 타이머로 만든 일회성 타이머. WM_TIMER로 동작하므로 Notepad++의 메시지 루프에서 처리된다.
    /// </summary>
    internal sealed class UiTimer : IUiTimer
    {
        private readonly Timer _timer = new Timer();
        private Action _callback;

        public UiTimer()
        {
            _timer.Tick += OnTick;
        }

        public void Start(int delayMs, Action callback)
        {
            _timer.Stop();
            _callback = callback;
            _timer.Interval = Math.Max(1, delayMs);
            _timer.Start();
        }

        public void Stop()
        {
            _timer.Stop();
        }

        private void OnTick(object sender, EventArgs e)
        {
            _timer.Stop();
            Action callback = _callback;
            if (callback != null) SafeCall.Run("UiTimer.Tick", callback);
        }

        public void Dispose()
        {
            _timer.Dispose();
        }
    }
}
