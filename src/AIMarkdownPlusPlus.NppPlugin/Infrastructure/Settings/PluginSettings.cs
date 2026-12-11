using System;
using System.Collections.Generic;

namespace AIMarkdownPlusPlus.Infrastructure.Settings
{
    public enum ThemeMode
    {
        FollowNpp,
        Light,
        Dark,
    }

    public enum PdfOrientation
    {
        Portrait,
        Landscape,
    }

    public enum PdfPageSize
    {
        A3,
        A4,
        A5,
        Letter,
        Legal,
    }

    /// <summary>
    /// 플러그인 설정. Design Ref: §3.1
    /// settings.json에 그대로 저장된다. 원본 MarkdownViewer++의 INI 설정은 읽지 않는다.
    /// </summary>
    public sealed class PluginSettings
    {
        public const int CurrentSchemaVersion = 3;

        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        // 일반
        public ThemeMode Theme { get; set; } = ThemeMode.FollowNpp;

        /// <summary>화면 언어: "auto"(Windows 표시 언어), "ko", "en". Notepad++를 다시 켜면 적용된다.</summary>
        public string UiLanguage { get; set; } = "auto";
        public bool SyncScroll { get; set; } = true;

        /// <summary>렌더링할 확장자. 쉼표로 구분한다. 비어 있으면 모든 파일.</summary>
        public string FileExtensions { get; set; } = "";

        /// <summary>저장 전 문서("new 1")도 렌더링할지.</summary>
        public bool IncludeNewFiles { get; set; } = true;

        public string CustomCss { get; set; } = "";

        /// <summary>
        /// 문서의 http(s) 이미지를 요청할지. 기본값은 꺼짐이다.
        /// Plan NFR: AI 기능이 꺼져 있으면 외부로 나가는 네트워크 호출이 없다.
        /// </summary>
        public bool AllowRemoteImages { get; set; }

        // 내보내기
        public PdfOrientation PdfOrientation { get; set; } = PdfOrientation.Portrait;
        public PdfPageSize PdfPageSize { get; set; } = PdfPageSize.A4;

        /// <summary>PDF 여백(mm). 좌, 상, 우, 하 순서.</summary>
        public int[] PdfMarginsMm { get; set; } = { 5, 5, 5, 5 };

        public bool OpenPdfAfterExport { get; set; }
        public bool OpenHtmlAfterExport { get; set; }

        // AI
        /// <summary>기본값은 꺼짐. 끄면 채팅 패널과 작업 폴더 메뉴가 없어져 순수 뷰어로 동작한다.</summary>
        public bool AiEnabled { get; set; }

        /// <summary>
        /// 작업 폴더의 절대 경로. 비어 있으면 지정하지 않은 것이다. Design Ref: workspace-chat §3.3
        /// 쓸 수 있는 경로인지는 여기서 검사하지 않는다(폴더가 잠시 없을 수 있다).
        /// </summary>
        public string WorkFolder { get; set; } = "";

        /// <summary>쓸 AI 공급자. 비어 있으면 고르지 않은 것이다. Design Ref: workspace-chat §14.6</summary>
        public string AiProvider { get; set; } = "";

        public const string ClaudeProviderName = "claude";
        public const string OpenAiProviderName = "openai-compatible";
        public const string DefaultOpenAiBaseUrl = "http://localhost:11434/v1";
        public const string DefaultClaudeModel = "claude-haiku-5-5";

        public string ClaudeModel { get; set; } = DefaultClaudeModel;

        /// <summary>OpenAI 호환 엔드포인트. "/v1"까지 적는다. Ollama, LM Studio, OpenAI. Design Ref: workspace-chat §14.5</summary>
        public string OpenAiBaseUrl { get; set; } = DefaultOpenAiBaseUrl;

        public string OpenAiModel { get; set; } = "";

        /// <summary>
        /// 채팅의 도구가 작업 폴더에서 읽을 파일 확장자. 쉼표로 구분한다. 비우면 기본값(md, markdown, txt, sql).
        /// 미리보기할 확장자(FileExtensions)와는 따로다. Design Ref: workspace-chat §15.1
        /// </summary>
        public string ToolFileExtensions { get; set; } = DefaultToolFileExtensions;

