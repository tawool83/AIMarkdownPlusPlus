using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Infrastructure.Web
{
    /// <summary>호스트와 웹이 주고받는 메시지 하나. Design Ref: §4.1</summary>
    public sealed class WebMessage
    {
        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("payload")]
        public JToken Payload { get; set; }
    }
}
