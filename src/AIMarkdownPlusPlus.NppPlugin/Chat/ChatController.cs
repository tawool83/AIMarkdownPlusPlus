using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Core.Providers;
using AIMarkdownPlusPlus.Core.Tasks;
using AIMarkdownPlusPlus.Core.Workspace;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Localization;
using AIMarkdownPlusPlus.Infrastructure.Markdown;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>
    /// 대화의 진행: 질문을 받아 공급자에게 보내고, 흘러오는 답을 채팅 패널에 전한다.
    /// Design Ref: workspace-chat §14.7, §14.10, §14.12
    ///
    /// 공개 멤버는 모두 UI 스레드에서 부른다. 공급자 호출만 다른 스레드에서 돌고 결과는 UI 스레드로 돌아온다.
    /// 한 번에 요청은 하나다. 받는 중에 온 질문은 무시한다.
    /// 대화는 작업 폴더마다 따로 쌓이고, 답이 끝날 때마다 기록에 남긴다(ChatHistoryStore).
    /// 로그에는 공급자, 모델, 끝난 이유, 토큰 수만 남긴다. 키, 질문, 답은 남기지 않는다.
    /// </summary>
    public sealed class ChatController
    {
        /// <summary>받는 동안 화면을 고치는 간격.</summary>
        private const int FlushMs = 80;

        /// <summary>스트리밍이라 시간 제한 걱정이 없다. 낮게 잡으면 답이 중간에 끊긴다.</summary>
        private const int MaxTokens = 64000;

        /// <summary>질문 하나에 부를 수 있는 도구 수와 도구 결과의 합계. Design Ref: workspace-chat §15.1</summary>
        internal const int MaxToolCalls = 25;
        internal const int MaxToolChars = 300000;

        /// <summary>상한에 닿아 부르지 않은 도구의 요약. 접힌 도구 목록에 보인다.</summary>
        private static string LimitSummary => UiText.T("상한에 닿아 실행하지 않음", "not run: limit reached");

        /// <summary>도구를 받지 않는다고 한 모델(공급자|엔드포인트 이름|모델). UI 스레드에서만 쓴다.</summary>
        private readonly HashSet<string> _noToolModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static string ToolModelKey(ProviderSetup setup)
        {
            return setup.Name + "|" + setup.DisplayName + "|" + setup.Model;
        }

        /// <summary>패널에 보이는 변경안 비교 글의 줄 수.</summary>
        private const int PreviewLines = 80;

        /// <summary>요청 한 건. 공급자가 백그라운드에서 조각을 넣고, UI 타이머가 꺼내 간다.</summary>
        private sealed class Run : IChatStreamSink
        {
            private readonly object _gate = new object();
            private readonly StringBuilder _text = new StringBuilder();
            private bool _thinking;
            private bool _dirty = true;

            public ChatMessage Answer;
            public ProviderSetup Setup;

            /// <summary>도구를 부른 차례들. 백그라운드가 더하고 UI가 끝날 때 가져간다.</summary>
            private readonly List<ToolStep> _steps = new List<ToolStep>();

            /// <summary>도구 상한에 닿아 루프를 멈췄다.</summary>
            public bool LimitReached;

            /// <summary>모델이 도구를 받지 않아 도구 없이 다시 물었다. Design Ref: workspace-chat §15.8</summary>
            public bool ToolsUnsupported;

            /// <summary>받는 중의 HTML 변환이 백그라운드에서 돌고 있다. 그동안 온 조각은 다음 차례에 한꺼번에 그린다.</summary>
            public bool Rendering;
            public CancellationTokenSource Cancellation = new CancellationTokenSource();
            public Stopwatch Clock = Stopwatch.StartNew();

            public void OnText(string text)
            {
                lock (_gate)
                {
                    _text.Append(text);
                    _dirty = true;
                }
            }

            public void OnThinking(bool active)
            {
                lock (_gate)
                {
                    _thinking = active;
                    _dirty = true;
                }
            }

            /// <summary>지난번에 꺼낸 뒤로 바뀐 것이 있으면 true.</summary>
            public bool Take(out string text, out bool thinking)
            {
                lock (_gate)
                {
                    text = _text.ToString();
                    thinking = _thinking;
                    bool dirty = _dirty;
                    _dirty = false;
                    return dirty;
                }
            }

            public string Text
            {
                get { lock (_gate) return _text.ToString(); }
            }

            public void AddStep(ToolStep step)
            {
                lock (_gate)
                {
                    _steps.Add(step);
                    // 다음 차례의 글은 새 문단으로 시작한다.
                    if (_text.Length > 0 && !_text.ToString().EndsWith("\n\n", StringComparison.Ordinal))
                    {
                        _text.Append(_text[_text.Length - 1] == '\n' ? "\n" : "\n\n");
                    }
                    _dirty = true;
                }
            }

            public List<ToolStep> Steps
            {
                get { lock (_gate) return _steps.ToList(); }
            }
        }

        private readonly ModuleContext _context;
        private readonly Func<PluginSettings, ProviderSetup> _resolve;
        private readonly Action<Action> _background;
        private readonly ChatRenderer _renderer = new ChatRenderer();
        private readonly ChatHistoryStore _history;
        private readonly Func<DateTime> _now;
        private readonly IUiTimer _timer;
        private ChatSession _session;
        private Run _run;

        // 지금 보여주는 작업 폴더의 기록. null이면 아직 정하지 않았다(SetWorkFolder 전).
        private string _folderKey;
        private string _workFolder;
        private WorkspacePath _workspace;
        private List<ConversationSummary> _conversations = new List<ConversationSummary>();

        /// <param name="resolve">설정 → 공급자. 테스트는 가짜 공급자를 주는 것을 넘긴다.</param>
        /// <param name="background">공급자 호출을 돌릴 곳. 기본값은 스레드 풀이다.</param>
        /// <param name="history">대화 기록. null이면 남기지 않는다.</param>
        /// <param name="now">지금 시각(UTC). 테스트가 바꾼다.</param>
        public ChatController(
            ModuleContext context,
            Func<PluginSettings, ProviderSetup> resolve,
            Action<Action> background = null,
            ChatHistoryStore history = null,
            Func<DateTime> now = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
            _background = background ?? (action => Task.Run(action));
            _history = history;
            _now = now ?? (() => DateTime.UtcNow);
            _timer = context.Ui.CreateTimer();
            _session = ChatSession.Start(_now());
        }

        public ChatSession Session => _session;

        /// <summary>지금 작업 폴더의 대화 목록. 최근 순.</summary>
        public IReadOnlyList<ConversationSummary> Conversations => _conversations;

        public bool IsBusy => _run != null;

        /// <summary>채팅 패널이 준비됐다. 새로 로드된 페이지는 아무것도 모르므로 전부 다시 보낸다.</summary>
        public void OnWebReady()
        {
            PostState();
            PostConversations();
            PostConversation();
        }

        /// <summary>
        /// 작업 폴더가 정해지거나 바뀌었다. 진행 중인 요청을 멈추고 그 폴더의 가장 최근 대화를 연다.
        /// Design Ref: workspace-chat §14.7 기록
        /// </summary>
        /// <param name="root">WorkspacePath.Root. 작업 폴더가 없으면 null.</param>
        public void SetWorkFolder(string root)
        {
            string key = ChatHistoryStore.FolderKey(root);
            if (key == _folderKey) return;

            Abandon();
            _folderKey = key;
            _workFolder = string.IsNullOrEmpty(root) ? null : root;
            WorkspacePath workspace;
            string reason;
            _workspace = _workFolder != null && WorkspacePath.TryCreate(_workFolder, out workspace, out reason) ? workspace : null;
            _conversations = _history != null ? _history.List(key).ToList() : new List<ConversationSummary>();

            ChatSession latest = null;
            foreach (ConversationSummary item in _conversations)
            {
                latest = _history.Load(key, item.Id);
                if (latest != null) break;
            }
            Show(latest ?? ChatSession.Start(_now()));
            Logger.Info("Chat: work folder conversations=" + _conversations.Count + ", folderKey=" + key);
        }

        /// <summary>목록의 대화를 연다. 웹이 보낸 ID이므로 목록에 있는 것만 연다.</summary>
        public void OpenConversation(string id)
        {
            if (id == null || id == _session.Id || _history == null) return;
            if (!_conversations.Any(item => item.Id == id)) return;

            Abandon();
            ChatSession session = _history.Load(_folderKey, id);
            if (session == null)
            {
                // 읽지 못하는 파일은 목록에서 뺀다.
                _conversations.RemoveAll(item => item.Id == id);
                PostConversations();
                return;
            }
            Show(session);
        }

        /// <summary>대화를 지운다. 확인을 받는다. 지운 것이 지금 대화면 남은 것 가운데 가장 최근 것을 연다.</summary>
        public void DeleteConversation(string id)
        {
            if (id == null || _history == null) return;
            bool current = id == _session.Id;
            if (!current && !_conversations.Any(item => item.Id == id)) return;
            if (current && _session.Messages.Count == 0) return;

            if (!_context.Dialogs.Confirm(UiText.T(
                "이 대화를 지울까요? 지운 대화는 되돌릴 수 없습니다.",
                "Delete this conversation? A deleted conversation cannot be brought back."))) return;

            if (current) Abandon();
            _history.Delete(_folderKey, id);
            _conversations.RemoveAll(item => item.Id == id);
            Logger.Info("Chat: deleted a conversation, remaining=" + _conversations.Count);

            if (!current)
            {
                PostConversations();
                return;
            }

            ChatSession next = null;
            foreach (ConversationSummary item in _conversations)
            {
                next = _history.Load(_folderKey, item.Id);
                if (next != null) break;
            }
            Show(next ?? ChatSession.Start(_now()));
        }

        public void OnSettingsChanged(PluginSettings settings)
        {
            // AI를 끄면 진행 중인 요청도 멈춘다. 그 밖의 변경(공급자, 모델, 키)은 다음 요청부터 쓴다.
            if (!settings.AiEnabled) Cancel();
            PostState();
        }

        /// <summary>질문을 보낸다. 보낼 수 없는 상태면 아무것도 하지 않는다. 어느 쪽이든 chat.state를 다시 보낸다.</summary>
        /// <param name="attachDocument">현재 문서 전체를 붙인다.</param>
        /// <param name="attachSelection">선택 영역을 붙인다.</param>
        public void Send(string text, bool attachDocument = false, bool attachSelection = false)
        {
            try
            {
                string question = (text ?? "").Trim();
                if (question.Length == 0 || _run != null) return;

                IReadOnlyList<ChatAttachment> attachments;
                if (!TryCollect(attachDocument, attachSelection, out attachments)) return;

                StartExchange(question, attachments);
            }
            finally
            {
                // 웹은 보내기를 누른 뒤 이 메시지를 기다린다.
                PostState();
            }
        }

        public void Cancel()
        {
            Run run = _run;
            if (run != null) run.Cancellation.Cancel();
        }

        /// <summary>끝까지 오지 않은 마지막 답(오류, 중단, 거절)의 질문을 다시 보낸다.</summary>
        public void Retry()
        {
            if (_run != null) return;

            ChatMessage question = _session.RemoveLastFailedExchange();
            if (question == null) return;

            PostConversation();
            try
            {
                StartExchange(question.Text, question.Attachments);
            }
            finally
            {
                PostState();
            }
        }

        /// <summary>도구 호출 상한에 닿아 멈춘 마지막 답을 이어 간다(상한은 새로 센다). Design Ref: workspace-chat §15.7</summary>
        public void ContinueTools()
        {
            ChatMessage last = _session.Last;
            if (_run != null || last == null || last.Role != ChatRole.Assistant || !last.ToolLimitReached) return;

            Send(ChatText.ContinueToolsPrompt);
        }

        /// <summary>길이 한도에서 끊긴 마지막 답을 이어 받는다. Design Ref: workspace-chat §14.9</summary>
        public void Continue()
        {
            ChatMessage last = _session.Last;
            if (_run != null || last == null || last.State != ChatMessageState.MaxTokens) return;

            Send(ChatText.ContinuePrompt);
        }

        /// <summary>
        /// 답의 코드 블록을 복사하거나 에디터에 넣는다. 웹은 순번만 보내고, 글은 이 대화가 가진 목록에서 꺼낸다.
        /// 결과는 chat.codeResult로 알린다. Design Ref: workspace-chat §14.9 코드 블록의 동작 (FR-16)
        /// </summary>
        public void UseCode(string turnId, int blockIndex, string mode)
        {
            ChatMessage answer = turnId == null ? null : _session.Find(turnId);
            if (answer == null || answer.Role != ChatRole.Assistant || answer.State == ChatMessageState.Streaming ||
                blockIndex < 0 || blockIndex >= answer.CodeBlocks.Count ||
                (mode != "copy" && mode != "insert" && mode != "replace"))
            {
                Logger.Info("Chat: ignored a code action for a block that does not exist");
                return;
            }

            string code = answer.CodeBlocks[blockIndex].Text;
            string problem = null;

            if (mode == "copy")
            {
                try
                {
                    _context.Clipboard.SetText(WithLineEnding(code, "\r\n"));
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException || ex is InvalidOperationException)
                {
                    problem = UiText.T("복사하지 못했습니다", "Could not copy");
                    Logger.Info("Chat: copying a code block failed: " + ex.GetType().Name);
                }
            }
            else
            {
                bool replace = mode == "replace";
                if (replace && !_context.Editor.HasSelection())
                {
                    problem = UiText.T("선택한 영역이 없습니다", "Nothing is selected");
                }
                else if (!_context.Editor.InsertText(WithLineEnding(code, _context.Editor.GetLineEnding()), replace))
                {
                    problem = UiText.T("읽기 전용 문서입니다", "The document is read-only");
                }
            }

            if (_context.Web.IsReady)
            {
                _context.Web.Post("chat.codeResult", new { id = turnId, block = blockIndex, mode, ok = problem == null, message = problem });
            }
        }

        /// <summary>답 안의 링크를 기본 브라우저로 연다. http, https, mailto만.</summary>
        public void OpenLink(string href)
        {
            if (!LinkPolicy.IsAllowed(href))
            {
                Logger.Info("Chat: ignored a link with a scheme that is not allowed");
                return;
            }
            _context.Host.OpenExternal(href);
        }

        /// <summary>
        /// 변경안의 파일을 적용하거나 거절하거나 비교 화면을 연다. fileIndex가 -1이면 모든 파일. Design Ref: workspace-chat §15.6
        /// 웹은 순번만 보낸다. 쓰는 것은 사용자가 누른 이때뿐이다.
        /// </summary>
        public void HandleProposal(string turnId, int callIndex, int fileIndex, string action)
        {
            ChatMessage answer = turnId == null ? null : _session.Find(turnId);
            ToolCallRecord call = answer?.ToolCalls.ElementAtOrDefault(callIndex);
            ChangeProposal proposal = call?.Proposal;
            if (proposal == null || fileIndex < -1 || fileIndex >= proposal.Files.Count ||
                (action != "apply" && action != "reject" && action != "diff" && action != "revert"))
            {
                Logger.Info("Chat: ignored a proposal action that does not match a proposal");
                return;
            }

            int[] targets = fileIndex < 0 ? Enumerable.Range(0, proposal.Files.Count).ToArray() : new[] { fileIndex };
            if (action == "diff")
            {
                string diff = string.Join("\n", targets.Select(i => proposal.Files[i].Diff));
                string title = proposal.Id + (proposal.Summary.Length > 0 ? ": " + proposal.Summary : "");
                string header = UiText.T(
                    "# 변경안 " + title + "\n# 이 탭은 보기용입니다. 적용은 채팅 패널의 [적용]으로 합니다.\n\n",
                    "# Proposal " + title + "\n# This tab is for reading. Apply it with [Apply] in the chat panel.\n\n");
                _context.Host.OpenNewDocument(WithLineEnding(header + diff, "\r\n"), "diff");
                return;
            }

            if (action == "revert")
            {
                int applied = targets.Count(i => proposal.Files[i].State == ChangeState.Applied);
                if (applied == 0) return;
                if (!_context.Dialogs.Confirm(UiText.T(
                    "변경안 " + proposal.Id + "로 바꾼 파일 " + applied + "개를 적용 전으로 되돌릴까요?\r\n" +
                    "새로 만든 파일은 지웁니다. 적용한 뒤에 고친 파일은 건드리지 않습니다.",
                    "Take the " + applied + " file(s) changed by proposal " + proposal.Id + " back to how they were?\r\n" +
                    "Newly created files are deleted. Files edited after they were applied are left alone.")))
                {
                    return;
                }
                foreach (int index in targets.Where(i => proposal.Files[i].State == ChangeState.Applied)) RevertFile(proposal.Files[index]);
                FinishProposalAction(answer, call, callIndex, proposal, action, targets.Length);
                return;
            }

            foreach (int index in targets)
            {
                FileChange file = proposal.Files[index];
                if (file.State == ChangeState.Applied || file.State == ChangeState.Rejected) continue;
                if (action == "reject" && file.State == ChangeState.Reverted) continue;
                file.Reported = false;
                if (action == "reject")
                {
                    file.State = ChangeState.Rejected;
                    file.Message = UiText.T("거절함", "Rejected");
                    continue;
                }
                ApplyFile(proposal, index, file);
            }

            FinishProposalAction(answer, call, callIndex, proposal, action, targets.Length);
        }

        private void FinishProposalAction(ChatMessage answer, ToolCallRecord call, int callIndex, ChangeProposal proposal, string action, int files)
        {
            Logger.Info("Chat proposal: action=" + action + ", files=" + files +
                        ", applied=" + proposal.Files.Count(file => file.State == ChangeState.Applied) +
                        ", rejected=" + proposal.Files.Count(file => file.State == ChangeState.Rejected) +
                        ", failed=" + proposal.Files.Count(file => file.State == ChangeState.Failed) +
                        ", reverted=" + proposal.Files.Count(file => file.State == ChangeState.Reverted));
            Persist();
            if (_context.Web.IsReady) _context.Web.Post("chat.tool", DescribeTool(answer.Id, call, callIndex));
        }

        /// <summary>적용한 파일 하나를 되돌린다. 에디터에 저장하지 않은 수정이 있거나, 새로 만든 파일이 열려 있으면 하지 않는다.</summary>
        private void RevertFile(FileChange file)
        {
            string full;
            if (_workspace == null || !_workspace.Exists() || !_workspace.TryResolve(file.Path, out full))
            {
                file.Message = UiText.T(
                    "적용함 · 작업 폴더를 찾지 못해 되돌리지 않았습니다.",
                    "Applied · Not taken back: the work folder was not found.");
                return;
            }

            EditorFileState editor = _context.Host.GetEditorFileState(full);
            if (editor == EditorFileState.Modified)
            {
                file.Message = UiText.T(
                    "적용함 · Notepad++에 저장하지 않은 수정이 있어 되돌리지 않았습니다.",
                    "Applied · Not taken back: there are unsaved edits in Notepad++.");
                return;
            }
            if (file.Created && editor != EditorFileState.NotOpen)
            {
                file.Message = UiText.T(
                    "적용함 · Notepad++에서 이 파일을 닫은 뒤 되돌려 주세요.",
                    "Applied · Close this file in Notepad++, then take it back.");
                return;
            }

            BackupStore backups = string.IsNullOrEmpty(_context.Host.ConfigDirectory) ? null : BackupStore.InConfig(_context.Host.ConfigDirectory);
            string written, problem;
            if (!Tools().RevertChange(file, backups, out written, out problem)) return;

            file.Reported = false;
            if (editor == EditorFileState.Clean)
            {
                bool reloaded = _context.Host.ReloadFile(written);
                Logger.Info("Chat proposal: reloaded an open file=" + reloaded);
            }
        }

        private WorkspaceTools Tools()
        {
            PluginSettings settings = _context.Settings.Current;
            return new WorkspaceTools(_workspace, ToolFileTypes.Parse(settings.ToolFileExtensions), settings.ToolReadLines);
        }

        /// <summary>마지막 답의 변경안 모두에 [모두 적용]이나 [비교]를 누른다. 변경안 수를 돌려준다. smoke test가 쓴다.</summary>
        internal int ActOnLastProposals(string action)
        {
            ChatMessage last = _session.Last;
            if (last == null || last.Role != ChatRole.Assistant) return 0;
            List<ToolCallRecord> calls = last.ToolCalls.ToList();
            int count = 0;
            for (int index = 0; index < calls.Count; index++)
            {
                if (calls[index].Proposal == null) continue;
                HandleProposal(last.Id, index, -1, action);
                count++;
            }
            return count;
        }

        /// <summary>파일 하나를 쓴다. 에디터에 저장하지 않은 수정이 있으면 쓰지 않고, 열려 있으면 다시 읽게 한다.</summary>
        private void ApplyFile(ChangeProposal proposal, int index, FileChange file)
        {
            string full;
            if (_workspace == null || !_workspace.Exists() || !_workspace.TryResolve(file.Path, out full))
            {
                file.State = ChangeState.Failed;
                file.Message = UiText.T("작업 폴더를 찾지 못했습니다.", "The work folder was not found.");
                return;
            }

            EditorFileState editor = _context.Host.GetEditorFileState(full);
            if (editor == EditorFileState.Modified)
            {
                file.State = ChangeState.Failed;
                file.Message = UiText.T(
                    "Notepad++에 저장하지 않은 수정이 있어 적용하지 않았습니다. 수정을 되돌리면 다시 적용할 수 있습니다(저장하면 새 변경안이 필요합니다).",
                    "Not applied: there are unsaved edits in Notepad++. Undo them and you can apply this again " +
                    "(once they are saved, a new proposal is needed).");
                return;
            }

            BackupStore backups = string.IsNullOrEmpty(_context.Host.ConfigDirectory) ? null : BackupStore.InConfig(_context.Host.ConfigDirectory);
            string written;
            if (Tools().ApplyChange(proposal.Id, index, file, backups, out written) && editor == EditorFileState.Clean)
            {
                bool reloaded = _context.Host.ReloadFile(written);
                Logger.Info("Chat proposal: reloaded an open file=" + reloaded);
            }
        }

        /// <summary>
        /// 아직 모델에게 알리지 않은 변경안 결과. 다음 질문 앞에 &lt;changes&gt;로 붙는다. 없으면 null. Design Ref: workspace-chat §15.6
        /// </summary>
        private ChatAttachment CollectChangeReport()
        {
            var lines = new List<string>();
            foreach (ChatMessage message in _session.Messages.Where(item => item.Role == ChatRole.Assistant))
            {
                foreach (ChangeProposal proposal in message.ToolCalls.Select(call => call.Proposal).Where(item => item != null))
                {
                    foreach (FileChange file in proposal.Files.Where(item => item.State != ChangeState.Pending && !item.Reported))
                    {
                        string result = file.State == ChangeState.Applied
                            ? (file.Created ? UiText.T("새 파일을 만듦", "created a new file") : UiText.T("적용함", "applied"))
                            : file.State == ChangeState.Rejected ? UiText.T("거절함", "rejected")
                            : file.State == ChangeState.Reverted
                                ? (file.Created
                                    ? UiText.T("만들었다가 되돌림(파일을 지움)", "created, then taken back (the file was deleted)")
                                    : UiText.T("적용했다가 되돌림(적용 전 내용으로 돌아감)", "applied, then taken back (back to the earlier content)"))
                            : UiText.T("적용하지 못함: ", "could not be applied: ") + file.Message;
                        lines.Add("- " + proposal.Id + " " + file.Path + ": " + result);
                        file.Reported = true;
                    }
                }
            }
            if (lines.Count == 0) return null;
            return new ChatAttachment(
                ChatAttachment.ChangesKind,
                UiText.T("변경안 결과", "Proposal results"),
                UiText.T("사용자가 변경안에 대해 정한 것:\n", "What the user decided about the proposals:\n") + string.Join("\n", lines));
        }

        /// <summary>
        /// 도구 결과의 근거(파일과 줄)를 Notepad++에서 연다. 웹은 순번만 보내고 경로는 이 대화가 가진 기록에서 꺼낸다.
        /// Design Ref: workspace-chat §15.4
        /// </summary>
        public void OpenReference(string turnId, int callIndex, int referenceIndex)
        {
            ChatMessage answer = turnId == null ? null : _session.Find(turnId);
            ToolCallRecord call = answer?.ToolCalls.ElementAtOrDefault(callIndex);
            ToolReference reference = call != null && referenceIndex >= 0 && referenceIndex < call.References.Count
                ? call.References[referenceIndex]
                : null;
            if (reference == null)
            {
                Logger.Info("Chat: ignored a reference that does not exist");
                return;
            }

            string full;
            if (_workspace == null || !_workspace.TryResolve(reference.Path, out full) || !_context.Host.OpenFile(full, reference.Line))
            {
                PostNotice(UiText.T(
                    "파일을 열지 못했습니다: " + reference.Path + ". 작업 폴더가 바뀌었거나 파일이 없어졌을 수 있습니다.",
                    "Could not open " + reference.Path + ". The work folder may have changed, or the file may be gone."));
            }
        }

        /// <summary>줄바꿈을 문서의 방식으로 맞춘다.</summary>
        internal static string WithLineEnding(string text, string lineEnding)
        {
            string unified = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            return lineEnding == "\n" ? unified : unified.Replace("\n", lineEnding);
        }

        /// <summary>새 대화를 시작한다. 지금 대화는 기록에 남는다. 받는 중이던 답은 멈춘다.</summary>
        public void NewConversation()
        {
            Abandon();
            if (_session.Messages.Count == 0) return;
            Show(ChatSession.Start(_now()));
        }

        public void Shutdown()
        {
            Abandon();
            _timer.Dispose();
        }

        // ── 보내기 ───────────────────────────────────────────────────────────

        /// <summary>
        /// 붙일 내용을 에디터에서 읽는다. 선택이 없거나 너무 크면 알리고 false. 조용히 자르지 않는다.
        /// Design Ref: workspace-chat §14.7 맥락 첨부
        /// </summary>
        private bool TryCollect(bool attachDocument, bool attachSelection, out IReadOnlyList<ChatAttachment> attachments)
        {
            attachments = new ChatAttachment[0];
            if (!attachDocument && !attachSelection) return true;

            var list = new List<ChatAttachment>();
            string name = _context.Host.GetCurrentDocument().FileName;

            if (attachDocument)
            {
                // 아주 큰 문서는 읽기 전에 거른다.
                long bytes = _context.Editor.GetTextLength();
                if (bytes > ChatContextBuilder.MaxBytesBeforeReading)
                {
                    PostNotice(UiText.T(
                        "문서가 너무 큽니다. 한 번에 " + ChatContextBuilder.MaxChars.ToString("N0") +
                        "자까지 붙일 수 있습니다. 선택 영역으로 줄여 주세요.",
                        "The document is too large. At most " + ChatContextBuilder.MaxChars.ToString("N0") +
                        " characters can be attached at once. Attach a selection instead."));
                    return false;
                }
                // 저장하지 않은 수정도 에디터에 보이는 그대로 붙인다.
                list.Add(new ChatAttachment(ChatAttachment.DocumentKind, name, _context.Editor.GetText()));
            }

            if (attachSelection)
            {
                if (!_context.Editor.HasSelection())
                {
                    PostNotice(UiText.T(
                        "선택한 영역이 없습니다. 에디터에서 붙일 부분을 고른 뒤 다시 보내 주세요.",
                        "Nothing is selected. Select the part you want to attach in the editor, then send again."));
                    return false;
                }
                list.Add(new ChatAttachment(ChatAttachment.SelectionKind, name, _context.Editor.GetSelectedText()));
            }

            int total = ChatContextBuilder.TotalChars(list);
            if (total > ChatContextBuilder.MaxChars)
            {
                PostNotice(ChatContextBuilder.TooLarge(total));
                return false;
            }

            attachments = list;
            return true;
        }

        private void StartExchange(string question, IReadOnlyList<ChatAttachment> attachments)
        {
            if (question.Length == 0 || _run != null) return;

            PluginSettings settings = _context.Settings.Current;
            if (!settings.AiEnabled) return;

            ProviderSetup setup = _resolve(settings);
            if (!setup.IsReady) return;
            if (!ConfirmNotice(setup, settings)) return;

            ChatMessage answer;
            ChatMessage user = _session.AddExchange(question, out answer);
            user.Attachments = attachments ?? new ChatAttachment[0];
            ChatAttachment report = CollectChangeReport();
            if (report != null) user.Attachments = new[] { report }.Concat(user.Attachments).ToArray();
            answer.Provider = setup.Name;
            answer.Model = setup.Model;

            // 작업 폴더가 있으면 그 안을 읽는 도구를 준다. Design Ref: workspace-chat §15.4
            // 도구를 받지 않는다고 한 모델에는 처음부터 주지 않는다(Notepad++를 다시 켜면 다시 시도한다).
            WorkspaceTools tools = setup.SupportsTools && !_noToolModels.Contains(ToolModelKey(setup)) && _workspace != null && _workspace.Exists()
                ? new WorkspaceTools(_workspace, ToolFileTypes.Parse(_context.Settings.Current.ToolFileExtensions), _context.Settings.Current.ToolReadLines)
                : null;
            var request = new ChatRequest
            {
                Model = setup.Model,
                System = tools != null ? ChatText.WorkspacePrompt(_workspace.Name, tools.Types.Describe) : ChatText.SystemPrompt,
                Turns = _session.BuildHistory(user),
                MaxTokens = MaxTokens,
                Tools = tools?.Definitions,
            };

            var run = new Run { Answer = answer, Setup = setup };
            _run = run;

            PostTurn(user);
            PostTurn(answer);
            _timer.Start(FlushMs, Flush);

            CancellationToken cancellation = run.Cancellation.Token;
            _background(() =>
            {
                ChatResult result = null;
                Exception failure = null;
                try
                {
                    // 평문 키는 여기서 풀려 공급자 안에만 있다가 요청이 끝나면 사라진다.
                    IAiProvider provider = setup.Create();
                    result = RunToolLoop(provider, request, tools, run, cancellation);
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                _context.Ui.Post(() => Complete(run, result, failure));
            });
        }

        /// <summary>
        /// 답이 도구를 부르면 돌려서 결과를 붙여 다시 묻는다. 백그라운드에서 돈다. Design Ref: workspace-chat §15.4
        /// 상한을 넘는 호출에는 오류 결과를 주고, 그 뒤에도 부르면 멈춘다(run.LimitReached).
        /// </summary>
        private ChatResult RunToolLoop(IAiProvider provider, ChatRequest first, WorkspaceTools tools, Run run, CancellationToken cancellation)
        {
            var turns = new List<ChatTurn>(first.Turns);
            int calls = 0;
            long chars = 0;
            bool warned = false;

            while (true)
            {
                var request = new ChatRequest
                {
                    Model = first.Model,
                    System = first.System,
                    Turns = turns.ToArray(),
                    MaxTokens = first.MaxTokens,
                    Tools = first.Tools,
                };
                ChatResult result;
                try
                {
                    result = provider.StreamAsync(request, run, cancellation).GetAwaiter().GetResult();
                }
                catch (ProviderException ex) when (ex.Kind == ProviderErrorKind.ToolsUnsupported && request.Tools != null && run.Steps.Count == 0)
                {
                    // 도구를 받지 않는 모델이다. 도구와 작업 폴더 안내를 빼고 같은 질문을 다시 묻는다. Design Ref: workspace-chat §15.8
                    run.ToolsUnsupported = true;
                    request = new ChatRequest
                    {
                        Model = first.Model,
                        System = ChatText.SystemPrompt,
                        Turns = first.Turns,
                        MaxTokens = first.MaxTokens,
                    };
                    return provider.StreamAsync(request, run, cancellation).GetAwaiter().GetResult();
                }
                if (result.Stop != StopKind.ToolUse || tools == null) return result;

                if (warned)
                {
                    // 상한을 알린 뒤에도 부르면 멈춘다. 부른 것에는 결과를 붙여 둬야 다음 질문의 이력이 맞는다.
                    run.LimitReached = true;
                    var stopped = new ToolStep { Text = result.Text ?? "", Raw = result.Raw };
                    foreach (ToolCall call in result.ToolCalls)
                    {
                        stopped.Calls.Add(new ToolCallRecord
                        {
                            Id = call.Id,
                            Name = call.Name,
                            Input = call.Input,
                            Result = UiText.T(
                                "도구 호출 상한에 닿아 실행하지 않았다. 사용자가 [계속]을 누르면 이어서 할 수 있다.",
                                "Not run: the tool call limit was reached. The user can press [Continue] to carry on."),
                            IsError = true,
                            Summary = LimitSummary,
                        });
                    }
                    run.AddStep(stopped);
                    result.Stop = StopKind.Completed;
                    result.Text = "";
                    result.Raw = new JArray(new JObject
                    {
                        ["type"] = "text",
                        ["text"] = UiText.T("(도구 호출 상한에 닿아 여기서 멈췄다.)", "(Stopped here: the tool call limit was reached.)"),
                    });
                    return result;
                }

                var step = new ToolStep { Text = result.Text ?? "", Raw = result.Raw };
                foreach (ToolCall call in result.ToolCalls)
                {
                    cancellation.ThrowIfCancellationRequested();

                    ToolOutcome outcome;
                    Stopwatch clock = Stopwatch.StartNew();
                    if (calls >= MaxToolCalls || chars >= MaxToolChars)
                    {
                        warned = true;
                        outcome = new ToolOutcome(
                            UiText.T(
                                "도구 호출 상한에 닿았다(질문 하나에 " + MaxToolCalls + "번, 결과 " + MaxToolChars.ToString("N0") + "자). " +
                                "더 부르지 말고 지금까지 찾은 것으로 답하고, 더 볼 것이 있으면 사용자에게 범위를 좁혀 달라고 하라.",
                                "The tool call limit was reached (" + MaxToolCalls + " calls per question, " +
                                MaxToolChars.ToString("N0") + " characters of results). Call no more tools: answer with what you have found, " +
                                "and if more needs looking at, ask the user to narrow it down."),
                            true, LimitSummary);
                    }
                    else
                    {
                        outcome = tools.Run(call.Name, call.Input, cancellation);
                        calls++;
                        chars += outcome.Content.Length;
                    }

                    var record = new ToolCallRecord
                    {
                        Id = call.Id,
                        Name = call.Name,
                        Input = call.Input,
                        Result = outcome.Content,
                        IsError = outcome.IsError,
                        Summary = outcome.Summary,
                        References = outcome.References,
                        Proposal = outcome.Proposal,
                    };
                    step.Calls.Add(record);

                    // 경로와 내용은 남기지 않는다.
                    Logger.Info("Chat tool: name=" + call.Name + ", error=" + outcome.IsError + ", chars=" + outcome.Content.Length +
                                ", ms=" + clock.ElapsedMilliseconds);
                    int index = run.Steps.Sum(done => done.Calls.Count) + step.Calls.Count - 1;
                    _context.Ui.Post(() => PostTool(run, record, index));
                }

                run.AddStep(step);
                turns.Add(new ChatTurn(ChatRole.Assistant, step.Text, provider.Name, step.Raw));
                turns.Add(ChatTurn.ForToolResults(step.Calls.Select(call => new ToolResult(call.Id, call.Result, call.IsError)).ToArray()));
            }
        }

        /// <summary>
        /// 외부 서버로 처음 보내기 전에 무엇이 나가는지 알리고 확인을 받는다. Design Ref: workspace-chat §14.8 (FR-30)
        /// </summary>
        private bool ConfirmNotice(ProviderSetup setup, PluginSettings settings)
        {
            string target = setup.NoticeTarget;
            if (target == null) return true;
            if (settings.AiNoticeAccepted.Any(accepted => string.Equals(accepted, target, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (!_context.Dialogs.Confirm(ChatText.Notice(target)))
            {
                Logger.Info("Chat: the user declined to send to " + target);
                return false;
            }

            _context.Settings.Update(changed => changed.AiNoticeAccepted.Add(target));
            Logger.Info("Chat: the user accepted sending to " + target);
            return true;
        }

        // ── 받기 ─────────────────────────────────────────────────────────────

        private void Flush()
        {
            Run run = _run;
            if (run == null) return;
            _timer.Start(FlushMs, Flush);

            // 앞선 변환이 끝나지 않았으면 이번 차례는 건너뛴다. 모인 조각은 다음 차례에 함께 그린다.
            string text;
            bool thinking;
            if (run.Rendering || !run.Take(out text, out thinking)) return;

            run.Answer.Text = text;
            run.Rendering = true;
            string id = run.Answer.Id;

            // 긴 답을 매번 다시 그리면 UI 스레드가 끊기므로 변환은 백그라운드에서 한다. Design Ref: workspace-chat §14.9
            _background(() =>
            {
                string html = null;
                try
                {
                    html = _renderer.Render(text).Html;
                }
                catch (Exception ex)
                {
                    Logger.Error("Chat: rendering a partial answer failed", ex);
                }

                _context.Ui.Post(() =>
                {
                    run.Rendering = false;
                    // 그 사이 답이 끝났거나 대화를 비웠으면 버린다. 끝난 답은 chat.done이 그린다.
                    if (!ReferenceEquals(run, _run) || html == null || !_context.Web.IsReady) return;
                    _context.Web.Post("chat.delta", new { id, html, thinking });
                });
            });
        }

        private void Complete(Run run, ChatResult result, Exception failure)
        {
            // 그 사이 대화를 비웠으면 늦게 온 결과는 버린다.
            if (!ReferenceEquals(run, _run)) return;

            _run = null;
            _timer.Stop();
            long elapsed = run.Clock.ElapsedMilliseconds;
            ChatMessage answer = run.Answer;
            string prefix = "provider=" + run.Setup.Name + ", model=" + run.Setup.Model;

            answer.Steps = run.Steps;
            if (run.ToolsUnsupported)
            {
                _noToolModels.Add(ToolModelKey(run.Setup));
                Logger.Info("Chat tools: unsupported by the model, answered without tools");
                if (_context.Web.IsReady) _context.Web.Post("chat.notice", new { text = ChatText.ToolsUnsupported(run.Setup.Model), kind = "info" });
            }
            if (result != null)
            {
                // 도구를 불렀으면 모든 차례의 글을 이은 것이 답이다.
                answer.Text = answer.Steps.Count > 0 ? run.Text : result.Text ?? "";
                answer.Raw = result.Raw;
                answer.InputTokens = result.InputTokens;
                answer.OutputTokens = result.OutputTokens;
                if (!string.IsNullOrEmpty(result.Model)) answer.Model = result.Model;
                answer.State = result.Stop == StopKind.MaxTokens ? ChatMessageState.MaxTokens
                    : result.Stop == StopKind.Refused ? ChatMessageState.Refused
                    : ChatMessageState.Completed;
                // 상한에 닿아도 받은 데까지는 끝난 답이다. [계속]으로 이어 간다. Design Ref: workspace-chat §15.7
                answer.ToolLimitReached = run.LimitReached;
                if (answer.Steps.Count > 0)
                {
                    Logger.Info("Chat tools: steps=" + answer.Steps.Count + ", calls=" + answer.ToolCalls.Count() +
                                ", errors=" + answer.ToolCalls.Count(call => call.IsError) +
                                ", chars=" + answer.ToolCalls.Sum(call => (long)call.Result.Length) + ", limit=" + run.LimitReached);
                }

                Logger.Info("Chat request done: " + prefix + ", served=" + result.Model + ", stop=" + result.Stop +
                            ", request_id=" + result.RequestId + ", in=" + result.InputTokens +
                            ", out=" + result.OutputTokens + ", cacheRead=" + result.CacheReadTokens +
                            ", ms=" + elapsed +
                            (result.Diagnostics.Count > 0 ? ", unknown=" + string.Join("|", result.Diagnostics) : ""));
            }
            else
            {
                // 받은 데까지는 화면에 남긴다.
                answer.Text = run.Text;

                var provider = failure as ProviderException;
                if (failure is OperationCanceledException)
                {
                    answer.State = ChatMessageState.Cancelled;
                    Logger.Info("Chat request cancelled: " + prefix + ", ms=" + elapsed);
                }
                else if (provider != null)
                {
                    answer.State = ChatMessageState.Error;
                    answer.Error = ChatText.Describe(provider, run.Setup.Local);
                    // 서버가 준 오류 글에는 요청 내용이 섞여 올 수 있어 남기지 않는다.
                    Logger.Info("Chat request failed: " + prefix + ", kind=" + provider.Kind +
                                ", status=" + provider.StatusCode + ", type=" + provider.ErrorType +
                                ", code=" + provider.ErrorCode + ", request_id=" + provider.RequestId +
                                ", cause=" + (provider.InnerException != null ? provider.InnerException.GetType().Name : "") +
                                ", ms=" + elapsed);
                }
                else
                {
                    answer.State = ChatMessageState.Error;
                    answer.Error = UiText.T(
                        "요청을 처리하지 못했습니다. 자세한 내용은 로그를 확인해 주세요.",
                        "The request could not be handled. See the log for details.");
                    Logger.Error("Chat request failed unexpectedly: " + prefix + ", ms=" + elapsed, failure);
                }
            }

            run.Cancellation.Dispose();
            RenderFinal(answer);
            Persist();

            if (_context.Web.IsReady)
            {
                _context.Web.Post("chat.done", new
                {
                    id = answer.Id,
                    html = answer.Html,
                    state = answer.StateName,
                    error = answer.Error,
                    toolLimit = answer.ToolLimitReached ? ChatText.ToolLimitReached(MaxToolCalls) : null,
                    codeBlocks = answer.CodeBlocks.Count,
                });
            }
            PostState();
        }

        /// <summary>진행 중인 요청을 취소하고 결과를 기다리지 않는다.</summary>
        private void Abandon()
        {
            Run run = _run;
            if (run == null) return;

            _run = null;
            _timer.Stop();
            run.Answer.Text = run.Text;
            run.Answer.Steps = run.Steps;
            run.Answer.State = ChatMessageState.Cancelled;
            run.Cancellation.Cancel();
            RenderFinal(run.Answer);
            Persist();
        }

        /// <summary>대화를 바꿔 보여준다.</summary>
        private void Show(ChatSession session)
        {
            _session = session;
            foreach (ChatMessage message in session.Messages)
            {
                if (message.Role == ChatRole.Assistant) RenderFinal(message);
            }
            PostConversations();
            PostConversation();
            PostState();
        }

        /// <summary>지금 대화를 기록에 남기고 목록을 고친다. 질문이 없는 대화는 남기지 않는다.</summary>
        private void Persist()
        {
            if (_history == null || _folderKey == null || _session.Messages.Count == 0) return;

            _session.UpdatedAt = _now();
            if (!_history.Save(_folderKey, _workFolder, _session)) return;

            _conversations.RemoveAll(item => item.Id == _session.Id);
            _conversations.Insert(0, new ConversationSummary(_session.Id, _session.Title, _session.UpdatedAt));
            PostConversations();
        }

        /// <summary>끝난 답을 한 번 그려 둔다. 다시 보낼 때(패널을 다시 열 때)도 이것을 쓴다.</summary>
        private void RenderFinal(ChatMessage answer)
        {
            // 거절된 답은 받은 글을 보여주지 않는다.
            RenderedAnswer rendered = answer.State == ChatMessageState.Refused
                ? RenderedAnswer.Empty
                : _renderer.Render(answer.Text);
            answer.Html = rendered.Html;
            answer.CodeBlocks = rendered.CodeBlocks;
        }

        // ── 웹으로 ───────────────────────────────────────────────────────────

        private void PostState()
        {
            if (!_context.Web.IsReady) return;

            PluginSettings settings = _context.Settings.Current;
            ProviderSetup setup = _resolve(settings);
            _context.Web.Post("chat.state", new
            {
                ready = settings.AiEnabled && setup.IsReady,
                reason = setup.Reason,
                provider = setup.DisplayName,
                model = setup.Model,
                busy = _run != null,
            });
        }

        private void PostConversation()
        {
            if (!_context.Web.IsReady) return;

            _context.Web.Post("chat.conversation", new
            {
                id = _session.Id,
                title = _session.Title,
                turns = _session.Messages.Select(Describe).ToArray(),
            });
        }

        /// <summary>입력창 위의 알림 줄. 보내지 못한 이유를 알린다. 질문은 입력창에 남는다.</summary>
        private void PostNotice(string text)
        {
            Logger.Info("Chat: did not send: " + text);
            if (_context.Web.IsReady) _context.Web.Post("chat.notice", new { text, kind = "error" });
        }

        private void PostConversations()
        {
            if (!_context.Web.IsReady) return;

            _context.Web.Post("chat.conversations", new
            {
                items = _conversations.Select(item => new
                {
                    id = item.Id,
                    title = item.Title,
                    updatedAt = item.UpdatedAt.ToString("o", CultureInfo.InvariantCulture),
                }).ToArray(),
                currentId = _session.Id,
            });
        }

        /// <summary>도구 호출 하나가 끝났다. 답 말풍선의 도구 목록에 더한다.</summary>
        private void PostTool(Run run, ToolCallRecord record, int index)
        {
            if (!ReferenceEquals(run, _run) || !_context.Web.IsReady) return;
            _context.Web.Post("chat.tool", DescribeTool(run.Answer.Id, record, index));
        }

        private static object DescribeTool(string id, ToolCallRecord record, int index)
        {
            return new
            {
                id,
                index,
                name = record.Name,
                summary = record.Summary,
                error = record.IsError,
                refs = record.References.Select(reference => new { label = reference.Label }).ToArray(),
                proposal = record.Proposal == null ? null : DescribeProposal(record.Proposal),
            };
        }

        /// <summary>화면에 보낼 변경안. 비교 글은 앞부분만 보낸다(전체는 [비교]가 Notepad++ 탭으로 연다).</summary>
        private static object DescribeProposal(ChangeProposal proposal)
        {
            return new
            {
                id = proposal.Id,
                summary = proposal.Summary,
                files = proposal.Files.Select(file =>
                {
                    string[] lines = file.Diff.Replace("\r\n", "\n").Split('\n').Skip(2).ToArray();   // ---, +++ 줄은 뺀다
                    return new
                    {
                        path = file.Path,
                        created = file.Created,
                        added = file.Added,
                        removed = file.Removed,
                        state = file.State.ToString().ToLowerInvariant(),
                        message = file.Message,
                        preview = string.Join("\n", lines.Take(PreviewLines)).TrimEnd('\n'),
                        truncated = lines.Length > PreviewLines + 1,
                    };
                }).ToArray(),
            };
        }

        private void PostTurn(ChatMessage message)
        {
            if (_context.Web.IsReady) _context.Web.Post("chat.turn", Describe(message));
        }

        /// <summary>말풍선 하나. 질문은 글자 그대로(text), 답은 그린 HTML(html)로 보낸다.</summary>
        private object Describe(ChatMessage message)
        {
            if (message.Role == ChatRole.User)
            {
                return new
                {
                    id = message.Id,
                    role = "user",
                    text = message.Text,
                    state = message.StateName,
                    attachments = message.Attachments.Select(item => new { kind = item.Kind, name = item.Name, lines = item.Lines }).ToArray(),
                };
            }

            string html = message.Html ?? (message.Text.Length > 0 ? _renderer.Render(message.Text).Html : "");
            return new
            {
                id = message.Id,
                role = "assistant",
                html,
                state = message.StateName,
                error = message.Error,
                toolLimit = message.ToolLimitReached ? ChatText.ToolLimitReached(MaxToolCalls) : null,
                codeBlocks = message.CodeBlocks.Count,
                tools = message.ToolCalls.Select((call, index) => DescribeTool(message.Id, call, index)).ToArray(),
            };
        }
    }
}
