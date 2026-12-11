using System;
using System.Collections.Generic;
using System.Linq;
using AIMarkdownPlusPlus.Core.Providers;
using AIMarkdownPlusPlus.Core.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Markdown;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Chat
{
    public enum ChatMessageState
    {
        /// <summary>user 차례이거나, 끝까지 받은 답.</summary>
        Completed,
        Streaming,
        /// <summary>길이 한도에 닿아 끊긴 답. 받은 데까지는 온전하다.</summary>
        MaxTokens,
        Refused,
        Cancelled,
        Error,
    }

    /// <summary>도구 호출 하나와 그 결과. Design Ref: workspace-chat §15.4</summary>
    public sealed class ToolCallRecord
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public JObject Input { get; set; }

        /// <summary>모델에게 돌려준 글(파일 내용이 들어 있을 수 있다).</summary>
        public string Result { get; set; } = "";

        public bool IsError { get; set; }

        /// <summary>화면의 한 줄 요약.</summary>
        public string Summary { get; set; } = "";

        /// <summary>누르면 여는 근거(파일과 줄).</summary>
        public IReadOnlyList<ToolReference> References { get; set; } = new ToolReference[0];

        /// <summary>propose_changes가 낸 변경안. 사용자의 적용·거절이 여기에 남는다. Design Ref: workspace-chat §15.6</summary>
        public ChangeProposal Proposal { get; set; }
    }

    /// <summary>답 안에서 도구를 부른 차례 하나: 그때 받은 블록과 글, 부른 도구들.</summary>
    public sealed class ToolStep
    {
        public string Text { get; set; } = "";

        public JArray Raw { get; set; }

        public List<ToolCallRecord> Calls { get; } = new List<ToolCallRecord>();
    }

    /// <summary>화면에 보이는 말풍선 하나.</summary>
    public sealed class ChatMessage
    {
        public ChatMessage(string id, ChatRole role, string text)
        {
            Id = id;
            Role = role;
            Text = text ?? "";
        }

        public string Id { get; }

        public ChatRole Role { get; }

        public string Text { get; set; }

        public ChatMessageState State { get; set; } = ChatMessageState.Completed;

        /// <summary>사용자에게 보이는 오류 글. State가 Error일 때만 있다.</summary>
        public string Error { get; set; }

        /// <summary>도구 호출 상한에 닿아 멈춘 답. 화면에 [계속]이 붙는다. Design Ref: workspace-chat §15.7</summary>
        public bool ToolLimitReached { get; set; }

        public string Provider { get; set; }

        public string Model { get; set; }

        /// <summary>공급자가 돌려준 내용 블록(마지막 차례의 것). 끝까지 받은 답에만 있다.</summary>
        public JArray Raw { get; set; }

        /// <summary>
        /// 마지막 답 앞에 도구를 부른 차례들. 없으면 비어 있다. Text는 모든 차례의 글을 이은 것이다.
        /// Design Ref: workspace-chat §15.4
        /// </summary>
        public List<ToolStep> Steps { get; set; } = new List<ToolStep>();

        /// <summary>모든 차례의 도구 호출을 순서대로. 화면의 순번이 이 순서다.</summary>
        public IEnumerable<ToolCallRecord> ToolCalls => Steps.SelectMany(step => step.Calls);

        /// <summary>질문에 붙인 문서와 선택 영역. 화면에는 이름과 줄 수만 보인다.</summary>
        public IReadOnlyList<ChatAttachment> Attachments { get; set; } = new ChatAttachment[0];

        /// <summary>이 답에 쓴 토큰 수. 기록에만 남긴다.</summary>
        public long InputTokens { get; set; }

        public long OutputTokens { get; set; }

        /// <summary>답을 그린 HTML. 받기가 끝나면 채운다. 받는 중에는 null.</summary>
        public string Html { get; set; }

        /// <summary>답의 코드 블록 원문. 순번은 HTML의 data-code다. 코드 넣기는 이 목록에서만 꺼낸다.</summary>
        public IReadOnlyList<CodeSnippet> CodeBlocks { get; set; } = new CodeSnippet[0];

        /// <summary>웹에 보내는 상태 이름. Design Ref: workspace-chat §14.10</summary>
        public string StateName
        {
            get
            {
                switch (State)
                {
                    case ChatMessageState.Streaming: return "streaming";
                    case ChatMessageState.MaxTokens: return "max-tokens";
                    case ChatMessageState.Refused: return "refused";
                    case ChatMessageState.Cancelled: return "cancelled";
                    case ChatMessageState.Error: return "error";
                    default: return "completed";
                }
            }
        }
    }

    /// <summary>
    /// 대화 한 건. ChatHistoryStore가 파일로 남긴다. Design Ref: workspace-chat §14.7
    /// 차례는 항상 질문 하나와 답 하나의 짝으로 쌓인다.
    /// </summary>
    public sealed class ChatSession
    {
        private static readonly Random Ids = new Random();

        private readonly List<ChatMessage> _messages = new List<ChatMessage>();
        private int _nextId;

        public ChatSession(string id, DateTime createdAt)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            CreatedAt = createdAt;
            UpdatedAt = createdAt;
        }

        /// <summary>새 대화. ID는 시각과 임의 값이다(파일 이름이 된다: 영문 소문자, 숫자, '-').</summary>
        public static ChatSession Start(DateTime now)
        {
            int random;
            lock (Ids) random = Ids.Next(0x10000);
            string id = now.ToUniversalTime().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) +
                        "-" + random.ToString("x4", System.Globalization.CultureInfo.InvariantCulture);
            return new ChatSession(id, now.ToUniversalTime());
        }

        public string Id { get; }

        /// <summary>첫 질문의 앞부분. 아직 질문이 없으면 null.</summary>
        public string Title { get; set; }

        public DateTime CreatedAt { get; }

        public DateTime UpdatedAt { get; set; }

        public IReadOnlyList<ChatMessage> Messages => _messages;

        /// <summary>질문과, 그 답이 들어갈 빈 말풍선을 더한다.</summary>
        public ChatMessage AddExchange(string question, out ChatMessage answer)
        {
            if (Title == null) Title = ChatHistoryStore.TitleOf(question);
            ChatMessage user = Append(ChatRole.User, question);
            answer = Append(ChatRole.Assistant, "");
            answer.State = ChatMessageState.Streaming;
            return user;
        }

        /// <summary>말풍선 하나를 그대로 더한다. 기록을 읽을 때 쓴다.</summary>
        internal ChatMessage Append(ChatRole role, string text)
        {
            var message = new ChatMessage(NextId(), role, text);
            _messages.Add(message);
            return message;
        }

        /// <summary>질문과 답이 번갈아 짝을 이루는가. 기록을 읽은 뒤 검사한다.</summary>
        internal bool IsWellFormed
        {
            get
            {
                if (_messages.Count % 2 != 0) return false;
                for (int i = 0; i < _messages.Count; i++)
                {
                    if (_messages[i].Role != (i % 2 == 0 ? ChatRole.User : ChatRole.Assistant)) return false;
                }
                return true;
            }
        }

        public ChatMessage Find(string id)
        {
            foreach (ChatMessage message in _messages)
            {
                if (message.Id == id) return message;
            }
            return null;
        }

        /// <summary>마지막 말풍선. 없으면 null.</summary>
        public ChatMessage Last => _messages.Count > 0 ? _messages[_messages.Count - 1] : null;

        /// <summary>
        /// 마지막 답이 끝까지 오지 않았으면(오류, 중단, 거절) 그 질문과 답을 빼고 질문을 돌려준다(첨부도 함께).
        /// 다시 시도할 것이 없으면 null.
        /// </summary>
        public ChatMessage RemoveLastFailedExchange()
        {
            if (_messages.Count < 2) return null;

            ChatMessage answer = _messages[_messages.Count - 1];
            ChatMessage user = _messages[_messages.Count - 2];
            if (answer.Role != ChatRole.Assistant || user.Role != ChatRole.User) return null;
            if (answer.State != ChatMessageState.Error && answer.State != ChatMessageState.Cancelled &&
                answer.State != ChatMessageState.Refused)
            {
                return null;
            }

            _messages.RemoveRange(_messages.Count - 2, 2);
            return user;
        }

        /// <summary>
        /// 공급자에게 보낼 이력. 끝까지 받은 답과 그 질문만 넣고, 그 뒤에 지금의 질문을 붙인다.
        /// 끝나지 않은 답(오류, 중단, 거절)은 화면에는 남지만 여기서는 질문과 함께 뺀다:
        /// 반쯤 받은 블록을 다시 보내면 공급자가 요청을 거절한다. Design Ref: workspace-chat §14.4
        /// </summary>
        public IReadOnlyList<ChatTurn> BuildHistory(ChatMessage currentQuestion)
        {
            var turns = new List<ChatTurn>();

            for (int i = 0; i + 1 < _messages.Count; i += 2)
            {
                ChatMessage user = _messages[i];
                ChatMessage answer = _messages[i + 1];
                if (ReferenceEquals(user, currentQuestion)) break;

                bool whole = answer.State == ChatMessageState.Completed || answer.State == ChatMessageState.MaxTokens;
                bool empty = answer.Text.Length == 0 && (answer.Raw == null || answer.Raw.Count == 0);
                if (!whole || empty) continue;

                turns.Add(new ChatTurn(ChatRole.User, ChatContextBuilder.Compose(user.Attachments, user.Text)));
                // 도구를 부른 차례도 받은 그대로 다시 넣는다. 앞부분을 고치지 않아야 캐시와 생각 블록이 유효하다.
                foreach (ToolStep step in answer.Steps) turns.AddRange(StepTurns(step, answer.Provider));
                turns.Add(new ChatTurn(ChatRole.Assistant, answer.Text, answer.Provider, answer.Raw));
            }

            // 앞의 질문에 붙인 문서도 다시 보낸다. 이어서 묻는 질문이 그 문서를 가리킬 수 있다.
            turns.Add(new ChatTurn(ChatRole.User, ChatContextBuilder.Compose(currentQuestion.Attachments, currentQuestion.Text)));
            return turns;
        }

        /// <summary>도구를 부른 차례 하나 → assistant 차례와 그 결과의 user 차례.</summary>
        internal static IEnumerable<ChatTurn> StepTurns(ToolStep step, string provider)
        {
            yield return new ChatTurn(ChatRole.Assistant, step.Text, provider, step.Raw);
            yield return ChatTurn.ForToolResults(step.Calls.Select(call => new ToolResult(call.Id, call.Result, call.IsError)).ToArray());
        }

        private string NextId()
        {
            return "m" + (++_nextId).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