        /// <summary>Core의 ToolFileTypes.Default와 같다(Infrastructure는 Core를 쓰지 않으므로 따로 둔다. 테스트가 맞춰 본다).</summary>
        public const string DefaultToolFileExtensions = "md, markdown, txt, sql";

        /// <summary>
        /// 채팅의 도구가 파일을 한 번에 읽는 줄 수. 더 남으면 모델이 이어서 읽는다.
        /// 범위와 기본값은 Core의 WorkspaceTools와 같다(테스트가 맞춰 본다). Design Ref: workspace-chat §15.1
        /// </summary>
        public int ToolReadLines { get; set; } = DefaultToolReadLines;

        public const int DefaultToolReadLines = 2000;
        public const int MinToolReadLines = 50;
        public const int MaxToolReadLines = 10000;

        /// <summary>
        /// 공급자 이름 → DPAPI로 암호화한 API 키(base64). 평문 키는 어디에도 저장하지 않는다.
        /// 값은 SecretProtector로만 만들고 푼다.
        /// </summary>
        public Dictionary<string, string> ProtectedKeys { get; set; } = new Dictionary<string, string>();

        /// <summary>"내용이 외부로 전송된다"는 고지를 확인한 대상. Design Ref: workspace-chat §14.8</summary>
        public List<string> AiNoticeAccepted { get; set; } = new List<string>();

        // 진단
        public bool DevToolsEnabled { get; set; }

        /// <summary>파일에서 읽은 값 중 쓸 수 없는 것을 기본값으로 되돌린다.</summary>
        public void Normalize()
        {
            if (FileExtensions == null) FileExtensions = "";
            if (CustomCss == null) CustomCss = "";
            UiLanguage = (UiLanguage ?? "").Trim().ToLowerInvariant();
            if (UiLanguage != "ko" && UiLanguage != "en") UiLanguage = "auto";
            WorkFolder = (WorkFolder ?? "").Trim();
            AiProvider = (AiProvider ?? "").Trim().ToLowerInvariant();
            ClaudeModel = (ClaudeModel ?? "").Trim();
            OpenAiBaseUrl = (OpenAiBaseUrl ?? "").Trim();
            OpenAiModel = (OpenAiModel ?? "").Trim();
            ToolReadLines = ToolReadLines <= 0 ? DefaultToolReadLines : Math.Max(MinToolReadLines, Math.Min(MaxToolReadLines, ToolReadLines));
            ToolFileExtensions = string.IsNullOrWhiteSpace(ToolFileExtensions)
                ? DefaultToolFileExtensions
                : ToolFileExtensions.Trim();
            if (ProtectedKeys == null) ProtectedKeys = new Dictionary<string, string>();
            if (AiNoticeAccepted == null) AiNoticeAccepted = new List<string>();

            // 2: ActiveTab이 없어지고(채팅이 별도 패널이 됐다) WorkFolder가 생겼다. 이전 파일의 ActiveTab은 읽을 때 버려진다.
            // 3: AI 공급자 설정이 생겼다. 이전 파일에는 없으므로 기본값으로 시작한다.
            SchemaVersion = CurrentSchemaVersion;
            if (!Enum.IsDefined(typeof(ThemeMode), Theme)) Theme = ThemeMode.FollowNpp;
            if (!Enum.IsDefined(typeof(PdfOrientation), PdfOrientation)) PdfOrientation = PdfOrientation.Portrait;
            if (!Enum.IsDefined(typeof(PdfPageSize), PdfPageSize)) PdfPageSize = PdfPageSize.A4;

            if (PdfMarginsMm == null || PdfMarginsMm.Length != 4)
            {
                PdfMarginsMm = new[] { 5, 5, 5, 5 };
            }
            else
            {
                for (int i = 0; i < PdfMarginsMm.Length; i++)
                {
                    PdfMarginsMm[i] = Math.Max(0, Math.Min(100, PdfMarginsMm[i]));
                }
            }
        }
    }
}
