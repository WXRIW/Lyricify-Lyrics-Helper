using Lyricify.Lyrics.Helpers;
using Lyricify.Lyrics.Models;
using Lyricify.Lyrics.Parsers;
using Lyricify.Lyrics.Providers.Web.LRCLIB;
using Lyricify.Lyrics.Searchers;
using Newtonsoft.Json;
using Xunit;

namespace Lyricify.Lyrics.Helper.Tests;

public class LyricsfileTests
{
    private const string Words = """
        version: '1.0'
        metadata:
          title: Test
          artist: Artist
          album: Album
          duration_ms: 10000
          language: en
        lines:
        - text: 'One two three'
          start_ms: 150
          end_ms: 1400
          words:
          - { text: 'One ', start_ms: 150, end_ms: 300 }
          - { text: 'two ', start_ms: 400 }
          - { text: three, start_ms: 850 }
        """;

    private const string Lrc = "[00:00.04] Different text";

    [Fact]
    public void DetectsAndParsesWordTimingAndMetadata()
    {
        var yaml = "\uFEFF# example\r\n---\r\n" + Words;
        Assert.Equal(LyricsRawTypes.Lyricsfile, TypeHelper.GetLyricsTypes(yaml));
        Assert.True(TypeHelper.TryParseRawType(".lyricsfile.yaml", out var type));
        Assert.Equal(LyricsTypes.Lyricsfile, type.GetLyricsType());
        Assert.Equal("Lyricsfile", type.GetDisplayName());

        var data = ParseHelper.ParseLyrics(yaml)!;
        Assert.Equal(LyricsTypes.Lyricsfile, data.File!.Type);
        Assert.Equal(SyncTypes.SyllableSynced, data.File.SyncTypes);
        Assert.Equal("Test", data.TrackMetadata!.Title);
        Assert.Equal("Artist", data.TrackMetadata.Artist);
        Assert.Equal("Album", data.TrackMetadata.Album);
        Assert.Equal(10000, data.TrackMetadata.DurationMs);
        Assert.Equal("en", Assert.Single(data.TrackMetadata.Language!));
        var line = Assert.IsType<SyllableLineInfo>(Assert.Single(data.Lines!));
        Assert.Equal("One two three", line.Text);
        Assert.Equal(new[] { 150, 400, 850 }, line.Syllables.Select(s => s.StartTime));
        Assert.Equal(new[] { 300, 850, 1400 }, line.Syllables.Select(s => s.EndTime));
    }

    [Fact]
    public void PreservesOverlappingLinesAndDowngradesOnlyInvalidWords()
    {
        var data = ParseHelper.ParseLyrics(Words + "\n" + """
            - text: chorus
              start_ms: 800
              words: [{ text: chorus, start_ms: 800, end_ms: 700 }]
            - text: 歌词
              start_ms: 1500
              words: [{ text: 歌, start_ms: 1500 }, { text: 词, start_ms: 1750 }]
            """, LyricsRawTypes.Lyricsfile)!;
        Assert.Equal(SyncTypes.MixedSynced, data.File!.SyncTypes);
        Assert.Equal(1400, data.Lines![0].EndTime);
        Assert.Equal(800, Assert.IsType<LineInfo>(data.Lines[1]).StartTime);
        var last = Assert.IsType<SyllableLineInfo>(data.Lines[2]);
        Assert.Equal("歌词", last.Text);
        Assert.Equal(1750, last.EndTime);
    }

    [Fact]
    public void PlainBlockCanContainLrcAndBlankLines()
    {
        var data = ParseHelper.ParseLyrics("version: \"1.0\"\nplain: |\n  [00:01.00] text\n\n  next\n")!;
        Assert.Equal(SyncTypes.Unsynced, data.File!.SyncTypes);
        Assert.Equal(new[] { "[00:01.00] text", "", "next" }, data.Lines!.Select(l => l.Text));
    }

