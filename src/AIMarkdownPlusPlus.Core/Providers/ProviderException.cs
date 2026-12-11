using System;

namespace AIMarkdownPlusPlus.Core.Providers
{
    public enum ProviderErrorKind
    {
        Auth,
        Billing,
        RateLimit,
        Overloaded,
        ModelNotFound,
        TooLarge,
        InvalidRequest,
        Network,
        Timeout,
        Server,
        Protocol,

        /// <summary>모델이 도구 호출을 받지 않는다(Ollama: "... does not support tools"). 도구 없이 다시 물을 수 있다.</summary>
        ToolsUnsupported,
    }

    /// <summary>
    /// 공급자 호출의 실패. Design Ref: workspace-chat §14.4 오류 분류
    ///
    /// Message에는 종류와 상태만 넣는다. 서버가 준 글(ServerMessage)에는 요청 내용이 섞여 올 수 있으므로
    /// 따로 두고, 로그에는 남기지 않는다.
    /// </summary>
    public sealed class ProviderException : Exception
    {
        public ProviderException(ProviderErrorKind kind, int? statusCode = null, Exception inner = null)
            : base("AI provider request failed: " + kind + (statusCode.HasValue ? " (HTTP " + statusCode.Value + ")" : ""), inner)
        {
            Kind = kind;
            StatusCode = statusCode;
            Retryable = kind == ProviderErrorKind.RateLimit || kind == ProviderErrorKind.Overloaded ||
                        kind == ProviderErrorKind.Server || kind == ProviderErrorKind.Network ||
                        kind == ProviderErrorKind.Timeout;
        }

        public ProviderErrorKind Kind { get; }

        public int? StatusCode { get; }

        /// <summary>서버가 준 오류 종류. 예: "rate_limit_error".</summary>
        public string ErrorType { get; set; }

        /// <summary>서버가 준 세부 코드. 예: "enforced_spend_limit_reached".</summary>
        public string ErrorCode { get; set; }

        public string RequestId { get; set; }

        /// <summary>서버가 준 오류 글. 사용자에게만 보여준다.</summary>
        public string ServerMessage { get; set; }

        /// <summary>첫 응답을 받기 전이라면 잠시 뒤 같은 요청을 다시 보내 볼 만한가.</summary>
        public bool Retryable { get; set; }
    }
}
