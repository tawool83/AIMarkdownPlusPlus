using System;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>
    /// AI 채팅 모듈. 채팅 패널(chat.html)의 주인이다. Design Ref: workspace-chat §4.4, §5.3
    ///
    /// 작업 폴더의 흐름은 WorkspaceController가, 대화는 ChatController가 맡는다. 여기서는 웹 메시지를 둘에 잇는다.
    /// </summary>
    public sealed class ChatModule : IFeatureModule
    {
        private ModuleContext _context;
        private WorkspaceController _workspace;
        private ProviderFactory _providers;
        private ChatController _chat;

        public string Name => "chat";

        /// <summary>웹이 작업 폴더 상태를 화면에 반영했다. 진단과 smoke test에 쓴다.</summary>
        public event Action<JObject> Rendered;

        public void Initialize(ModuleContext context)
        {
            _context = context;
            _workspace = new WorkspaceController(context);
            _providers = ProviderFactory.FromEnvironment();
            var history = new ChatHistoryStore(new RecordStore(context.Host.ConfigDirectory, "chats"));
            _chat = new ChatController(context, _providers.Resolve, history: history);

            // 대화 기록은 작업 폴더마다 따로다. Design Ref: workspace-chat §14.7 기록
            _chat.SetWorkFolder(_workspace.Current != null ? _workspace.Current.Root : null);
            _workspace.Changed += workspace => _chat.SetWorkFolder(workspace != null ? workspace.Root : null);

            // 웹에서 오는 메시지는 경로를 싣지 않는다. 폴더는 호스트의 선택 창으로만 정한다. Design Ref: workspace-chat §7
            context.Web.On("chat.rendered", OnRendered);
            // 폴더 선택 창은 모달이다. WebView2의 메시지 처리기 안에서 띄우지 않고 처리기가 끝난 뒤에 띄운다.
            context.Web.On("chat.pickWorkspace", payload => context.Ui.Post(() => _workspace.Pick()));
            context.Web.On("chat.revealWorkspace", payload => _workspace.Reveal());

            // 대화. 웹이 보내는 것 가운데 사용자 입력은 질문 글 하나뿐이다. Design Ref: workspace-chat §14.10
            // 보내기는 확인 창을 띄울 수 있으므로 처리기가 끝난 뒤에 한다.
            context.Web.On("chat.send", payload =>
            {
                string text = (string)payload["text"];
                bool attachDocument = (bool?)payload["attachDocument"] ?? false;
                bool attachSelection = (bool?)payload["attachSelection"] ?? false;
                context.Ui.Post(() => _chat.Send(text, attachDocument, attachSelection));
            });
            context.Web.On("chat.cancel", payload => _chat.Cancel());
            context.Web.On("chat.retry", payload => context.Ui.Post(() => _chat.Retry()));
            context.Web.On("chat.new", payload => _chat.NewConversation());
            context.Web.On("chat.open", payload => _chat.OpenConversation((string)payload["id"]));
            // 지우기는 확인 창을 띄우므로 처리기가 끝난 뒤에 한다.
            context.Web.On("chat.delete", payload =>
            {
                string id = (string)payload["id"];
                context.Ui.Post(() => _chat.DeleteConversation(id));
            });
            context.Web.On("chat.openSettings", payload => context.Ui.Post(() => context.App.OpenSettings()));
            context.Web.On("chat.continue", payload => context.Ui.Post(() => _chat.Continue()));
            context.Web.On("chat.openLink", payload => _chat.OpenLink((string)payload["href"]));

            // 코드 블록: 웹은 말풍선 ID와 순번, 동작만 보낸다. 넣을 글은 호스트가 가진 목록에서 꺼낸다.
            context.Web.On("chat.code", payload =>
            {
                string id = (string)payload["id"];
                int block = (int?)payload["block"] ?? -1;
                string mode = (string)payload["mode"];
                context.Ui.Post(() => _chat.UseCode(id, block, mode));
            });

            context.Web.On("chat.continueTools", payload => context.Ui.Post(() => _chat.ContinueTools()));

            // 변경안: 적용, 거절, 비교, 되돌리기. 웹은 말풍선 ID와 순번만 보낸다. Design Ref: workspace-chat §15.6, §15.7
            context.Web.On("chat.proposal", payload =>
            {
                string id = (string)payload["id"];
                int index = (int?)payload["index"] ?? -1;
                int file = (int?)payload["file"] ?? -1;
                string action = (string)payload["action"];
                context.Ui.Post(() => _chat.HandleProposal(id, index, file, action));
            });

            // 도구 결과의 근거: 웹은 말풍선 ID와 순번만 보낸다. 경로는 호스트가 가진 기록에서 꺼낸다. Design Ref: workspace-chat §15.4
            context.Web.On("chat.openRef", payload =>
            {
                string id = (string)payload["id"];
                int index = (int?)payload["index"] ?? -1;
                int reference = (int?)payload["ref"] ?? -1;
                context.Ui.Post(() => _chat.OpenReference(id, index, reference));
            });
        }

        /// <summary>설정 창의 [연결 확인]. 조립 지점(PluginRoot)이 설정 창에 넘긴다.</summary>
        internal IAiConnectionProbe ConnectionProbe => _providers;

        /// <summary>질문을 보낸다. smoke test가 쓴다.</summary>
        internal void Ask(string text, bool attachDocument)
        {
            _chat.Send(text, attachDocument);
        }

        /// <summary>마지막 답의 변경안 모두에 apply나 diff를 누른다. smoke test가 버튼을 누르는 대신 쓴다.</summary>
        internal int ActOnLastProposals(string action)
        {
            return _chat.ActOnLastProposals(action);
        }

        public void Execute(string commandKey)
        {
            // 패널 여닫기는 호스트가 처리한다.
            switch (commandKey)
            {
                case ChatManifest.PickWorkspace:
                    _workspace.Pick();
                    break;
                case ChatManifest.UseCurrentFolder:
                    _workspace.UseCurrentFolder();
                    break;
                default:
                    Logger.Warn("Chat: unknown command " + commandKey);
                    break;
            }
        }

        public void OnNotification(NppNotification notification)
        {
        }

        public void OnPanelVisibilityChanged(bool visible)
        {
            // 패널을 다시 열면 폴더가 아직 있는지 확인하고 수를 새로 센다.
            // 페이지가 아직 준비되지 않았으면 OnWebReady가 한다 (처음 열 때 두 번 세지 않는다).
            if (visible && _context.Web.IsReady) _workspace.Refresh();
        }

        public void OnWebReady()
        {
            // 새로 로드된 페이지는 이전 상태를 모른다.
            _workspace.Refresh();
            _chat.OnWebReady();
        }

        public void OnSettingsChanged(PluginSettings settings)
        {
            _workspace.OnSettingsChanged(settings);
            _chat.OnSettingsChanged(settings);
        }

        public void Shutdown()
        {
            if (_chat != null) _chat.Shutdown();
            if (_workspace != null) _workspace.Shutdown();
            if (_providers != null) _providers.Dispose();
        }

        private void OnRendered(JObject payload)
        {
            // 경로도 대화 내용도 싣지 않는다. 상태와 수만 남긴다.
            Logger.Info("Chat rendered: state=" + (string)payload["state"] +
                        ", scanning=" + (string)payload["scanning"] +
                        ", documents=" + (string)payload["documentCount"] +
                        ", ready=" + (string)payload["ready"] +
                        ", busy=" + (string)payload["busy"] +
                        ", turns=" + (string)payload["turns"] +
                        ", conversations=" + (string)payload["conversations"] +
                        ", last=" + (string)payload["lastState"] +
                        ", codeBlocks=" + (string)payload["lastCodeBlocks"] +
                        ", highlighted=" + (string)payload["lastHighlighted"]);

            Action<JObject> handler = Rendered;
            if (handler != null) handler(payload);
        }
    }
}
