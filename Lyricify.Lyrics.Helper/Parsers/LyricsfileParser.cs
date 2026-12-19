using Lyricify.Lyrics.Models;
using Lyricify.Lyrics.Parsers.Models;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Lyricify.Lyrics.Parsers
{
    /// <summary>解析 Lyricsfile 1.0 YAML 中的逐字、逐行或纯文本歌词。</summary>
    public static class LyricsfileParser
    {
        private static readonly IDeserializer Reader = new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .WithDuplicateKeyChecking()
            .WithMaximumRecursion(16)
            .IgnoreUnmatchedProperties()
            .Build();

        public static LyricsData? Parse(string? yaml) => ParseDocument(ReadDocument(yaml));

        internal static LyricsfileDocument? ReadDocument(string? yaml)
        {
            if (string.IsNullOrWhiteSpace(yaml) || yaml.Length > 2_000_000) return null;

            try
            {
                using var input = new StringReader(yaml.TrimStart('\uFEFF'));
                var doc = Reader.Deserialize<LyricsfileDocument>(new LyricsfileReader(input));
                if (doc?.Version != "1.0") return null;
                return doc.Lines is { Count: > 0 } || !string.IsNullOrWhiteSpace(doc.Plain)
                    || doc.Metadata?.Instrumental == true ? doc : null;
            }
            catch (YamlException)
            {
                return null;
            }
        }

        internal static LyricsData? ParseDocument(LyricsfileDocument? doc)
        {
            if (doc == null || doc.Metadata?.Instrumental == true) return null;

            var data = ParseLines(doc.Lines) ?? ParsePlain(doc.Plain, LyricsTypes.Lyricsfile);
            if (data != null && doc.Metadata is { } track)
            {
                data.TrackMetadata = new TrackMetadata
                {
                    Title = track.Title,
                    Artist = track.Artist,
                    Album = track.Album,
                    DurationMs = track.DurationMs,
                    Language = string.IsNullOrWhiteSpace(track.Language) ? null : new() { track.Language },
                };
            }
            return data;
        }

        private static LyricsData? ParseLines(List<LyricsfileDocument.Line>? source)
        {
            if (source is not { Count: > 0 }) return null;

            var lines = new List<ILineInfo>(source.Count);
            var wordSyncedLines = 0;
            foreach (var line in source)
            {
                if (line?.Text == null || line.StartMs is not >= 0 || line.EndMs < line.StartMs)
                    return null;

                var words = ParseWords(line);
                if (words != null)
                {
                    lines.Add(words);
                    wordSyncedLines++;
                }
                else
                {
                    lines.Add(new LineInfo(line.Text, line.StartMs.Value, line.EndMs));
                }
            }

            if (!lines.Any(line => !string.IsNullOrWhiteSpace(line.Text))) return null;

            return new LyricsData
            {
                Lines = lines,
                File = new()
                {
                    Type = LyricsTypes.Lyricsfile,
                    SyncTypes = wordSyncedLines == 0 ? SyncTypes.LineSynced :
                        wordSyncedLines == lines.Count ? SyncTypes.SyllableSynced : SyncTypes.MixedSynced,
                },
            };
        }

        private static SyllableLineInfo? ParseWords(LyricsfileDocument.Line line)
        {
            if (line.Words is not { Count: > 0 } words) return null;

            var units = new List<ISyllableInfo>(words.Count);
            for (var i = 0; i < words.Count; i++)
            {
                var word = words[i];
                if (word?.Text == null || word.StartMs is not >= 0) return null;

                // 时间戳相对整首歌。允许重叠，仅在缺少结束时间时使用下一词或本行的边界。
                var start = word.StartMs.Value;
                var end = word.EndMs ?? (i + 1 < words.Count ? words[i + 1]?.StartMs : line.EndMs);
                if (end < start) return null;
                // 末词和行均未给出结束时间时，保留起点，不跨行推断时长。
                units.Add(new SyllableInfo(word.Text, start, end ?? start));
            }
            return units.Any(unit => !string.IsNullOrWhiteSpace(unit.Text)) ? new SyllableLineInfo(units) : null;
        }

        internal static LyricsData? ParsePlain(string? text, LyricsTypes type)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;

            var lines = new List<ILineInfo>();
            using var reader = new StringReader(text);
            while (reader.ReadLine() is { } line)
                lines.Add(new LineInfo(line));

            return new LyricsData
            {
                Lines = lines,
                File = new() { Type = type, SyncTypes = SyncTypes.Unsynced },
            };
        }

        // 网络返回的 YAML 不需要别名。拒绝别名可避免重复展开同一组歌词行或词。
        private sealed class LyricsfileReader : IParser
        {
            private readonly Parser _parser;

            public LyricsfileReader(TextReader reader) => _parser = new Parser(reader);

            public ParsingEvent? Current => _parser.Current;

            public bool MoveNext()
            {
                var more = _parser.MoveNext();
                if (Current is AnchorAlias) throw new YamlException("Lyricsfile aliases are not supported.");
                return more;
            }
        }
    }
}
