using System;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>
    /// 웹(WebView2 안의 페이지)과 주고받는 메시지 채널.
    /// Design Ref: §4.1 — 메시지는 { type, payload } 하나로 통일한다.
    /// </summary>
    public interface IWebBridge
    {
        /// <summary>
        /// 웹 페이지가 메시지를 받을 준비가 됐는지. 페이지가 다시 로드되는 동안에는 false다.
        /// 준비되면 모듈의 OnWebReady가 호출된다.
        /// </summary>
        bool IsReady { get; }

        /// <summary>
        /// 웹이 보내는 type의 처리기를 등록한다. 같은 type을 두 번 등록하면 예외를 던진다.
        /// 처리기는 UI 스레드에서 호출된다.
        /// </summary>
        void On(string type, Action<JObject> handler);

        /// <summary>
        /// 웹으로 메시지를 보낸다. UI 스레드에서 호출한다.
        /// 웹이 아직 준비되지 않았으면 준비된 뒤에 순서대로 전달된다.
        /// </summary>
        void Post(string type, object payload);
    }
}
