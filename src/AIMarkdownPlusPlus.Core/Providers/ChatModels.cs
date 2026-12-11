using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Core.Providers
{
    // Design Ref: workspace-chat §14.3 공급자 계약

    public enum ChatRole
    {
        User,
        Assistant,
    }

    /// <summary>모델에게 알려 주는 도구 하나. Design Ref: workspace-chat §15.2</summary>
    public sealed class ToolDefinition
    {
        public ToolDefinition(string name, string description, JObject inputSchema)
        {
            Name = name;
            Description = description;
            InputSchema = inputSchema;
        }

        public string Name { get; }

        public string Description { get; }

        /// <summary>JSON Schema. additionalProperties: false로 쓴다(strict).</summary>
        public JObject InputSchema { get; }
    }

    /// <summary>모델이 부른 도구 하나.</summary>
    public sealed class ToolCall
    {
        public ToolCall(string id, string name, JObject input)
        {
            Id = id;
            Name = name;
            Input = input;
        }

        public string Id { get; }

        public string Name { get; }

        /// <summary>입력. 공급자가 읽지 못했으면 null(오류 결과를 돌려준다).</summary>
        public JObject Input { get; }
    }

    /// <summary>도구 호출 하나의 결과. 호출과 같은 순서로 돌려준다.</summary>
    public sealed class ToolResult
    {
        public ToolResult(string toolUseId, string content, bool isError)
        {
            ToolUseId = toolUseId;
            Content = content ?? "";
            IsError = isError;
        }

        public string ToolUseId { get; }

        public string Content { get; }

        public bool IsError { get; }
    }

    /// <summary>대화의 한 차례.</summary>
    public sealed class ChatTurn
    {
        public ChatTurn(ChatRole role, string text, string provider = null, JArray raw = null)
        {
            Role = role;
            Text = text ?? "";
            Provider = provider;
            Raw = raw;
        }

        /// <summary>도구 결과만 담은 user 차례.</summary>
        public static ChatTurn ForToolResults(IReadOnlyList<ToolResult> results)
        {
            return new ChatTurn(ChatRole.User, "") { ToolResults = results };
        }

        /// <summary>user 차례가 도구 결과일 때만 있다. 이 차례 바로 앞의 assistant 차례가 도구를 불렀다.</summary>
        public IReadOnlyList<ToolResult> ToolResults { get; private set; }

        public ChatRole Role { get; }

        public string Text { get; }

        /// <summary>이 차례를 만든 공급자의 이름. assistant 차례에만 있다.</summary>
        public string Provider { get; }

        /// <summary>
        /// 공급자가 돌려준 assistant 메시지의 내용 블록 그대로. 같은 공급자로 이어 갈 때 고치지 않고 다시 보낸다.
        /// 다른 공급자는 이것을 읽지 않고 Text만 쓴다.
        /// </summary>
        public JArray Raw { get; }
    }

    public sealed class ChatRequest
    {
        public string Model { get; set; }

        public string System { get; set; }

        /// <summary>오래된 것부터. 마지막은 user 차례다.</summary>
        public IReadOnlyList<ChatTurn> Turns { get; set; }

        public int MaxTokens { get; set; }

        /// <summary>쓸 수 있는 도구. 비어 있으면 도구 없이 묻는다.</summary>
        public IReadOnlyList<ToolDefinition> Tools { get; set; }
    }

    public enum StopKind
    {
        Completed,
        MaxTokens,
        Refused,
        /// <summary>도구를 불렀다. ToolCalls를 돌리고 결과를 붙여 다시 묻는다.</summary>
        ToolUse,
    }

    public sealed class ChatResult
    {
        public StopKind Stop { get; set; }

        public string Text { get; set; } = "";

        public JArray Raw { get; set; }

        /// <summary>Stop이 ToolUse일 때 부른 도구들. 블록의 순서대로.</summary>
        public List<ToolCall> ToolCalls { get; } = new List<ToolCall>();

        /// <summary>답을 만든 모델. 요청한 모델과 다를 수 있다(공급자가 다른 모델로 넘겼을 때).</summary>
        public string Model { get; set; }

        public long InputTokens { get; set; }

        public long OutputTokens { get; set; }

        public long CacheReadTokens { get; set; }

        public string RequestId { get; set; }

        /// <summary>
        /// 이 코드가 모르는 이벤트나 값의 이름. 내용은 담지 않는다. 호출한 쪽이 로그에 남긴다.
        /// </summary>
        public List<string> Diagnostics { get; } = new List<string>();
    }

    /// <summary>스트림의 조각을 받는다. 백그라운드 스레드에서 불린다.</summary>
    public interface IChatStreamSink
    {
        void OnText(string text);

        /// <summary>모델이 생각을 시작했거나 끝냈다. 생각의 내용은 오지 않는다.</summary>
        void OnThinking(bool active);
    }

    /// <summary>공급자가 알려 준 모델 하나.</summary>
    public sealed class ModelInfo
    {
        public ModelInfo(string id, string displayName = null)
        {
            Id = id ?? "";
            DisplayName = string.IsNullOrEmpty(displayName) ? Id : displayName;
        }

        public string Id { get; }

        public string DisplayName { get; }
    }

    /// <summary>
    /// AI 공급자. 조각은 sink로, 끝난 결과는 반환값으로 준다.
    /// 취소는 OperationCanceledException으로, 실패는 ProviderException으로 끝난다. 그 밖의 예외를 내지 않는다.
    /// </summary>
    public interface IAiProvider
    {
        /// <summary>"claude" 같은 이름. ChatTurn.Provider에 적힌다.</summary>
        string Name { get; }

        Task<ChatResult> StreamAsync(ChatRequest request, IChatStreamSink sink, CancellationToken cancellation);

        /// <summary>
        /// 쓸 수 있는 모델 목록. 설정 창의 [연결 확인]이 부른다(연결과 키를 함께 확인한다).
        /// 다시 시도하지 않는다: 사람이 기다리고 있다.
        /// </summary>
        Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancellation);
    }
}
