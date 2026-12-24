using Lyricify.Lyrics.Models;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Lyricify.Lyrics.Parsers
{
    /// <summary>
    /// Apple Music TTML parser
    /// </summary>
    public static partial class TtmlParser
    {
        private static readonly XNamespace NsTtml = "http://www.w3.org/ns/ttml";
        private static readonly XNamespace NsTtm = "http://www.w3.org/ns/ttml#metadata";
        private static readonly XNamespace NsItunes = "http://music.apple.com/lyric-ttml-internal";
        private static readonly XNamespace NsXml = "http://www.w3.org/XML/1998/namespace";

        private sealed class Agent
        {
            public string Id { get; init; } = "";
            public string Type { get; init; } = ""; // person/group/other/...
        }

        /// <summary>
        /// Mirrors Apple Music's stateful agent alignment. Person agents alternate
        /// sides when the active person changes, while group and other agents have
        /// fixed normal/flipped alignments respectively.
        /// </summary>
        private sealed class AgentAlignmentState
        {
            private readonly Dictionary<string, Agent> _agents;
            private readonly bool _hasAgentMetadata;
            private readonly bool _isDuet;
            private string? _currentPersonId;
            private bool _isFlipped;

            public AgentAlignmentState(IEnumerable<Agent> agents)
            {
                _agents = agents
                    .GroupBy(agent => agent.Id, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
                _hasAgentMetadata = _agents.Count > 0;
                _isDuet = _agents.Count > 1;
            }

            public LyricsAlignment GetAlignment(string? agentId)
            {
                if (!_hasAgentMetadata)
                    return LyricsAlignment.Unspecified;

                // Apple exposes a single-vocalist mode separately from its per-line
                // normal/flipped value. Our model only exposes alignment, so keep a
                // single vocalist on the normal (left) side.
                if (!_isDuet)
                    return LyricsAlignment.Left;

                if (!string.IsNullOrWhiteSpace(agentId)
                    && _agents.TryGetValue(agentId.Trim(), out var agent))
                {
                    if (agent.Type.Equals("person", StringComparison.OrdinalIgnoreCase))
                    {
                        if (_currentPersonId == null)
                        {
                            _currentPersonId = agent.Id;
                        }
                        else if (!string.Equals(_currentPersonId, agent.Id, StringComparison.Ordinal))
                        {
                            _isFlipped = !_isFlipped;
                            _currentPersonId = agent.Id;
                        }
                    }
                    else if (agent.Type.Equals("group", StringComparison.OrdinalIgnoreCase))
                    {
                        return LyricsAlignment.Left;
                    }
                    else if (agent.Type.Equals("other", StringComparison.OrdinalIgnoreCase))
                    {
                        return LyricsAlignment.Right;
                    }
                }

                // Missing agents and unknown agent types inherit the current person
                // side in Apple Music instead of losing duet alignment.
                return _isFlipped ? LyricsAlignment.Right : LyricsAlignment.Left;
            }
        }

        private sealed class AgentInfo : GeneralAdditionalInfo
        {
            internal readonly Dictionary<string, string> Agents = new(StringComparer.Ordinal);
        }

        public static IReadOnlyDictionary<string, string>? GetAgents(LyricsData data)
            => (data.File?.AdditionalInfo as AgentInfo)?.Agents;

        public static (string? Agent, int? Begin) GetCue(LyricsData data, ILineInfo line)
        {
            var cue = line is SyllableLineInfo timed ? timed.Cue : (line as LineInfo)?.Cue;
            return cue != null && ReferenceEquals(cue.Source, data.File?.AdditionalInfo)
                ? (cue.Agent, cue.Begin) : (null, line.StartTime);
        }

        private sealed class TranslationValue
        {
            public string Text { get; init; } = "";
            public List<string> SpanTexts { get; init; } = new();
            public string? BackgroundText { get; init; }
            public List<string>? BackgroundParts { get; init; }
            public int BackgroundCount { get; init; }
        }

        // Keep the original two-argument signature for compiled consumers. The exact
        // one-argument overload also keeps calls with omitted options unambiguous.
        public static LyricsData Parse(string ttml)
            => Parse(ttml, true, true, null);

        public static LyricsData Parse(string ttml, bool useEmbeddedSimplifiedChineseLyrics = true)
            => Parse(ttml, useEmbeddedSimplifiedChineseLyrics, true, null);

        /// <summary>
        /// Parses TTML lyrics and maps supported native pronunciation metadata into the shared lyric models by default.
        /// Text splitting remains the responsibility of AppleMusic.PrepareLyrics.
        /// </summary>
        public static LyricsData Parse(string ttml, bool useEmbeddedSimplifiedChineseLyrics = true,
            bool parsePronunciations = true, Action<string>? diagnostic = null)
            => ParsePronunciationDocument(ttml, useEmbeddedSimplifiedChineseLyrics, diagnostic, parsePronunciations);

        private static LyricsData ParseCore(XDocument? doc, bool useEmbeddedSimplifiedChineseLyrics,
            List<PronunciationLine>? pronunciationLines = null)
        {
            var info = new AgentInfo { Attributes = new() };
            var data = new LyricsData
            {
                TrackMetadata = new TrackMetadata(),
                File = new()
                {
                    Type = LyricsTypes.Ttml,
                    SyncTypes = SyncTypes.SyllableSynced,
                    AdditionalInfo = info
                },
                Lines = new List<ILineInfo>()
            };

            if (doc == null) return data;

            ParseITunesMetadata(doc, data);
            var translations = ParseTranslations(doc);
            var agents = ParseAgents(doc);
            foreach (var agent in agents) info.Agents.TryAdd(agent.Id, agent.Type);
            var agentAlignment = new AgentAlignmentState(agents);
            var rootLanguage = ((string?)doc.Root?.Attribute(NsXml + "lang"))?.Trim();
            var pNodes = BodyParagraphs(doc).ToList();
            var alignmentByLine = pNodes
                .Select((node, index) => new
                {
                    Node = node,
                    Index = index,
                    StartTime = GetLineStartTime(node)
                })
                .OrderBy(line => line.StartTime ?? int.MaxValue)
                .ThenBy(line => line.Index)
                .ToDictionary(
                    line => line.Node,
                    line => (Alignment: agentAlignment.GetAlignment((string?)line.Node.Attribute(NsTtm + "agent")), line.StartTime));
            bool anyLineSynced = false;
            bool anySyllableSynced = false;

            foreach (var p in pNodes)
            {
                var key = GetLineKey(p);
                var agentId = ((string?)p.Attribute(NsTtm + "agent"))?.Trim();
                var (align, begin) = alignmentByLine[p];
                var end = EndTime(p, begin);
                var main = new Voice();
                var bg = new Voice();
                var backgroundGroups = pronunciationLines == null ? null : new List<SourceBackground>();
                CollectSyllablesFromNodes(p.Nodes(), main, bg, isBackgroundContext: false, paragraphEnd: end,
                    onCollected: backgroundGroups == null ? null : (element, syllable, background) =>
                    {
                        if (!background) return;
                        var group = element.AncestorsAndSelf().TakeWhile(ancestor => ancestor != p)
                            .LastOrDefault(IsBackgroundSpan);
                        if (group == null) return;
                        var sourceGroup = backgroundGroups.FirstOrDefault(item => item.Element == group);
                        if (sourceGroup == null)
                        {
                            sourceGroup = new SourceBackground { Element = group };
                            backgroundGroups.Add(sourceGroup);
                        }
                        sourceGroup.Syllables.Add(syllable);
                    });

                var mainSyllables = main.Syllables;
                var bgSyllables = bg.Syllables;

                ILineInfo? line = null;

                if (mainSyllables.Count > 0)
                {
                    anySyllableSynced = true;
                    line = new SyllableLineInfo(mainSyllables);
                }
                else
                {
                    var text = main.Text;

                    if (begin.HasValue && (!string.IsNullOrWhiteSpace(text) || !string.IsNullOrWhiteSpace(bg.Text)))
                    {
                        anyLineSynced |= !string.IsNullOrWhiteSpace(text);
                        line = new LineInfo(text, begin.Value, end);
                    }
                }

                if (line == null)
                    continue;

                // Alignment
                SetAlignment(line, align);

                // Background -> SubLine
                if (bgSyllables.Count > 0)
                {
                    anySyllableSynced = true;
                    NormalizeBracketInnerSpacingForBgLyrics(bgSyllables);

                    var subLine = (ILineInfo)new SyllableLineInfo(bgSyllables);
                    SetAlignment(subLine, align);
                    SetSubLine(line, subLine);
                }
                else if (begin.HasValue && !string.IsNullOrWhiteSpace(bg.Text))
                {
                    anyLineSynced = true;
                    SetSubLine(line, new LineInfo(bg.Text, begin.Value, end) { LyricsAlignment = align });
                }

                // Translations
                if (!string.IsNullOrEmpty(key) && translations.TryGetValue(key, out var tmap))
                {
                    var replacement = tmap
                        .Where(kv => kv.Key.type.Equals("replacement", StringComparison.OrdinalIgnoreCase))
                        .FirstOrDefault(kv => UseReplacement(kv.Key.lang, rootLanguage, useEmbeddedSimplifiedChineseLyrics));

                    if (replacement.Value != null)
                    {
                        line = ApplyReplacement(line, replacement.Value, bg.BackgroundCount);
                        if (IsLanguage(replacement.Key.lang, "zh-Hans"))
                            data.TrackMetadata!.Language = new List<string> { "zh-Hans" };
                        SetAlignment(line, align);
                    }

                    // subtitle translations
                    var subtitles = tmap
                        .Where(kv => kv.Key.type.Equals("subtitle", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    if (subtitles.Count > 0)
                    {
                        line = ApplySubtitleTranslations(line, subtitles);
                        SetAlignment(line, align);
                    }
                }

                var cue = new TtmlCue(info, agentId, begin);
                if (line is SyllableLineInfo timed) timed.Cue = cue;
                else if (line is LineInfo plain) plain.Cue = cue;
                data.Lines!.Add(line);
                pronunciationLines?.Add(new PronunciationLine
                {
                    Element = p,
                    Line = line,
                    Index = data.Lines.Count - 1,
                    BackgroundSyllables = bgSyllables,
                    BackgroundGroups = backgroundGroups!
                });
            }

            if (anyLineSynced && anySyllableSynced) data.File!.SyncTypes = SyncTypes.MixedSynced;
            else if (anyLineSynced) data.File!.SyncTypes = SyncTypes.LineSynced;
            else if (anySyllableSynced) data.File!.SyncTypes = SyncTypes.SyllableSynced;
            else data.File!.SyncTypes = SyncTypes.Unknown;

            return data;
        }

        // =========================
        // Safe setters (ILineInfo has readonly properties)
        // =========================
        private static void SetAlignment(ILineInfo line, LyricsAlignment alignment)
        {
            if (line is LineInfo li) li.LyricsAlignment = alignment;
            else if (line is SyllableLineInfo sl) sl.LyricsAlignment = alignment;
        }

        private static void SetSubLine(ILineInfo line, ILineInfo? subLine)
        {
            if (line is LineInfo li) li.SubLine = subLine;
            else if (line is SyllableLineInfo sl) sl.SubLine = subLine;
        }

        // =========================
        // Duet alignment
        // =========================
        private static List<Agent> ParseAgents(XDocument doc)
        {
            var agents = new List<Agent>();
            foreach (var a in doc.Descendants(NsTtm + "agent"))
            {
                var id = (string?)a.Attribute(NsXml + "id");
                if (string.IsNullOrWhiteSpace(id)) continue;

                var type = ((string?)a.Attribute("type") ?? string.Empty).Trim();
                agents.Add(new Agent { Id = id.Trim(), Type = type });
            }
            return agents;
        }

        // =========================
        // iTunes metadata + translations
        // =========================
        private static void ParseITunesMetadata(XDocument doc, LyricsData data)
        {
            var metadata = doc.Descendants(NsTtml + "metadata").FirstOrDefault();
            var meta = doc.Descendants(NsItunes + "iTunesMetadata").FirstOrDefault();

            ParseTrackMetadata(doc, metadata, meta, data);

            if (meta == null) return;

            var leadingSilence = (string?)meta.Attribute("leadingSilence");
            if (!string.IsNullOrWhiteSpace(leadingSilence))
            {
                (data.File!.AdditionalInfo as GeneralAdditionalInfo)!.Attributes!
                    .Add(new KeyValuePair<string, string>("leadingSilence", leadingSilence));
            }

            var writers = meta.Descendants(NsItunes + "songwriter")
                .Select(x => (x.Value ?? string.Empty).Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList();

            if (writers.Count > 0)
                data.Writers = writers;
        }

        private static void ParseTrackMetadata(XDocument doc, XElement? metadata, XElement? iTunesMetadata, LyricsData data)
        {
            data.TrackMetadata ??= new TrackMetadata();
            var track = data.TrackMetadata;

            SetIfEmpty(x => track.Title = x, track.Title,
                FindMetadataValue(iTunesMetadata, metadata, doc.Root, "title", "trackTitle", "songTitle", "songName", "musicName"));
            SetIfEmpty(x => track.Artist = x, track.Artist,
                FindMetadataValue(iTunesMetadata, metadata, doc.Root, "artist", "artists", "artistName", "songArtist", "singer", "performer", "performers"));
            SetIfEmpty(x => track.Album = x, track.Album,
                FindMetadataValue(iTunesMetadata, metadata, doc.Root, "album", "albumName"));
            SetIfEmpty(x => track.AlbumArtist = x, track.AlbumArtist,
                FindMetadataValue(iTunesMetadata, metadata, doc.Root, "albumArtist", "albumArtistName"));
            SetIfEmpty(x => track.Isrc = x, track.Isrc,
                FindMetadataValue(iTunesMetadata, metadata, doc.Root, "isrc"));

            if (!track.DurationMs.HasValue)
            {
                var bodyDur = doc.Descendants(NsTtml + "body")
                    .Select(x => (string?)x.Attribute("dur"))
                    .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

                var duration = ParseTimeMs(bodyDur) ?? ParseMetadataDuration(iTunesMetadata, metadata, doc.Root);
                if (duration.HasValue)
                    track.DurationMs = duration.Value;
            }

            var rootLang = (string?)doc.Root?.Attribute(NsXml + "lang");
            if (!string.IsNullOrWhiteSpace(rootLang))
            {
                track.Language = new List<string> { rootLang.Trim() };
            }
        }

        private static void SetIfEmpty(Action<string> setter, string? currentValue, string? newValue)
        {
            if (string.IsNullOrWhiteSpace(currentValue) && !string.IsNullOrWhiteSpace(newValue))
                setter(newValue.Trim());
        }

        private static string? FindMetadataValue(params object?[] rootsAndKeys)
        {
            var roots = rootsAndKeys.OfType<XElement>().Distinct().ToList();
            var keys = rootsAndKeys.OfType<string>().Select(NormalizeMetadataKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var root in roots)
            {
                foreach (var element in root.DescendantsAndSelf())
                {
                    foreach (var attr in element.Attributes())
                    {
                        if (keys.Contains(NormalizeMetadataKey(attr.Name.LocalName)) && !string.IsNullOrWhiteSpace(attr.Value))
                            return attr.Value.Trim();
                    }

                    var key = GetMetadataKey(element);
                    if (!string.IsNullOrWhiteSpace(key) && keys.Contains(NormalizeMetadataKey(key)))
                    {
                        var value = GetMetadataValue(element);
                        if (!string.IsNullOrWhiteSpace(value))
                            return value.Trim();
                    }

                    if (keys.Contains(NormalizeMetadataKey(element.Name.LocalName)))
                    {
                        var value = GetElementOwnText(element);
                        if (!string.IsNullOrWhiteSpace(value))
                            return value.Trim();
                    }
                }
            }

            return null;
        }

        private static int? ParseMetadataDuration(params XElement?[] roots)
        {
            foreach (var key in new[] { "durationMs", "durationInMillis", "duration", "length" })
            {
                var value = FindMetadataValue(roots[0], roots[1], roots[2], key);
                if (string.IsNullOrWhiteSpace(value)) continue;

                if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var integerValue)
                    && (key.Contains("Ms", StringComparison.OrdinalIgnoreCase)
                        || key.Contains("Millis", StringComparison.OrdinalIgnoreCase)
                        || integerValue > 10000))
                {
                    return integerValue;
                }

                var parsed = ParseTimeMs(value);
                if (parsed.HasValue)
                    return parsed.Value;
            }

            return null;
        }

        private static string? GetMetadataKey(XElement element)
            => (string?)element.Attribute("key")
                ?? (string?)element.Attribute("name")
                ?? (string?)element.Attribute("property");

        private static string? GetMetadataValue(XElement element)
            => (string?)element.Attribute("value")
                ?? (string?)element.Attribute("content")
                ?? GetElementOwnText(element);

        private static string GetElementOwnText(XElement element)
            => string.Concat(element.Nodes().OfType<XText>().Select(x => x.Value)).Trim();

        private static string NormalizeMetadataKey(string key)
            => Regex.Replace(key, @"[^A-Za-z0-9]", string.Empty);

        private static bool IsLanguage(string? lang, string languagePrefix)
            => !string.IsNullOrWhiteSpace(lang)
                && (lang.Equals(languagePrefix, StringComparison.OrdinalIgnoreCase)
                    || lang.StartsWith(languagePrefix + "-", StringComparison.OrdinalIgnoreCase));


        private static IEnumerable<XElement> BodyParagraphs(XDocument doc)
        {
            XContainer content = doc.Root?.Element(NsTtml + "body") ?? (XContainer)doc;
            return content.Descendants(NsTtml + "p")
                .Where(p => !p.Ancestors().Any(a => a.Name.LocalName is "metadata" or "translation" or "transliteration" or "pronunciation"));
        }

        private static bool IsTtmlElement(XElement element, string name)
            => element.Name == NsTtml + name || element.Name == NsItunes + name;

        // 未标注语言的替换沿用原有行为，简体版本遵循用户偏好。
        public static bool UseReplacement(string? language, string? originalLanguage, bool useSimplified)
            => IsLanguage(language, "zh-Hans") ? useSimplified
                : string.IsNullOrWhiteSpace(language) || string.IsNullOrWhiteSpace(originalLanguage)
                    || string.Equals(language, originalLanguage, StringComparison.OrdinalIgnoreCase);

        private static Dictionary<string, Dictionary<(string type, string lang), TranslationValue>> ParseTranslations(XDocument doc)
        {
            var result = new Dictionary<string, Dictionary<(string type, string lang), TranslationValue>>(StringComparer.Ordinal);

            var head = doc.Root?.Element(NsTtml + "head");
            if (head == null) return result;
            foreach (var translation in head.Descendants().Where(e => IsTtmlElement(e, "translation")))
            {
                var type = ((string?)translation.Attribute("type") ?? string.Empty).Trim();
                if (type.Length == 0) type = "subtitle";

                foreach (var textNode in translation.Elements().Where(e => IsTtmlElement(e, "text")))
                {
                    var key = ((string?)textNode.Attribute("for") ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(key)) continue;

                    var lang = ((string?)textNode.Attribute(NsXml + "lang") ?? (string?)translation.Attribute(NsXml + "lang") ?? "").Trim();
                    var main = new Voice();
                    var bg = new Voice();
                    CollectSyllablesFromNodes(textNode.Nodes(), main, bg, false, replacement: type.Equals("replacement", StringComparison.OrdinalIgnoreCase));
                    var value = main.Text;
                    if (string.IsNullOrWhiteSpace(value) && string.IsNullOrWhiteSpace(bg.Text)) continue;

                    if (!result.TryGetValue(key, out var map))
                    {
                        map = new Dictionary<(string type, string lang), TranslationValue>();
                        result[key] = map;
                    }

                    map[(type, lang)] = new TranslationValue
                    {
                        Text = value,
                        SpanTexts = main.Syllables.ConvertAll(s => s.Text),
                        BackgroundText = bg.BackgroundCount == 0 ? null : bg.Text,
                        BackgroundParts = bg.Syllables.ConvertAll(s => s.Text),
                        BackgroundCount = bg.BackgroundCount
                    };
                }
            }

            return result;
        }

        /// <summary>读取 TTML 文本节点，保留单词间隔和显式的 xml:space。</summary>
        public static string ReadLiteral(XText text)
        {
            var value = text.Value;
            if (!value.Contains('\n') || text.Ancestors().Select(a => (string?)a.Attribute(NsXml + "space"))
                .FirstOrDefault(space => space != null) == "preserve") return value;
            if (string.IsNullOrWhiteSpace(value) && text.PreviousNode is XElement left && text.NextNode is XElement right
                && IsTtmlElement(left, "span") && IsTtmlElement(right, "span")
                && !IsBackgroundSpan(left) && !IsBackgroundSpan(right)
                && IsWordLetter(left.Value.LastOrDefault()) && IsWordLetter(right.Value.FirstOrDefault()))
                return " ";
            if (string.IsNullOrWhiteSpace(value)) return "";
            // 换行周围的缩进折叠为空格，保留与相邻片段之间的分词边界。
            value = Regex.Replace(value, @"[ \t\r]*\n\s*", " ");
            if (text.PreviousNode == null) value = value.TrimStart();
            if (text.NextNode == null) value = value.TrimEnd();
            return value;

            static bool IsWordLetter(char c) => c <= '\u024f' && char.IsLetterOrDigit(c);
        }

        // =========================
        // Syllable collection (main + background)
        // =========================
        private sealed class Voice
        {
            public readonly List<SyllableInfo> Syllables = new();
            public string Prefix = "";
            public int BackgroundCount;
            public string Text => Syllables.Count == 0 ? Prefix : string.Concat(Syllables.Select(s => s.Text));
        }

        private static void CollectSyllablesFromNodes(IEnumerable<XNode> nodes, Voice main, Voice bg, bool isBackgroundContext,
            int? paragraphEnd = null, bool replacement = false, Action<XElement, SyllableInfo, bool>? onCollected = null)
        {
            foreach (var node in nodes)
            {
                if (node is XText xt)
                {
                    AppendToPrevious(ReadLiteral(xt), isBackgroundContext ? bg : main);
                    continue;
                }

                if (node is XElement el)
                {
                    if (IsTtmlElement(el, "span"))
                    {
                        var isBg = isBackgroundContext || IsBackgroundSpan(el);
                        if (isBg && !isBackgroundContext) bg.BackgroundCount++;

                        var beginAttr = (string?)el.Attribute("begin");
                        if ((replacement || !string.IsNullOrWhiteSpace(beginAttr))
                            && !el.Descendants().Any(x => IsTtmlElement(x, "span") && (replacement || x.Attribute("begin") != null || IsBackgroundSpan(x))))
                        {
                            var beginMs = replacement ? 0 : ParseSourcePronunciationTime(beginAttr);
                            var voice = isBg ? bg : main;
                            var raw = string.Concat(el.DescendantNodes().OfType<XText>().Select(ReadLiteral));

                            if (!beginMs.HasValue)
                                AppendToPrevious(raw, voice);
                            else
                            {
                                var endMs = EndTime(el, beginMs) ?? (IsBackgroundSpan(el) ? paragraphEnd : null) ?? beginMs.Value;

                                // Spaces belong to previous token
                                raw = MoveLeadingSpacesToPrevious(raw, voice.Syllables);

                                if (raw.Length > 0)
                                {
                                    if (voice.Syllables.Count == 0) raw = voice.Prefix + raw;
                                    var syllable = new SyllableInfo(raw, beginMs.Value, Math.Max(beginMs.Value, endMs));
                                    voice.Syllables.Add(syllable);
                                    onCollected?.Invoke(el, syllable, isBg);
                                }
                            }
                        }
                        else
                        {
                            // container span
                            CollectSyllablesFromNodes(el.Nodes(), main, bg, isBg, paragraphEnd, replacement, onCollected);
                        }
                    }
                    else
                    {
                        CollectSyllablesFromNodes(el.Nodes(), main, bg, isBackgroundContext, paragraphEnd, replacement, onCollected);
                    }
                }
            }
        }

        private static void AppendToPrevious(string text, Voice voice)
        {
            if (voice.Syllables.Count == 0) voice.Prefix += text;
            else voice.Syllables[^1].Text += text;
        }

        private static string MoveLeadingSpacesToPrevious(string text, List<SyllableInfo> list)
        {
            if (string.IsNullOrEmpty(text) || list.Count == 0) return text;

            int i = 0;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i == 0) return text;

            list[^1].Text += text[..i];
            return text[i..];
        }

        private static void NormalizeBracketInnerSpacingForBgLyrics(List<SyllableInfo> syllables)
        {
            if (syllables == null || syllables.Count == 0)
                return;

            syllables[0].Text = Regex.Replace(
                syllables[0].Text,
                @"\s+(\(|（)",
                "$1"
            );

            syllables[^1].Text = Regex.Replace(
                syllables[^1].Text,
                @"(\)|）)\s+",
                "$1"
            );
        }

        // =========================
        // Replacement / subtitle translations
        // =========================
        private static ILineInfo ApplyReplacement(ILineInfo line, TranslationValue value, int backgroundCount)
        {
            var replacement = value.Text;

            static string NormalizeSpaces(string s)
                => Regex.Replace((s ?? string.Empty).Trim(), @"\s+", " ");

            // Extract ONLY the first bracket segment (supports () and （）).
            // Returns:
            // - mainText: original with that first bracket segment removed
            // - bracketSegmentWithBrackets: the matched "(...)" or "（...）" INCLUDING brackets (or null if none)
            static (string mainText, string? bracketSegmentWithBrackets) SplitFirstBracketSegmentKeepBrackets(string text)
            {
                text = NormalizeText(text);

                var m = Regex.Match(text, @"\(([^)]*)\)|（([^）]*)）");
                if (!m.Success)
                    return (NormalizeSpaces(text), null);

                // matched string includes brackets already
                var bracketSeg = m.Value;

                // remove only this first match
                var main = text.Remove(m.Index, m.Length);
                main = NormalizeSpaces(main);

                return (main, bracketSeg);
            }

            // For background: remove spaces OUTSIDE brackets (left bracket preceding spaces / right bracket trailing spaces),
            // keep brackets themselves and inner content unchanged.
            static string NormalizeBracketOuterSpaces(string s)
            {
                s = NormalizeText(s);

                // Remove spaces before '(' or '（'
                s = Regex.Replace(s, @"\s+(\(|（)", "$1");
                // Remove spaces after ')' or '）'
                s = Regex.Replace(s, @"(\)|）)\s+", "$1");

                return s;
            }

            // Replace a syllable line's text with best-effort length mapping; fallback to single syllable
            static SyllableLineInfo ReplaceSyllableLineText(SyllableLineInfo sLine, string newText)
            {
                var sylls = sLine.Syllables.ToList();
                var lens = sylls.Select(s => s.Text?.Length ?? 0).ToList();
                var totalLen = lens.Sum();

                if (totalLen == newText.Length && totalLen > 0)
                {
                    int idx = 0;
                    var newSylls = new List<ISyllableInfo>(sylls.Count);

                    for (int i = 0; i < sylls.Count; i++)
                    {
                        int len = lens[i];
                        if (idx + len < newText.Length && char.IsLowSurrogate(newText[idx + len])) break;
                        var chunk = len > 0 ? newText.Substring(idx, len) : string.Empty;
                        idx += len;

                        newSylls.Add(new SyllableInfo(chunk, sylls[i].StartTime, sylls[i].EndTime));
                    }

                    if (idx == totalLen) return new SyllableLineInfo(newSylls);
                }

                // fallback: collapse to one syllable spanning the original line time range
                var start = sLine.StartTime ?? 0;
                var end = sLine.EndTime ?? start;
                return new SyllableLineInfo(new[] { new SyllableInfo(newText, start, end) });
            }

            static SyllableLineInfo? ReplaceSyllableLineParts(SyllableLineInfo sLine, IReadOnlyList<string>? newParts)
            {
                if (newParts == null || newParts.Count == 0 || newParts.Count != sLine.Syllables.Count)
                    return null;

                var newSylls = new List<ISyllableInfo>(sLine.Syllables.Count);
                for (int i = 0; i < sLine.Syllables.Count; i++)
                {
                    var syllable = sLine.Syllables[i];
                    var originalText = syllable.Text ?? string.Empty;
                    var replacementText = NormalizeText(newParts[i]);

                    var leading = char.IsWhiteSpace(replacementText.FirstOrDefault()) ? "" : Regex.Match(originalText, @"^\s+").Value;
                    var trailing = char.IsWhiteSpace(replacementText.LastOrDefault()) ? "" : Regex.Match(originalText, @"\s+$").Value;
                    newSylls.Add(new SyllableInfo(leading + replacementText + trailing, syllable.StartTime, syllable.EndTime));
                }

                return new SyllableLineInfo(newSylls);
            }

            // Replace a line's text (mainly for LineInfo)
            static LineInfo ReplaceLineText(LineInfo li, string newText)
            {
                li.Text = NormalizeText(newText);
                return li;
            }

            // Preserve existing subline reference (may be null)
            var existingSub = line.SubLine;

            string mainReplacement = replacement;
            string? bgReplacement = value.BackgroundCount == backgroundCount ? value.BackgroundText : null;

            if (existingSub != null && value.BackgroundCount == 0)
            {
                var (mainText, bracketSegmentWithBrackets) = SplitFirstBracketSegmentKeepBrackets(replacement);
                mainReplacement = mainText;
                bgReplacement = bracketSegmentWithBrackets;

                if (!string.IsNullOrWhiteSpace(bgReplacement))
                    bgReplacement = NormalizeBracketOuterSpaces(bgReplacement!);
            }

            // ---- Apply to MAIN line ----
            ILineInfo newMain;

            if (string.IsNullOrWhiteSpace(mainReplacement))
                newMain = line;
            else if (line is SyllableLineInfo sMain)
            {
                newMain = ReplaceSyllableLineParts(sMain, mainReplacement == replacement ? value.SpanTexts : null)
                    ?? ReplaceSyllableLineText(sMain, mainReplacement);
            }
            else if (line is LineInfo liMain)
            {
                newMain = ReplaceLineText(liMain, mainReplacement);
            }
            else
            {
                // Unknown type: do nothing
                newMain = line;
            }

            if (existingSub != null && !string.IsNullOrWhiteSpace(bgReplacement))
            {
                ILineInfo newSub = existingSub;

                if (existingSub is SyllableLineInfo sSub)
                {
                    newSub = ReplaceSyllableLineParts(sSub, value.BackgroundParts) ?? ReplaceSyllableLineText(sSub, bgReplacement!);
                    SetAlignment(newSub, existingSub.LyricsAlignment);
                }
                else if (existingSub is LineInfo liSub)
                {
                    newSub = ReplaceLineText(liSub, bgReplacement!);
                }

                // Attach subline back (ILineInfo.SubLine is readonly, but LineInfo/SyllableLineInfo aren't)
                if (newMain is LineInfo li) li.SubLine = newSub;
                else if (newMain is SyllableLineInfo sl) sl.SubLine = newSub;
                // else: cannot attach
            }
            else
            {
                // Keep existing subline if any
                if (existingSub != null)
                {
                    if (newMain is LineInfo li) li.SubLine = existingSub;
                    else if (newMain is SyllableLineInfo sl) sl.SubLine = existingSub;
                }
            }

            return newMain;
        }

        private static ILineInfo ApplySubtitleTranslations(
            ILineInfo line,
            List<KeyValuePair<(string type, string lang), TranslationValue>> subtitles)
        {
            var align = line.LyricsAlignment;
            var subLine = line.SubLine; // may be null

            // Build lang->value map (dedupe)
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var bgDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in subtitles)
            {
                var k = NormalizeLangKey(kv.Key.lang);
                var mainText = kv.Value.Text;
                var bgText = kv.Value.BackgroundText;
                if (bgText == null)
                    (mainText, bgText) = SplitSubtitleByParentheses(mainText);
                if (!string.IsNullOrWhiteSpace(mainText))
                    dict.TryAdd(k, mainText);
                if (!string.IsNullOrWhiteSpace(bgText))
                    bgDict.TryAdd(k, bgText!);
            }

            // Apply to MAIN line
            ILineInfo mainOut;
            if (line is SyllableLineInfo sLine)
            {
                var full = line as FullSyllableLineInfo ?? new FullSyllableLineInfo(sLine);
                foreach (var kv in dict)
                {
                    if (!full.Translations.ContainsKey(kv.Key))
                        full.Translations[kv.Key] = kv.Value;
                }
                mainOut = full;
            }
            else
            {
                if (line is not LineInfo li) return line;

                var full = line as FullLineInfo ?? new FullLineInfo(li);
                foreach (var kv in dict)
                {
                    if (!full.Translations.ContainsKey(kv.Key))
                        full.Translations[kv.Key] = kv.Value;
                }
                mainOut = full;
            }

            // Apply to SUBLINE (background translation) if extracted
            if (subLine != null && bgDict.Count > 0)
            {
                ILineInfo subOut = subLine;

                if (subLine is SyllableLineInfo subSyll)
                {
                    var subFull = subLine as FullSyllableLineInfo ?? new FullSyllableLineInfo(subSyll);
                    foreach (var kv in bgDict)
                    {
                        if (!subFull.Translations.ContainsKey(kv.Key))
                            subFull.Translations[kv.Key] = kv.Value;
                    }
                    subOut = subFull;
                }
                else if (subLine is LineInfo subLi)
                {
                    var subFull = subLine as FullLineInfo ?? new FullLineInfo(subLi);
                    foreach (var kv in bgDict)
                    {
                        if (!subFull.Translations.ContainsKey(kv.Key))
                            subFull.Translations[kv.Key] = kv.Value;
                    }
                    subOut = subFull;
                }

                // reattach subline to main
                SetSubLine(mainOut, subOut);
            }
            else
            {
                // keep existing subline
                SetSubLine(mainOut, subLine);
            }

            // keep alignment
            SetAlignment(mainOut, align);
            return mainOut;
        }

        private static (string main, string? bg) SplitSubtitleByParentheses(string value)
        {
            value = NormalizeText(value);

            var m = Regex.Match(value, @"\(([^)]*)\)|（([^）]*)）");
            if (!m.Success)
            {
                return (NormalizeSpaces(value), null);
            }

            string inner = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            inner = NormalizeSpaces(inner);

            var main = value.Remove(m.Index, m.Length);
            main = NormalizeSpaces(main);

            return (main, string.IsNullOrWhiteSpace(inner) ? null : inner);
        }

        private static string NormalizeSpaces(string s)
        {
            s = s.Trim();
            // collapse whitespace runs into single spaces
            s = Regex.Replace(s, @"\s+", " ");
            return s;
        }

        private static string NormalizeLangKey(string lang)
        {
            if (string.IsNullOrWhiteSpace(lang)) return "und";
            lang = lang.Trim();
            if (lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "zh";
            return lang;
        }

        // =========================
        // Time parsing
        // =========================
        private static string NormalizeText(string text) => text.Replace("\r", "").Replace("\n", "");

        private static int? EndTime(XElement element, int? begin)
        {
            if (ParseSourcePronunciationTime((string?)element.Attribute("end")) is int end) return end;
            return begin is int start && ParseSourcePronunciationTime((string?)element.Attribute("dur")) is int duration
                && duration <= int.MaxValue - start ? start + duration : null;
        }

        private static int? GetLineStartTime(XElement line)
        {
            var lineStart = ParseSourcePronunciationTime((string?)line.Attribute("begin"));
            if (lineStart.HasValue)
                return lineStart;

            var spanStarts = line.Descendants().Where(e => IsTtmlElement(e, "span"))
                .Select(span => ParseSourcePronunciationTime((string?)span.Attribute("begin")))
                .Where(time => time.HasValue)
                .Select(time => time!.Value)
                .ToList();

            return spanStarts.Count > 0 ? spanStarts.Min() : null;
        }

        private static int? ParseTimeMs(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim();

            if (value.EndsWith("s", StringComparison.OrdinalIgnoreCase))
                value = value[..^1];

            try
            {
                if (value.Contains(':'))
                {
                    var parts = value.Split(':');
                    double seconds;

                    if (parts.Length == 2)
                    {
                        var minutes = double.Parse(parts[0], CultureInfo.InvariantCulture);
                        var sec = double.Parse(parts[1], CultureInfo.InvariantCulture);
                        seconds = minutes * 60d + sec;
                    }
                    else if (parts.Length == 3)
                    {
                        var hours = double.Parse(parts[0], CultureInfo.InvariantCulture);
                        var minutes = double.Parse(parts[1], CultureInfo.InvariantCulture);
                        var sec = double.Parse(parts[2], CultureInfo.InvariantCulture);
                        seconds = hours * 3600d + minutes * 60d + sec;
                    }
                    else
                    {
                        seconds = double.Parse(value.Replace(':', '.'), CultureInfo.InvariantCulture);
                    }

                    return (int)Math.Round(seconds * 1000d, MidpointRounding.AwayFromZero);
                }

                var s2 = double.Parse(value, CultureInfo.InvariantCulture);
                return (int)Math.Round(s2 * 1000d, MidpointRounding.AwayFromZero);
            }
            catch
            {
                return null;
            }
        }
    }
}
