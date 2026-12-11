using System;

namespace AIMarkdownPlusPlus.Viewer
{
    /// <summary>뷰어가 맞춰야 할 에디터의 스크롤 위치.</summary>
    public struct ScrollTarget
    {
        public ScrollTarget(int line, double ratio, int lineCount)
        {
            Line = line;
            Ratio = ratio;
            LineCount = lineCount;
        }

        /// <summary>에디터 맨 위에 보이는 문서 줄(0부터).</summary>
        public int Line { get; }

        /// <summary>문서 전체에서의 위치(0~1). 줄 번호로 맞출 수 없을 때 쓴다.</summary>
        public double Ratio { get; }

        /// <summary>문서의 줄 수. 마지막 블록 아래 구간을 보간하는 데 쓴다.</summary>
        public int LineCount { get; }
    }

    /// <summary>
    /// 에디터의 스크롤 상태를 뷰어가 쓸 값으로 바꾼다.
    /// Design Ref: §4.3 스크롤 동기화 — 줄 번호가 기준이고 비율은 대체 수단이다.
    /// </summary>
    public static class ScrollSync
    {
        /// <param name="firstVisibleLine">에디터 맨 위에 보이는 문서 줄(0부터).</param>
        /// <param name="lineCount">문서의 줄 수.</param>
        /// <param name="linesOnScreen">에디터 화면에 들어가는 줄 수.</param>
        public static ScrollTarget Compute(int firstVisibleLine, int lineCount, int linesOnScreen)
        {
            int count = Math.Max(lineCount, 0);
            int line = Math.Min(Math.Max(firstVisibleLine, 0), Math.Max(count - 1, 0));

            // 맨 위 줄이 움직일 수 있는 범위. 문서가 화면보다 짧으면 스크롤할 것이 없다.
            int scrollable = count - Math.Max(linesOnScreen, 0);
            double ratio = scrollable > 0 ? Math.Min((double)line / scrollable, 1.0) : 0.0;

            // "마지막 줄 너머로 스크롤"이 켜져 있으면 scrollable을 넘어선다. 마지막 줄이 맨 위면 끝으로 본다.
            if (count > 1 && line >= count - 1) ratio = 1.0;

            return new ScrollTarget(line, ratio, count);
        }

        /// <summary>
        /// 뷰어의 위치를 에디터 맨 위에 둘 문서 줄로 바꾼다. Compute의 반대 방향이다.
        /// </summary>
        /// <param name="viewerLine">뷰어 맨 위의 문서 줄. 뷰어가 줄 번호를 모르면 null.</param>
        /// <param name="viewerRatio">뷰어의 스크롤 비율(0~1). 줄 번호가 없을 때 쓴다.</param>
        public static int EditorLine(int? viewerLine, double viewerRatio, int lineCount, int linesOnScreen)
        {
            int last = Math.Max(lineCount - 1, 0);
            if (viewerLine.HasValue) return Math.Min(Math.Max(viewerLine.Value, 0), last);

            if (double.IsNaN(viewerRatio)) viewerRatio = 0.0;
            double ratio = Math.Min(Math.Max(viewerRatio, 0.0), 1.0);
            int scrollable = Math.Max(lineCount - Math.Max(linesOnScreen, 0), 0);
            return Math.Min((int)Math.Round(ratio * scrollable), last);
        }
    }
}
