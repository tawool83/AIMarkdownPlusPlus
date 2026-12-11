using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AIMarkdownPlusPlus.Core;

namespace AIMarkdownPlusPlus.Core.Tasks
{
    /// <summary>찾을 글 하나를 바꿀 글로. 찾을 글은 파일에 정확히 한 번 있어야 한다. Design Ref: workspace-chat §15.6</summary>
    public sealed class TextEdit
    {
        public TextEdit(string find, string replace)
        {
            Find = find ?? "";
            Replace = replace ?? "";
        }

        public string Find { get; }

        public string Replace { get; }
    }

    public enum ChangeState
    {
        /// <summary>사용자가 아직 정하지 않았다.</summary>
        Pending,
        Applied,
        Rejected,

        /// <summary>적용하려 했지만 못 했다(Message에 까닭). 까닭이 풀리면 다시 적용할 수 있다.</summary>
        Failed,

        /// <summary>적용했다가 되돌렸다. 원본과 같으므로 다시 적용할 수 있다. Design Ref: workspace-chat §15.7</summary>
        Reverted,
    }

    /// <summary>변경안 안의 파일 하나.</summary>
    public sealed class FileChange
    {
        public FileChange(string path, string originalHash, IReadOnlyList<TextEdit> edits, int added, int removed, string diff)
        {
            Path = path;
            OriginalHash = originalHash;
            Edits = edits ?? new TextEdit[0];
            Added = added;
            Removed = removed;
            Diff = diff ?? "";
        }

        /// <summary>작업 폴더 기준 상대 경로("/").</summary>
        public string Path { get; }

        /// <summary>제안할 때 읽은 파일의 SHA-256. 적용할 때 같아야 한다.</summary>
        public string OriginalHash { get; }

        public IReadOnlyList<TextEdit> Edits { get; }

        public int Added { get; }

        public int Removed { get; }

        /// <summary>unified diff. 비교 화면에 쓴다.</summary>
        public string Diff { get; }

        public ChangeState State { get; set; }

        /// <summary>결과의 짧은 설명(실패한 까닭 등). 화면과 다음 질문의 알림에 쓴다.</summary>
        public string Message { get; set; } = "";

        /// <summary>결과를 모델에게 알렸다(다음 질문 앞의 &lt;changes&gt;).</summary>
        public bool Reported { get; set; }

        /// <summary>적용할 때 남긴 원본 사본의 위치(되돌리기). 새 파일은 없다.</summary>
        public string BackupFile { get; set; }

        /// <summary>적용해서 쓴 내용의 SHA-256. 되돌릴 때 파일이 그대로인지 본다.</summary>
        public string AppliedHash { get; set; }

        /// <summary>새로 만드는 파일이다(OriginalHash와 Edits가 없고 Content를 쓴다). Design Ref: workspace-chat §15.7</summary>
        public bool Created { get; private set; }

        /// <summary>새 파일의 내용(줄바꿈은 CRLF로 맞춘 것).</summary>
        public string Content { get; private set; }

        public static FileChange ForNewFile(string path, string content, int added, string diff)
        {
            return new FileChange(path, null, new TextEdit[0], added, 0, diff) { Created = true, Content = content ?? "" };
        }
    }

    /// <summary>propose_changes 한 번으로 낸 변경안. Design Ref: workspace-chat §15.6</summary>
    public sealed class ChangeProposal
    {
        public ChangeProposal(string id, string summary, IEnumerable<FileChange> files)
        {
            Id = id;
            Summary = summary ?? "";
            Files = files.ToList();
        }

        public string Id { get; }

        public string Summary { get; }

        public List<FileChange> Files { get; }

        public static string NewId()
        {
            return "P" + Guid.NewGuid().ToString("N").Substring(0, 6);
        }
    }

