using Lyricify.Lyrics.Models;

namespace Lyricify.Lyrics.Helpers.Optimization
{
    public static class BackgroundVocals
    {
        internal static bool IsBracketed(string text)
            => (text.StartsWith("(") || text.StartsWith("（")) && (text.EndsWith(")") || text.EndsWith("）"));

        /// <summary>
        /// 仅在未指定人声时检查原始相邻行的括号，首行保持独立。
        /// </summary>
        internal static bool IsImplicitBackgroundVocal<T>(IReadOnlyList<T> lines, int index, Func<T, bool> isBracketed)
            => index > 0 && isBracketed(lines[index]) && !isBracketed(lines[index - 1])
                && (index + 1 == lines.Count || !isBracketed(lines[index + 1]));

        /// <summary>
        /// 按 LYS 源标记分组。翻译和逐行降级不影响标记，已分组的行保持原样。
        /// </summary>
        public static List<ILineInfo> Group(IReadOnlyList<ILineInfo> list)
        {
            var lines = list.Select(CopyForGrouping).ToList();
            GroupInPlace(lines, static line => line);
            return lines;
        }

        internal static void GroupInPlace<T>(List<T> list, Func<T, ILineInfo> asSubLine) where T : class, ILineInfo
        {
            static bool? GetBackgroundFlag(ILineInfo line)
                => line is SyllableLineInfo timed ? timed.IsBackgroundVocals : (line as LineInfo)?.IsBackgroundVocals;

            static bool IsBackground(ILineInfo line) => GetBackgroundFlag(line) ?? IsBracketed(line.Text);

            // 向前写入保留的行，判断时仍能读取原始相邻行。
            int count = 0;
            ILineInfo? previous = null;
            for (int i = 0; i < list.Count; i++)
            {
                var line = list[i];
                if (line.SubLine != null || line is not (SyllableLineInfo or LineInfo))
                {
                    list[count++] = line;
                    previous = null;
                    continue;
                }

                bool backing = GetBackgroundFlag(line) ?? IsImplicitBackgroundVocal(list, i, IsBackground);
                if (backing && previous is SyllableLineInfo timed) timed.SubLine = asSubLine(line);
                else if (backing && previous is LineInfo plain) plain.SubLine = asSubLine(line);
                else
                {
                    list[count++] = line;
                    previous = line;
                }
            }
            list.RemoveRange(count, list.Count - count);
        }

        private static ILineInfo CopyForGrouping(ILineInfo source)
        {
            if (source is not (SyllableLineInfo or LineInfo)) return source;
            var sub = source.SubLine == null ? null : CopyForGrouping(source.SubLine);
            if (source is SyllableLineInfo timed)
            {
                var copy = timed is FullSyllableLineInfo full
                    ? new FullSyllableLineInfo(full) { Translations = new(full.Translations) }
                    : new SyllableLineInfo
                    {
                        LyricsAlignment = timed.LyricsAlignment,
                        IsBackgroundVocals = timed.IsBackgroundVocals
                    };
                copy.Syllables = timed.Syllables.ConvertAll(Clone);
                copy.SubLine = sub;
                return copy;
            }
            if (source is FullLineInfo translated)
                return new FullLineInfo(translated) { Translations = new(translated.Translations), SubLine = sub };
            return new LineInfo(source.Text)
            {
                StartTime = source.StartTime, EndTime = source.EndTime, LyricsAlignment = source.LyricsAlignment,
                IsBackgroundVocals = (source as LineInfo)?.IsBackgroundVocals, SubLine = sub
            };
        }

        private static ISyllableInfo Clone(ISyllableInfo item)
        {
            if (item is SyllableInfo unit) return PronunciationHelper.Clone(unit);
            if (item is not FullSyllableInfo group) return item;
            var copy = new FullSyllableInfo(group.SubItems.Select(s => PronunciationHelper.Clone(s)));
            PronunciationHelper.CopyPronunciations(group, copy);
            return copy;
        }
    }
}