    [Fact]
    public void SearchAndDetailsPreserveBothVersions()
    {
        var json = JsonConvert.SerializeObject(new { hasWordSync = true, lyricsfile = Words, syncedLyrics = Lrc });
        var item = JsonConvert.DeserializeObject<SearchResultItem>(json)!;
        var record = JsonConvert.DeserializeObject<GetLyricResult>(json)!;
        Assert.True(new LRCLIBSearchResult(item).HasWordSync);
        Assert.Equal(150, item.ParseLyrics()!.Lines![0].StartTime);
        Assert.Equal(150, record.ParseLyrics()!.Lines![0].StartTime);
        Assert.Equal(Words, record.Lyricsfile);
        Assert.Equal(Lrc, record.SyncedLyrics);
        Assert.Equal(40, LrcParser.Parse(record.SyncedLyrics).Lines![0].StartTime);
        record.Instrumental = true;
        Assert.Null(record.ParseLyrics());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("version: '2.0'\nplain: text")]
    [InlineData("version: '1.0'\nlines: [")]
    [InlineData("version: '1.0'\nlines: [{text: x, start_ms: bad}]")]
    [InlineData("version: '1.0'\nplain: a\nplain: b")]
    [InlineData("version: '1.0'\nplain: &a text\ncopy: *a")]
    [InlineData("version: '1.0'\nmetadata: {instrumental: true}")]
    public void RejectsUnsupportedDocumentsAndFallsBackToLrc(string? yaml)
    {
        Assert.Null(LyricsfileParser.Parse(yaml));
        var result = new GetLyricResult { HasWordSync = true, Lyricsfile = yaml, SyncedLyrics = Lrc };
        Assert.Equal(LyricsTypes.Lrc, result.ParseLyrics()!.File!.Type);
    }

    [Fact]
    public void IgnoresEmptyTimestampsAndStaleWordSyncFlag()
    {
        var record = new GetLyricResult
        {
            HasWordSync = true,
            Lyricsfile = "version: '1.0'\nplain: fallback",
            SyncedLyrics = Lrc,
        };
        Assert.Equal(LyricsTypes.Lrc, record.ParseLyrics()!.File!.Type);
        record.SyncedLyrics = "[00:00.00]  \r\n[00:03.00]  ";
        Assert.Equal("fallback", Assert.Single(record.ParseLyrics()!.Lines!).Text);
    }

    [Theory]
    [InlineData("[00:00.01] version and lines", LyricsRawTypes.Lrc)]
    [InlineData("version: '1.0'\nother: value", LyricsRawTypes.Unknown)]
    [InlineData("version: '1.0'\nmetadata: {instrumental: true}", LyricsRawTypes.Lyricsfile)]
    public void DistinguishesLyricsfileFromOtherInputs(string input, LyricsRawTypes expected)
    {
        Assert.Equal(expected, TypeHelper.GetLyricsTypes(input));
    }

    [Fact]
    public void FallsBackInOrderWithoutWordSync()
    {
        var item = new SearchResultItem
        {
            Lyricsfile = "version: '1.0'\nlines: [{text: test, start_ms: 100}]",
            SyncedLyrics = Lrc,
            PlainLyrics = "a\r\nb",
        };
        Assert.Equal(LyricsTypes.Lrc, item.ParseLyrics()!.File!.Type);
        item.SyncedLyrics = "invalid";
        var yaml = item.ParseLyrics()!;
        Assert.Equal(LyricsTypes.Lyricsfile, yaml.File!.Type);
        Assert.Equal(SyncTypes.LineSynced, yaml.File.SyncTypes);
        item.Lyricsfile = null;
        var plain = item.ParseLyrics()!;
        Assert.Equal(SyncTypes.Unsynced, plain.File!.SyncTypes);
        Assert.Equal(2, plain.Lines!.Count);
        item.PlainLyrics = null;
        Assert.Null(item.ParseLyrics());
    }
}