    /// <summary>찾아 바꾸기를 글에 적용한다. 파일의 줄바꿈 방식에 맞춘다.</summary>
    public static class TextEditor
    {
        /// <summary>
        /// 편집을 차례로 적용한다. 하나라도 못 하면 false와 모델에게 줄 까닭(무엇을 고치면 되는지).
        /// 찾을 글과 바꿀 글의 줄바꿈은 "\n"으로 받아 파일의 줄바꿈으로 바꾼다. 줄바꿈이 섞인 파일은 원래 모양으로도 찾아 본다.
        /// </summary>
        public static bool TryApply(DecodedText file, IReadOnlyList<TextEdit> edits, out string result, out string problem)
        {
            string text = file.Text;
            string eol = file.LineEnding;
            result = null;

            for (int i = 0; i < edits.Count; i++)
            {
                string label = "edits[" + i.ToString(CultureInfo.InvariantCulture) + "]";
                string find = Normalize(edits[i].Find);
                string replace = Normalize(edits[i].Replace);
                if (find.Length == 0)
                {
                    problem = label + CoreText.T(": find가 비어 있다. 바꿀 곳의 글을 그대로 넣어라.", ": find is empty. Put the exact text to change.");
                    return false;
                }
                if (find == replace)
                {
                    problem = label + CoreText.T(": find와 replace가 같다. 바뀌는 것이 없는 편집은 빼라.", ": find and replace are the same. Leave out edits that change nothing.");
                    return false;
                }

                string target = ToEol(find, eol);
                int count = Count(text, target);
                if (count == 0 && target != find)
                {
                    target = find;
                    count = Count(text, target);
                }
                if (count == 0)
                {
                    problem = label + CoreText.T(": find의 글이 파일에 없다(앞의 편집을 적용한 뒤 기준). read_file로 지금 내용을 읽고 ", ": the find text is not in the file (after applying the earlier edits). Read the current content with read_file and ") +
                              CoreText.T("줄 번호 접두사(\"  12| \")를 뺀 글을 공백까지 그대로 넣어라.", "copy the text exactly, including whitespace, without the line-number prefix (\"  12| \").");
                    return false;
                }
                if (count > 1)
                {
                    problem = label + CoreText.T(": find의 글이 ", ": the find text appears ") + count + CoreText.T("군데 있다. 앞뒤 줄을 더 넣어 한 군데만 맞게 하라.", " times. Add surrounding lines so it matches only once.");
                    return false;
                }

                int at = text.IndexOf(target, StringComparison.Ordinal);
                text = text.Substring(0, at) + ToEol(replace, eol) + text.Substring(at + target.Length);
            }

            problem = null;
            result = text;
            return true;
        }

        private static string Normalize(string text)
        {
            return (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private static string ToEol(string text, string eol)
        {
            return eol == "\n" ? text : text.Replace("\n", eol);
        }

        private static int Count(string text, string target)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(target, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += target.Length;
            }
            return count;
        }
    }

    /// <summary>줄 단위 비교(Myers)와 unified diff. 바뀐 곳이 많으면 통째로 바뀐 것으로 보인다.</summary>
    public static class LineDiff
    {
        public const int Context = 3;

        /// <summary>바뀐 곳(D)이 이보다 많으면 Myers를 멈추고 가운데를 통째로 바꾼 것으로 본다. 메모리는 D² 정도다.</summary>
        private const int MaxEdits = 2000;

        public sealed class Result
        {
            public Result(string text, int added, int removed)
            {
                Text = text;
                Added = added;
                Removed = removed;
            }

            public string Text { get; }

            public int Added { get; }

            public int Removed { get; }
        }

        private enum Op { Equal, Delete, Insert }

        public static Result Unified(string path, string before, string after)
        {
            string[] a = WorkspaceTools.SplitLines(before ?? "");
            string[] b = WorkspaceTools.SplitLines(after ?? "");
            List<KeyValuePair<Op, string>> ops = Diff(a, b);

            int added = ops.Count(op => op.Key == Op.Insert);
            int removed = ops.Count(op => op.Key == Op.Delete);
            var text = new StringBuilder();
            text.Append("--- a/").Append(path).Append('\n');
            text.Append("+++ b/").Append(path).Append('\n');
            if (added == 0 && removed == 0)
            {
                text.Append(CoreText.T("(줄 내용은 같다. 줄 끝 공백이나 줄바꿈만 바뀌었다)\n", "(Same line text. Only trailing whitespace or line endings changed)\n"));
                return new Result(text.ToString(), 0, 0);
            }

            AppendHunks(text, ops);
            return new Result(text.ToString(), added, removed);
        }

        private static List<KeyValuePair<Op, string>> Diff(string[] a, string[] b)
        {
            int prefix = 0;
            while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix]) prefix++;
            int suffix = 0;
            while (suffix < a.Length - prefix && suffix < b.Length - prefix && a[a.Length - 1 - suffix] == b[b.Length - 1 - suffix]) suffix++;

            var ops = new List<KeyValuePair<Op, string>>();
            for (int i = 0; i < prefix; i++) ops.Add(new KeyValuePair<Op, string>(Op.Equal, a[i]));

            string[] midA = a.Skip(prefix).Take(a.Length - prefix - suffix).ToArray();
            string[] midB = b.Skip(prefix).Take(b.Length - prefix - suffix).ToArray();
            ops.AddRange(Myers(midA, midB) ?? Replace(midA, midB));

            for (int i = a.Length - suffix; i < a.Length; i++) ops.Add(new KeyValuePair<Op, string>(Op.Equal, a[i]));
            return ops;
        }

        private static IEnumerable<KeyValuePair<Op, string>> Replace(string[] a, string[] b)
        {
            return a.Select(line => new KeyValuePair<Op, string>(Op.Delete, line))
                .Concat(b.Select(line => new KeyValuePair<Op, string>(Op.Insert, line)));
        }

