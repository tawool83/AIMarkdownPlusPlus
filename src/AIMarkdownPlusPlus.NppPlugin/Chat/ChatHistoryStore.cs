using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AIMarkdownPlusPlus.Core.Providers;
using AIMarkdownPlusPlus.Core.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using AIMarkdownPlusPlus.Infrastructure.Localization;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>대화 목록의 한 줄.</summary>
    public sealed class ConversationSummary
    {
        public ConversationSummary(string id, string title, DateTime updatedAt)
        {
            Id = id;
            Title = title;
            UpdatedAt = updatedAt;
        }

        public string Id { get; }

        public string Title { get; }

        public DateTime UpdatedAt { get; }
    }

    /// <summary>
    /// 대화 기록: {설정 폴더}\chats\{폴더 키}\{대화 ID}.json. Design Ref: workspace-chat §14.7 기록 (FR-15)
    ///
    /// 폴더 키는 작업 폴더 Root(소문자)의 SHA-256 앞 16자리다. 작업 폴더가 없으면 "none".
    /// 기록은 암호화하지 않는다(설정 폴더는 사용자 프로필 안이다). 깨진 파일은 건너뛰고 로그에 남긴다.
    /// 웹에서 온 대화 ID는 저장소가 다시 검사한다(영문 소문자, 숫자, '-'만).
    /// </summary>
    public sealed class ChatHistoryStore
    {
        public const string NoFolder = "none";
        public const int TitleLength = 40;
        private const int Version = 1;

        private readonly IRecordStore _records;

        public ChatHistoryStore(IRecordStore records)
        {
            _records = records ?? throw new ArgumentNullException(nameof(records));
        }

        /// <summary>작업 폴더의 Root(WorkspacePath가 다듬은 값) → 폴더 키. 적힌 대소문자가 달라도 같은 키다.</summary>
        public static string FolderKey(string root)
        {
            if (string.IsNullOrEmpty(root)) return NoFolder;

            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(root.ToLowerInvariant()));
                var key = new StringBuilder(16);
                for (int i = 0; i < 8; i++) key.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return key.ToString();
            }
        }

        /// <summary>대화 제목: 첫 질문의 첫 줄, 앞 40자.</summary>
        public static string TitleOf(string question)
        {
            string line = (question ?? "").Trim();
            int newline = line.IndexOfAny(new[] { '\r', '\n' });
            if (newline >= 0) line = line.Substring(0, newline).Trim();
            if (line.Length > TitleLength) line = line.Substring(0, TitleLength).TrimEnd() + "…";
            return line.Length == 0 ? UiText.T("새 대화", "New chat") : line;
        }

        /// <summary>최근 순. 읽지 못한 파일은 빠진다.</summary>
        public IReadOnlyList<ConversationSummary> List(string folderKey)
        {
            var items = new List<ConversationSummary>();
            foreach (string id in _records.List(folderKey))
            {
                JObject record = ReadRecord(folderKey, id);
                if (record == null) continue;

                items.Add(new ConversationSummary(id, (string)record["title"] ?? UiText.T("새 대화", "New chat"), ReadTime(record["updatedAt"])));
            }

            return items
                .OrderByDescending(item => item.UpdatedAt)
                .ThenByDescending(item => item.Id, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>대화 한 건. 없거나 깨졌으면 null.</summary>
        public ChatSession Load(string folderKey, string id)
        {
            JObject record = ReadRecord(folderKey, id);
            if (record == null) return null;

            try
            {
                var session = new ChatSession(id, ReadTime(record["createdAt"]))
                {
                    Title = (string)record["title"],
                    UpdatedAt = ReadTime(record["updatedAt"]),
                };

                var turns = record["turns"] as JArray ?? new JArray();
                foreach (JObject turn in turns.OfType<JObject>())
                {
                    ChatRole role = (string)turn["role"] == "assistant" ? ChatRole.Assistant : ChatRole.User;
                    ChatMessage message = session.Append(role, (string)turn["text"]);
                    message.State = ParseState((string)turn["state"]);
                    message.Error = (string)turn["error"];
                    message.ToolLimitReached = (bool?)turn["toolLimit"] == true;
                    message.Provider = (string)turn["provider"];
                    message.Model = (string)turn["model"];
                    message.Raw = turn["raw"] as JArray;
                    message.InputTokens = (long?)turn["inputTokens"] ?? 0;
                    var attachments = turn["attachments"] as JArray;
                    if (attachments != null)
                    {
                        message.Attachments = attachments.OfType<JObject>()
                            .Select(item => new ChatAttachment((string)item["kind"], (string)item["name"], (string)item["content"]))
                            .ToArray();
                    }
                    message.OutputTokens = (long?)turn["outputTokens"] ?? 0;
                    var steps = turn["steps"] as JArray;
                    if (steps != null) message.Steps = steps.OfType<JObject>().Select(ReadStep).ToList();
                }

                if (!session.IsWellFormed)
                {
                    Logger.Warn("Chat history: skipped a conversation whose turns are not in pairs: " + id);
                    return null;
                }
                return session;
            }
            catch (Exception ex) when (ex is JsonException || ex is InvalidCastException || ex is FormatException || ex is ArgumentException)
            {
                Logger.Warn("Chat history: skipped an unreadable conversation " + id + ": " + ex.GetType().Name);
                return null;
            }
        }

        public bool Save(string folderKey, string workFolder, ChatSession session)
        {
            var record = new JObject
            {
                ["version"] = Version,
                ["id"] = session.Id,
                ["title"] = session.Title,
                ["createdAt"] = session.CreatedAt.ToString("o", CultureInfo.InvariantCulture),
                ["updatedAt"] = session.UpdatedAt.ToString("o", CultureInfo.InvariantCulture),
                ["workFolder"] = workFolder,
                ["turns"] = new JArray(session.Messages.Select(Describe)),
            };

            return _records.Write(folderKey, session.Id, record.ToString(Formatting.Indented));
        }

        public bool Delete(string folderKey, string id)
        {
            return _records.Delete(folderKey, id);
        }

        private static JObject Describe(ChatMessage message)
        {
            var turn = new JObject
            {
                ["role"] = message.Role == ChatRole.User ? "user" : "assistant",
                ["text"] = message.Text,
            };
            if (message.Attachments.Count > 0)
            {
                // 붙인 내용도 그대로 남긴다. 다시 연 대화에서 이어 물을 때 다시 보낸다. 기록은 암호화하지 않는다(README).
                turn["attachments"] = new JArray(message.Attachments.Select(attachment => new JObject
                {
                    ["kind"] = attachment.Kind,
                    ["name"] = attachment.Name,
                    ["lines"] = attachment.Lines,
                    ["content"] = attachment.Content,
                }));
            }
            if (message.Role == ChatRole.Assistant)
            {
                // 받는 중에 저장되면(작업 폴더를 바꿀 때) 중단된 것으로 남긴다.
                turn["state"] = message.State == ChatMessageState.Streaming ? "cancelled" : message.StateName;
                if (message.Error != null) turn["error"] = message.Error;
                if (message.ToolLimitReached) turn["toolLimit"] = true;
                if (message.Provider != null) turn["provider"] = message.Provider;
                if (message.Model != null) turn["model"] = message.Model;
                if (message.Raw != null) turn["raw"] = message.Raw;
                if (message.Steps.Count > 0) turn["steps"] = new JArray(message.Steps.Select(DescribeStep));
                if (message.InputTokens > 0 || message.OutputTokens > 0)
                {
                    turn["inputTokens"] = message.InputTokens;
                    turn["outputTokens"] = message.OutputTokens;
                }
            }
            return turn;
        }

        /// <summary>도구를 부른 차례. 도구 결과(파일 내용)도 평문으로 남는다(첨부와 같다). Design Ref: workspace-chat §15.4</summary>
        private static JObject DescribeStep(ToolStep step)
        {
            return new JObject
            {
                ["text"] = step.Text,
                ["raw"] = step.Raw,
                ["calls"] = new JArray(step.Calls.Select(call => new JObject
                {
                    ["id"] = call.Id,
                    ["name"] = call.Name,
                    ["input"] = call.Input,
                    ["result"] = call.Result,
                    ["isError"] = call.IsError,
                    ["summary"] = call.Summary,
                    ["refs"] = new JArray(call.References.Select(reference => new JObject
                    {
                        ["path"] = reference.Path,
                        ["line"] = reference.Line,
                    })),
                    ["proposal"] = call.Proposal == null ? null : DescribeProposal(call.Proposal),
                })),
            };
        }

        private static ToolStep ReadStep(JObject record)
        {
            var step = new ToolStep { Text = (string)record["text"] ?? "", Raw = record["raw"] as JArray };
            foreach (JObject call in (record["calls"] as JArray ?? new JArray()).OfType<JObject>())
            {
                step.Calls.Add(new ToolCallRecord
                {
                    Id = (string)call["id"],
                    Name = (string)call["name"],
                    Input = call["input"] as JObject,
                    Result = (string)call["result"] ?? "",
                    IsError = (bool?)call["isError"] == true,
                    Summary = (string)call["summary"] ?? "",
                    References = (call["refs"] as JArray ?? new JArray()).OfType<JObject>()
                        .Select(item => new ToolReference((string)item["path"], (int?)item["line"] ?? 0))
                        .Where(item => !string.IsNullOrEmpty(item.Path))
                        .ToArray(),
                    Proposal = ReadProposal(call["proposal"] as JObject),
                });
            }
            return step;
        }

        /// <summary>변경안. 편집(찾을 글, 바꿀 글)과 비교 글도 남긴다. 다시 연 대화에서도 적용할 수 있다.</summary>
        private static JObject DescribeProposal(ChangeProposal proposal)
        {
            return new JObject
            {
                ["id"] = proposal.Id,
                ["summary"] = proposal.Summary,
                ["files"] = new JArray(proposal.Files.Select(file => new JObject
                {
                    ["path"] = file.Path,
                    ["hash"] = file.OriginalHash,
                    ["edits"] = new JArray(file.Edits.Select(edit => new JObject { ["find"] = edit.Find, ["replace"] = edit.Replace })),
                    ["added"] = file.Added,
                    ["removed"] = file.Removed,
                    ["diff"] = file.Diff,
                    ["state"] = file.State.ToString(),
                    ["message"] = file.Message,
                    ["reported"] = file.Reported,
                    ["backup"] = file.BackupFile,
                    ["appliedHash"] = file.AppliedHash,
                    ["created"] = file.Created ? (JToken)true : null,
                    ["content"] = file.Created ? file.Content : null,
                })),
            };
        }

        private static ChangeProposal ReadProposal(JObject record)
        {
            if (record == null) return null;
            var files = (record["files"] as JArray ?? new JArray()).OfType<JObject>().Select(item =>
            {
                ChangeState state;
                FileChange file = (bool?)item["created"] == true
                    ? FileChange.ForNewFile((string)item["path"], (string)item["content"], (int?)item["added"] ?? 0, (string)item["diff"])
                    : new FileChange(
                        (string)item["path"], (string)item["hash"],
                        (item["edits"] as JArray ?? new JArray()).OfType<JObject>()
                            .Select(edit => new TextEdit((string)edit["find"], (string)edit["replace"])).ToArray(),
                        (int?)item["added"] ?? 0, (int?)item["removed"] ?? 0, (string)item["diff"]);
                file.State = Enum.TryParse((string)item["state"], out state) ? state : ChangeState.Pending;
                file.Message = (string)item["message"] ?? "";
                file.Reported = (bool?)item["reported"] == true;
                file.BackupFile = (string)item["backup"];
                file.AppliedHash = (string)item["appliedHash"];
                return file;
            }).Where(file => !string.IsNullOrEmpty(file.Path));
            return new ChangeProposal((string)record["id"], (string)record["summary"], files);
        }

        private JObject ReadRecord(string folderKey, string id)
        {
            string text = _records.Read(folderKey, id);
            if (text == null) return null;

            try
            {
                var record = JsonConvert.DeserializeObject(text, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None }) as JObject;
                if (record == null || (string)record["id"] != id || !(record["turns"] is JArray))
                {
                    Logger.Warn("Chat history: skipped a conversation file with an unexpected shape: " + id);
                    return null;
                }
                return record;
            }
            catch (JsonException ex)
            {
                Logger.Warn("Chat history: skipped a broken conversation file " + id + ": " + ex.GetType().Name);
                return null;
            }
        }

        private static DateTime ReadTime(JToken token)
        {
            DateTime time;
            string text = token != null && token.Type == JTokenType.String ? (string)token : null;
            return text != null && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out time)
                ? time.ToUniversalTime()
                : DateTime.MinValue;
        }

        private static ChatMessageState ParseState(string state)
        {
            switch (state)
            {
                case "max-tokens": return ChatMessageState.MaxTokens;
                case "refused": return ChatMessageState.Refused;
                case "cancelled":
                case "streaming": return ChatMessageState.Cancelled;
                case "error": return ChatMessageState.Error;
                default: return ChatMessageState.Completed;
            }
        }
    }
}
