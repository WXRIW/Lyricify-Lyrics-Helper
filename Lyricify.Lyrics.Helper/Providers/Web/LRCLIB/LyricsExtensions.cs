using Lyricify.Lyrics.Models;
using Lyricify.Lyrics.Parsers;

namespace Lyricify.Lyrics.Providers.Web.LRCLIB
{
    public static class LyricsExtensions
    {
        /// <summary>优先使用逐字 Lyricsfile，再尝试 LRC、其他 Lyricsfile 和纯文本。纯音乐返回 null。</summary>
        public static LyricsData? ParseLyrics(this GetLyricResult result) =>
            Parse(result.Instrumental, result.HasWordSync, result.Lyricsfile, result.SyncedLyrics, result.PlainLyrics);

        /// <summary>直接解析搜索结果中的歌词，无需再按 ID 请求。</summary>
        public static LyricsData? ParseLyrics(this SearchResultItem result) =>
            Parse(result.Instrumental, result.HasWordSync, result.Lyricsfile, result.SyncedLyrics, result.PlainLyrics);

        private static LyricsData? Parse(bool instrumental, bool hasWordSync, string? yaml, string? lrc, string? plain)
        {
            if (instrumental) return null;

            var lyricsfile = hasWordSync ? LyricsfileParser.Parse(yaml) : null;
            if (lyricsfile?.File?.SyncTypes is SyncTypes.SyllableSynced or SyncTypes.MixedSynced)
                return lyricsfile;

            if (!string.IsNullOrWhiteSpace(lrc) && Helpers.Types.Lrc.IsLrc(lrc))
            {
                var synced = LrcParser.Parse(lrc);
                if (synced.Lines?.Any(line => !string.IsNullOrWhiteSpace(line.Text)) == true) return synced;
            }

            if (!hasWordSync) lyricsfile = LyricsfileParser.Parse(yaml);
            return lyricsfile ?? LyricsfileParser.ParsePlain(plain, LyricsTypes.Unknown);
        }
    }
}
