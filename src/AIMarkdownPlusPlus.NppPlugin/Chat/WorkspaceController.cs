using System;
using System.Threading;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Core.Tasks;
using AIMarkdownPlusPlus.Core.Workspace;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using AIMarkdownPlusPlus.Infrastructure.Localization;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>
    /// 작업 폴더의 상태와 지정 흐름. Design Ref: workspace-chat §4.5 작업 폴더 지정
    ///
    /// 지정 순서: 경로 검사 → 파일 세기 → (너무 크면 확인) → 설정 저장 → 폴더 창 열기 → 채팅 패널에 알림.
    /// 경로 검사는 Core의 WorkspacePath에 맡긴다. 폴더가 같은지는 WorkspacePath가 다듬은 Root끼리만 비교한다
    /// (사용자가 적은 글자 그대로를 비교하면 끝의 '\' 하나로도 다른 폴더가 된다).
    /// 모든 멤버는 UI 스레드에서 부른다. 파일 세기만 다른 스레드에서 돌고 결과는 UI 스레드로 돌아온다.
    /// </summary>
    public sealed class WorkspaceController
    {
        private readonly ModuleContext _context;
        private readonly Action<Action> _background;
        private readonly Func<string, CancellationToken, WorkspaceSummary> _scan;

        private WorkspacePath _workspace;

        // 설정에 있지만 작업 폴더로 쓸 수 없는 값 (설정 파일을 직접 고친 경우). "찾을 수 없음"으로 보여준다.
        private string _unusablePath;

        private WorkspaceSummary _summary;

        // 문서로 세는 확장자 설정. 바뀌면 다시 센다.
        private string _documentTypes;
        private bool _scanning;
        private CancellationTokenSource _scanCancellation;
        private int _scanId;

        // 지정하려고 세는 중인 폴더. 아직 저장하지 않았다. 이 동안 Refresh가 세기를 취소하면 지정이 사라진다.
        private WorkspacePath _pendingChoice;

        // 채팅 패널이 닫혀 있어 보내지 못한 안내. 패널이 준비되면 보낸다.
        private string _pendingNotice;

        /// <param name="background">파일 세기를 돌릴 곳. 기본값은 스레드 풀이다. 테스트는 바로 실행하는 것을 준다.</param>
        /// <param name="scan">파일 세기. 기본값은 WorkspaceScanner.Scan이다.</param>
        public WorkspaceController(
            ModuleContext context,
            Action<Action> background = null,
            Func<string, CancellationToken, WorkspaceSummary> scan = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _background = background ?? (action => Task.Run(action));
            // 문서 수는 AI가 읽을 확장자 설정으로 센다.
            _scan = scan ?? ((root, cancellation) => WorkspaceScanner.Scan(
                root, cancellation, types: ToolFileTypes.Parse(_context.Settings.Current.ToolFileExtensions)));
            _documentTypes = context.Settings.Current.ToolFileExtensions;

            Load(context.Settings.Current.WorkFolder);
        }

        /// <summary>지금의 작업 폴더. 지정하지 않았거나 쓸 수 없는 값이면 null.</summary>
        public WorkspacePath Current => _workspace;

        /// <summary>작업 폴더가 바뀌었다(지정, 설정 창). 대화 기록을 그 폴더의 것으로 바꾼다. 값은 Current와 같다.</summary>
        public event Action<WorkspacePath> Changed;

        /// <summary>
        /// 폴더가 지금 있는지 확인하고 파일을 다시 센 뒤 채팅 패널에 알린다.
        /// 채팅 패널이 준비됐을 때와 다시 보일 때 부른다. 폴더 창은 건드리지 않는다
        /// (시작할 때의 폴더 창은 Notepad++가 스스로 되돌린다).
        /// </summary>
        public void Refresh()
        {
            if (_pendingChoice != null)
            {
                // 지정이 진행 중이다. 세기가 끝나면 Commit이 상태를 다시 보낸다.
                PostState();
                FlushNotice();
                return;
            }

            CancelScan();
            FlushNotice();

            if (_workspace == null || !_workspace.Exists())
            {
                PostState();
                return;
            }

            WorkspacePath workspace = _workspace;
            _scanning = true;
            PostState();
            StartScan(workspace, summary =>
            {
                _scanning = false;
                _summary = summary;
                PostState();
            });
        }

        /// <summary>폴더 선택 창을 띄워 작업 폴더를 정한다. 메뉴와 채팅 패널의 버튼이 부른다.</summary>
        public void Pick()
        {
            string initial = _workspace != null && _workspace.Exists()
                ? _workspace.Root
                : _context.Host.GetCurrentDocument().Directory;

            string chosen = _context.Dialogs.ShowFolderPicker(UiText.T("AI 채팅이 다룰 작업 폴더를 고르세요.", "Choose the work folder for AI chat."), initial);
            if (chosen == null) return;

            Choose(chosen);
        }

        /// <summary>현재 문서가 있는 폴더를 작업 폴더로 정한다.</summary>
        public void UseCurrentFolder()
        {
            DocumentInfo document = _context.Host.GetCurrentDocument();
            if (document.IsUntitled || string.IsNullOrEmpty(document.Directory))
            {
                _context.Dialogs.ShowInfo(UiText.T("현재 문서가 아직 저장되지 않아 폴더를 알 수 없습니다. 문서를 저장한 뒤 다시 시도해 주세요.", "The current document has not been saved, so its folder is unknown. Save it and try again."));
                return;
            }

            Choose(document.Directory);
        }

        /// <summary>Notepad++ 폴더 창에서 작업 폴더를 보여준다.</summary>
        public void Reveal()
        {
            if (_workspace == null) return;
            if (!_context.FolderPanel.Open(_workspace.Root)) PostFolderPanelHelp();
        }

        /// <summary>설정 창이나 다른 경로로 WorkFolder가 바뀌었으면 따라간다.</summary>
        public void OnSettingsChanged(PluginSettings settings)
        {
            string folder = (settings.WorkFolder ?? "").Trim();
            if (IsCurrent(folder))
            {
                // 같은 폴더라도 문서로 세는 확장자가 바뀌었으면 다시 센다.
                if (!string.Equals(_documentTypes, settings.ToolFileExtensions, StringComparison.Ordinal))
                {
                    _documentTypes = settings.ToolFileExtensions;
                    if (_workspace != null) Refresh();
                }
                return;
            }
            _documentTypes = settings.ToolFileExtensions;

            bool hadWorkspace = _workspace != null;
            Load(folder);
            Logger.Info("Work folder changed in settings: " + (folder.Length == 0 ? "(none)" : folder));
            RaiseChanged();

            // AI가 꺼져 있으면 값만 따라가고 폴더 창은 건드리지 않는다.
            if (_workspace == null || !settings.AiEnabled || !_workspace.Exists())
            {
                PostState();
                return;
            }

            // 설정 창에서 바꾼 것도 폴더 창에 연다. 큰 폴더인지는 묻지 않고 "20,000개 이상"으로만 보여준다.
            bool opened = _context.FolderPanel.Open(_workspace.Root);
            Refresh();
            PostOpenResult(opened, hadWorkspace);
        }

        public void Shutdown()
        {
            CancelScan();
        }

        private void Choose(string path)
        {
            WorkspacePath workspace;
            string reason;
            if (!WorkspacePath.TryCreate(path, out workspace, out reason))
            {
                _context.Dialogs.ShowError(reason);
                return;
            }
            if (!workspace.Exists())
            {
                _context.Dialogs.ShowError(UiText.T("폴더를 찾을 수 없습니다.\r\n", "Folder not found.\r\n") + workspace.Root);
                return;
            }

            if (SameRoot(_workspace, workspace))
            {
                // 같은 폴더를 다시 골랐다. 폴더 창만 다시 보여주고 수를 새로 센다.
                CancelScan();
                Reveal();
                Refresh();
                return;
            }

            // 저장하기 전에 먼저 센다. 너무 큰 폴더면 물어봐야 한다.
            CancelScan();
            _pendingChoice = workspace;
            StartScan(workspace, summary =>
            {
                _pendingChoice = null;
                Commit(workspace, summary);
            });
        }

        /// <summary>설정에 적힌 값이 지금 쓰는 폴더와 같은가. 적힌 모양이 달라도 같은 폴더면 같다.</summary>
        private bool IsCurrent(string folder)
        {
            if (folder.Length == 0) return _workspace == null && _unusablePath == null;

            WorkspacePath workspace;
            string reason;
            if (WorkspacePath.TryCreate(folder, out workspace, out reason)) return SameRoot(_workspace, workspace);

            return _workspace == null && string.Equals(folder, _unusablePath, StringComparison.Ordinal);
        }

        private static bool SameRoot(WorkspacePath a, WorkspacePath b)
        {
            return a != null && b != null && string.Equals(a.Root, b.Root, StringComparison.OrdinalIgnoreCase);
        }

        private void Commit(WorkspacePath workspace, WorkspaceSummary summary)
        {
            if (summary != null && !summary.Exists)
            {
                _context.Dialogs.ShowError(UiText.T("폴더를 찾을 수 없습니다.\r\n", "Folder not found.\r\n") + workspace.Root);
                Refresh();
                return;
            }

            if (summary != null && summary.Truncated && !_context.Dialogs.Confirm(
                    UiText.T("이 폴더는 파일이 20,000개가 넘거나 세는 데 시간이 오래 걸립니다.\r\n", "This folder has more than 20,000 files or takes too long to count.\r\n") +
                    UiText.T("그래도 작업 폴더로 쓸까요?\r\n\r\n", "Use it as the work folder anyway?\r\n\r\n") + workspace.Root))
            {
                Refresh();
                return;
            }

            bool hadWorkspace = _workspace != null;
            _workspace = workspace;
            _unusablePath = null;
            _summary = summary;

            // 저장하면 OnSettingsChanged가 불리지만, 이미 같은 폴더이므로 아무것도 하지 않는다.
            _context.Settings.Update(settings => settings.WorkFolder = workspace.Root);
            Logger.Info("Work folder set: " + workspace.Root + Describe(summary));

            bool opened = _context.FolderPanel.Open(workspace.Root);
            PostState();
            PostOpenResult(opened, hadWorkspace);
            RaiseChanged();
        }

        private void RaiseChanged()
        {
            Action<WorkspacePath> handler = Changed;
            if (handler != null) handler(_workspace);
        }

        private void Load(string folder)
        {
            CancelScan();
            _workspace = null;
            _unusablePath = null;
            _summary = null;

            folder = (folder ?? "").Trim();
            if (folder.Length == 0) return;

            WorkspacePath workspace;
            string reason;
            if (WorkspacePath.TryCreate(folder, out workspace, out reason))
            {
                _workspace = workspace;
            }
            else
            {
                _unusablePath = folder;
                Logger.Warn("Work folder in settings cannot be used: " + folder + " (" + reason + ")");
            }
        }

        private void StartScan(WorkspacePath workspace, Action<WorkspaceSummary> completed)
        {
            var cancellation = new CancellationTokenSource();
            _scanCancellation = cancellation;
            int id = ++_scanId;

            _background(() =>
            {
                WorkspaceSummary summary = null;
                try
                {
                    summary = _scan(workspace.Root, cancellation.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // 수를 모르는 채로 보여준다. Design Ref: workspace-chat §6.1
                    Logger.Error("Counting files failed", ex);
                }

                _context.Ui.Post(() =>
                {
                    // 그 사이 다른 폴더로 바뀌었으면 늦게 온 결과는 버린다.
                    if (id != _scanId) return;

                    if (summary != null && summary.SkippedFolders > 0)
                    {
                        Logger.Info("Counting files: skipped " + summary.SkippedFolders + " folder(s) that could not be read");
                    }
                    completed(summary);
                });
            });
        }

        private void CancelScan()
        {
            _scanId++;
            _scanning = false;
            _pendingChoice = null;

            CancellationTokenSource cancellation = _scanCancellation;
            _scanCancellation = null;
            if (cancellation != null) cancellation.Cancel();
        }

        /// <summary>채팅 패널에 작업 폴더 상태를 보낸다. 패널이 열려 있지 않으면 보내지 않는다(열릴 때 Refresh가 보낸다).</summary>
        private void PostState()
        {
            if (!_context.Web.IsReady) return;

            string state = "none";
            string name = null;
            string path = null;

            if (_workspace != null)
            {
                bool exists = _workspace.Exists() && (_summary == null || _summary.Exists);
                state = exists ? "ok" : "missing";
                name = _workspace.Name;
                path = _workspace.Root;
            }
            else if (_unusablePath != null)
            {
                state = "missing";
                path = _unusablePath;
            }

            bool counted = state == "ok" && !_scanning && _summary != null;
            _context.Web.Post("chat.workspace", new
            {
                state,
                name,
                path,
                fileCount = counted ? (int?)_summary.FileCount : null,
                documentCount = counted ? (int?)_summary.DocumentCount : null,
                truncated = counted && _summary.Truncated,
                scanning = state == "ok" && _scanning,
            });
        }

        private void PostOpenResult(bool opened, bool hadWorkspace)
        {
            if (!opened)
            {
                PostFolderPanelHelp();
            }
            else if (hadWorkspace)
            {
                PostNotice(UiText.T("이전 작업 폴더는 Notepad++ 폴더 창에 남아 있습니다. 필요 없으면 폴더 창에서 마우스 오른쪽 버튼으로 제거하세요.", "The previous work folder stays in the Notepad++ Folder as Workspace panel. Right-click it there to remove it if you no longer need it."));
            }
        }

        private void PostFolderPanelHelp()
        {
            PostNotice(UiText.T("Notepad++ 폴더 창을 자동으로 열지 못했습니다. 메뉴 [보기 > 폴더를 작업 영역으로]에서 이 폴더를 직접 추가해 주세요.", "Could not open the Notepad++ Folder as Workspace panel automatically. Add this folder yourself from View > Folder as Workspace."));
        }

        private void PostNotice(string text)
        {
            if (!_context.Web.IsReady)
            {
                // 패널이 닫혀 있다. 버리지 않고 두었다가 패널이 준비되면 보낸다. 가장 최근 것 하나만 둔다.
                _pendingNotice = text;
                return;
            }

            _pendingNotice = null;
            _context.Web.Post("chat.notice", new { kind = "info", text });
        }

        private void FlushNotice()
        {
            if (_pendingNotice == null || !_context.Web.IsReady) return;

            string text = _pendingNotice;
            _pendingNotice = null;
            _context.Web.Post("chat.notice", new { kind = "info", text });
        }

        private static string Describe(WorkspaceSummary summary)
        {
            if (summary == null) return " (count unknown)";
            return " (documents=" + summary.DocumentCount + ", files=" + summary.FileCount +
                   (summary.Truncated ? ", truncated" : "") + ")";
        }
    }
}
