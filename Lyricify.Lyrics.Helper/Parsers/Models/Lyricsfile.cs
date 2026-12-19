namespace Lyricify.Lyrics.Parsers.Models
{
    internal sealed class LyricsfileDocument
    {
        public string? Version { get; set; }
        public Track? Metadata { get; set; }
        public List<Line>? Lines { get; set; }
        public string? Plain { get; set; }

        internal sealed class Track
        {
            public string? Title { get; set; }
            public string? Artist { get; set; }
            public string? Album { get; set; }
            public int? DurationMs { get; set; }
            public string? Language { get; set; }
            public bool Instrumental { get; set; }
        }

        internal class Segment
        {
            public string? Text { get; set; }
            public int? StartMs { get; set; }
            public int? EndMs { get; set; }
        }

        internal sealed class Line : Segment
        {
            public List<Segment>? Words { get; set; }
        }
    }
}