        /// <summary>Myers O(ND). 바뀐 곳이 MaxEdits보다 많으면 null.</summary>
        private static List<KeyValuePair<Op, string>> Myers(string[] a, string[] b)
        {
            int n = a.Length, m = b.Length;
            if (n == 0 || m == 0) return null;   // 한쪽이 비었으면 Replace가 같은 답을 낸다

            int max = Math.Min(n + m, MaxEdits);
            int offset = max + 1;
            var v = new int[2 * max + 3];
            var trace = new List<int[]>();
            int found = -1;

            for (int d = 0; d <= max && found < 0; d++)
            {
                for (int k = -d; k <= d; k += 2)
                {
                    int x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1]) ? v[offset + k + 1] : v[offset + k - 1] + 1;
                    int y = x - k;
                    while (x < n && y < m && a[x] == b[y])
                    {
                        x++;
                        y++;
                    }
                    v[offset + k] = x;
                    if (x >= n && y >= m)
                    {
                        found = d;
                        break;
                    }
                }

                // 이 d에서의 v[-d..d]만 남긴다.
                var snapshot = new int[2 * d + 1];
                Array.Copy(v, offset - d, snapshot, 0, 2 * d + 1);
                trace.Add(snapshot);
            }
            if (found < 0) return null;

            var reversed = new List<KeyValuePair<Op, string>>();
            int cx = n, cy = m;
            for (int d = found; d > 0; d--)
            {
                int[] previous = trace[d - 1];
                int k = cx - cy;
                int previousK = k == -d || (k != d && At(previous, d - 1, k - 1) < At(previous, d - 1, k + 1)) ? k + 1 : k - 1;
                int previousX = At(previous, d - 1, previousK);
                int previousY = previousX - previousK;

                while (cx > previousX && cy > previousY)
                {
                    reversed.Add(new KeyValuePair<Op, string>(Op.Equal, a[cx - 1]));
                    cx--;
                    cy--;
                }
                if (cx == previousX) reversed.Add(new KeyValuePair<Op, string>(Op.Insert, b[cy - 1]));
                else reversed.Add(new KeyValuePair<Op, string>(Op.Delete, a[cx - 1]));
                cx = previousX;
                cy = previousY;
            }
            while (cx > 0 && cy > 0)
            {
                reversed.Add(new KeyValuePair<Op, string>(Op.Equal, a[cx - 1]));
                cx--;
                cy--;
            }

            reversed.Reverse();
            return reversed;
        }

        private static int At(int[] snapshot, int d, int k)
        {
            return snapshot[k + d];
        }

        private static void AppendHunks(StringBuilder text, List<KeyValuePair<Op, string>> ops)
        {
            int index = 0;
            int lineA = 1, lineB = 1;   // ops[index] 앞까지의 줄 번호

            while (index < ops.Count)
            {
                // 다음 바뀐 곳
                int change = index;
                while (change < ops.Count && ops[change].Key == Op.Equal) change++;
                if (change == ops.Count) break;

                int start = Math.Max(index, change - Context);
                int startA = lineA + (start - index);
                int startB = lineB + (start - index);

                // 바뀐 곳 사이의 같은 줄이 2*Context 이하면 한 덩어리로 묶는다.
                int end = change;
                int equalRun = 0;
                int last = change;
                while (end < ops.Count)
                {
                    if (ops[end].Key == Op.Equal)
                    {
                        equalRun++;
                        if (equalRun > 2 * Context) break;
                    }
                    else
                    {
                        equalRun = 0;
                        last = end;
                    }
                    end++;
                }
                int stop = Math.Min(ops.Count, last + 1 + Context);

                int countA = 0, countB = 0;
                var body = new StringBuilder();
                for (int i = start; i < stop; i++)
                {
                    switch (ops[i].Key)
                    {
                        case Op.Equal:
                            body.Append(' ').Append(ops[i].Value).Append('\n');
                            countA++;
                            countB++;
                            break;
                        case Op.Delete:
                            body.Append('-').Append(ops[i].Value).Append('\n');
                            countA++;
                            break;
                        default:
                            body.Append('+').Append(ops[i].Value).Append('\n');
                            countB++;
                            break;
                    }
                }

                text.Append("@@ -").Append(Range(startA, countA)).Append(" +").Append(Range(startB, countB)).Append(" @@\n");
                text.Append(body);

                // 다음 덩어리를 위해 줄 번호를 stop까지 옮긴다.
                for (int i = index; i < stop; i++)
                {
                    if (ops[i].Key != Op.Insert) lineA++;
                    if (ops[i].Key != Op.Delete) lineB++;
                }
                index = stop;
            }
        }

        private static string Range(int start, int count)
        {
            // 빈 범위는 그 앞 줄 번호로 적는다(unified diff 관례).
            int shown = count == 0 ? start - 1 : start;
            return shown.ToString(CultureInfo.InvariantCulture) + "," + count.ToString(CultureInfo.InvariantCulture);
        }
    }
}
