using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.NppAdapters;
using Kbg.NppPluginNET.PluginInfrastructure;

namespace AIMarkdownPlusPlus.Infrastructure.Docking
{
    /// <summary>
    /// Notepad++의 도킹 패널로 등록되는 폼. WebView2 컨트롤 하나를 담는다.
    /// Design Ref: workspace-chat §2.1 — 패널을 가진 모듈마다 하나씩 만든다.
    /// </summary>
    internal sealed class DockPanelForm : Form
    {
        private readonly int _commandIndex;
        private readonly string _title;
        private readonly NppTbMsg _defaultSide;
        private bool _registered;
        private IntPtr _registrationData = IntPtr.Zero;

        /// <summary>사용자가 패널의 닫기(X)를 눌렀다.</summary>
        public event Action ClosedByUser;

        /// <param name="commandIndex">이 패널을 여닫는 메뉴 명령의 순번. Notepad++가 패널을 복원할 때 이 명령을 부른다.</param>
        /// <param name="title">패널의 제목. Notepad++가 저장해 둔 배치를 찾는 데도 쓰이므로 바꾸지 않는다.</param>
        /// <param name="dockBottom">처음 열 때 아래쪽에 붙인다. 아니면 오른쪽이다.</param>
        public DockPanelForm(int commandIndex, string title, bool dockBottom = false)
        {
            _defaultSide = dockBottom ? NppTbMsg.DWS_DF_CONT_BOTTOM : NppTbMsg.DWS_DF_CONT_RIGHT;
            _commandIndex = commandIndex;
            _title = title;
            Text = title;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
        }

        public bool IsShown { get; private set; }

        public void ShowPanel()
        {
            EnsureRegistered();
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_DMMSHOW, 0, Handle);
            IsShown = true;
        }

        public void HidePanel()
        {
            if (!_registered) return;
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_DMMHIDE, 0, Handle);
            IsShown = false;
        }

        private void EnsureRegistered()
        {
            if (_registered) return;

            var data = new NppTbData
            {
                hClient = Handle,
                pszName = _title,
                dlgID = _commandIndex,
                uMask = _defaultSide,
                pszModuleName = PluginInfo.ModuleFileName,
            };

            // Notepad++가 이 구조체의 문자열 포인터를 계속 들고 있으므로 폼이 살아 있는 동안 해제하지 않는다.
            _registrationData = Marshal.AllocHGlobal(Marshal.SizeOf(data));
            Marshal.StructureToPtr(data, _registrationData, false);
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_DMMREGASDCKDLG, 0, _registrationData);
            _registered = true;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Win32.WM_NOTIFY && m.LParam != IntPtr.Zero)
            {
                var header = (Win32.TagNMHDR)Marshal.PtrToStructure(m.LParam, typeof(Win32.TagNMHDR));
                if ((header.code & 0xFFFF) == (uint)DockMgrMsg.DMN_CLOSE)
                {
                    IsShown = false;
                    Action handler = ClosedByUser;
                    if (handler != null) SafeCall.Run("DockPanelForm.ClosedByUser", handler);
                }
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (_registrationData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_registrationData);
                _registrationData = IntPtr.Zero;
            }
            base.Dispose(disposing);
        }
    }
}
