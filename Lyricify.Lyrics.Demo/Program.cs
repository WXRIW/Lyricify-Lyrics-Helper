using Lyricify.Lyrics.Helpers;
using Lyricify.Lyrics.Models;
using Lyricify.Lyrics.Providers.Web.LRCLIB;

namespace Lyricify.Lyrics.Demo
{
    internal class Program
    {
        static void Main(string[] args)
        {
            // ParsersDemo();
            // GeneratorsDemo();
            // TypeDetectorDemo();
            // SearchDemo();
            LRCLIBDemo();
        }

        static void ParsersDemo()
        {
            /* Parsers Demo */

            LyricsData? lyricsData;

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/LyricifySyllableDemo.txt"), LyricsRawTypes.LyricifySyllable);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/LsMixQrcDemo.txt"), LyricsRawTypes.LyricifySyllable);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/LyricifyLinesDemo.txt"), LyricsRawTypes.LyricifyLines);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/LrcDemo.txt"), LyricsRawTypes.Lrc);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/QrcDemo.txt"), LyricsRawTypes.Qrc);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/KrcDemo.txt"), LyricsRawTypes.Krc);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/YrcDemo.txt"), LyricsRawTypes.Yrc);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));
            Helpers.Optimization.Yrc.StandardizeYrcLyrics(lyricsData!.Lines!); // 优化 YRC 歌词
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/SpotifyDemo.txt"), LyricsRawTypes.Spotify);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/SpotifySyllableDemo.txt"), LyricsRawTypes.Spotify);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/SpotifyUnsyncedDemo.txt"), LyricsRawTypes.Spotify);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/MusixmatchDemo.txt"), LyricsRawTypes.Musixmatch);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));
            Helpers.Optimization.Musixmatch.StandardizeMusixmatchLyrics(lyricsData!.Lines!); // 优化 Musixmatch 歌词
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));
        }

        static void GeneratorsDemo()
        {
            /* Generators Demo */

            // 读取歌词数据供后期生成使用
            LyricsData? lyricsData;
            lyricsData = ParseHelper.ParseLyrics(File.ReadAllText("RawLyrics/LyricifySyllableDemo.txt"), LyricsRawTypes.LyricifySyllable);
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(lyricsData, Newtonsoft.Json.Formatting.Indented));

            string? lyrics;

            lyrics = GenerateHelper.GenerateString(lyricsData!, LyricsTypes.LyricifySyllable);
            Console.WriteLine(lyrics);

            lyrics = GenerateHelper.GenerateString(lyricsData!, LyricsTypes.LyricifyLines);
            Console.WriteLine(lyrics);

            lyrics = GenerateHelper.GenerateString(lyricsData!, LyricsTypes.Lrc);
            Console.WriteLine(lyrics);

            lyrics = GenerateHelper.GenerateString(lyricsData!, LyricsTypes.Qrc);
            Console.WriteLine(lyrics);

            lyrics = GenerateHelper.GenerateString(lyricsData!, LyricsTypes.Krc);
            Console.WriteLine(lyrics);

            lyrics = GenerateHelper.GenerateString(lyricsData!, LyricsTypes.Yrc);
            Console.WriteLine(lyrics);
        }

        static void TypeDetectorDemo()
        {
            /* Type Detector Demo */

            Console.WriteLine(Helpers.Types.Lrc.IsLrc(File.ReadAllText("RawLyrics/LrcDemo.txt")));
            Console.WriteLine(Helpers.Types.Lrc.IsLrc(File.ReadAllText("RawLyrics/QrcDemo.txt")));
        }

        static void SearchDemo()
        {
            /* Search Demo */

            var search = SearchHelper.Search(new TrackMultiArtistMetadata()
            {
                Album = "RUNAWAY",
                AlbumArtists = new() { "OneRepublic" },
                Artists = new() { "OneRepublic" },
                DurationMs = 143264,
                Title = "RUNAWAY",
            }, Searchers.Searchers.Netease, Searchers.Helpers.CompareHelper.MatchType.Medium).Result;
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(search, Newtonsoft.Json.Formatting.Indented));

            //var qqSearch = new Searchers.QQMusicSearcher();
            //var result = qqSearch.SearchForResult(new TrackMultiArtistMetadata()
            //{
            //    Album = "GUTS",
            //    AlbumArtists = new() { "Olivia Rodrigo" },
            //    Artists = new() { "Olivia Rodrigo" },
            //    DurationMs = 211141,
            //    Title = "get him back!",
            //}).Result;
            //Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(result, Newtonsoft.Json.Formatting.Indented));
            //var _result = qqSearch.SearchForResults(new TrackMultiArtistMetadata()
            //{
            //    Album = "RUNAWAY",
            //    AlbumArtists = new() { "OneRepublic" },
            //    Artists = new() { "OneRepublic" },
            //    DurationMs = 143264,
            //    Title = "RUNAWAY",
            //}).Result;
            //Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(_result, Newtonsoft.Json.Formatting.Indented));

            //var neteaseSearch = new Searchers.NeteaseSearcher();
            //result = neteaseSearch.SearchForResult(new TrackMultiArtistMetadata()
            //{
            //    Album = "GUTS",
            //    AlbumArtists = new() { "Olivia Rodrigo" },
            //    Artists = new() { "Olivia Rodrigo" },
            //    DurationMs = 211141,
            //    Title = "get him back!",
            //}).Result;
            //Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(result, Newtonsoft.Json.Formatting.Indented));
            //_result = neteaseSearch.SearchForResults(new TrackMultiArtistMetadata()
            //{
            //    Album = "RUNAWAY",
            //    AlbumArtists = new() { "OneRepublic" },
            //    Artists = new() { "OneRepublic" },
            //    DurationMs = 143264,
            //    Title = "RUNAWAY",
            //}).Result;
            //Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(_result, Newtonsoft.Json.Formatting.Indented));
        }

        static void LRCLIBDemo()
        {
            /* LRCLIB Demo */

            // 方法1: 使用 SearchHelper 搜索
            Console.WriteLine("=== LRCLIB Search with SearchHelper ===");
            var search = SearchHelper.Search(new TrackMultiArtistMetadata()
            {
                Album = "RUNAWAY",
                AlbumArtists = new() { "OneRepublic" },
                Artists = new() { "OneRepublic" },
                DurationMs = 143264,
                Title = "RUNAWAY",
            }, Searchers.Searchers.LRCLIB, Searchers.Helpers.CompareHelper.MatchType.Medium).Result;
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(search, Newtonsoft.Json.Formatting.Indented));

            // 方法2: 使用 LRCLIB Searcher
            Console.WriteLine("\n=== LRCLIB Searcher ===");
            var lrclibSearcher = new Searchers.LRCLIBSearcher();
            var result = lrclibSearcher.SearchForResult(new TrackMultiArtistMetadata()
            {
                Album = "GUTS",
                AlbumArtists = new() { "Olivia Rodrigo" },
                Artists = new() { "Olivia Rodrigo" },
                DurationMs = 211141,
                Title = "get him back!",
            }).Result;
            Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(result, Newtonsoft.Json.Formatting.Indented));

            // 方法3: 直接使用 LRCLIB API 搜索
            Console.WriteLine("\n=== LRCLIB API Search ===");
            var searchResults = ProviderHelper.LRCLIBApi.Search("RUNAWAY", "OneRepublic").Result;
            foreach (var item in searchResults ?? new())
                Console.WriteLine($"{item.Id} {item.TrackName} - {item.ArtistName} (Word sync: {item.HasWordSync})");

            // 方法4: 使用 LRCLIB API 获取歌词
            Console.WriteLine("\n=== LRCLIB API Get Lyrics ===");
            var lyrics = ProviderHelper.LRCLIBApi.Get("RUNAWAY", "OneRepublic", "RUNAWAY", 143).Result;
            if (lyrics != null)
            {
                Console.WriteLine($"Track: {lyrics.TrackName} - {lyrics.ArtistName}");
                Console.WriteLine($"Album: {lyrics.AlbumName}");
                Console.WriteLine($"Duration: {lyrics.Duration}s");
                Console.WriteLine($"Instrumental: {lyrics.Instrumental}");

                var parsed = lyrics.ParseLyrics();
                Console.WriteLine($"Selected: {parsed?.File?.Type} ({parsed?.File?.SyncTypes})");
                var first = parsed?.Lines?.OfType<SyllableLineInfo>().FirstOrDefault();
                if (first != null)
                {
                    foreach (var word in first.Syllables)
                        Console.WriteLine($"{word.StartTime}-{word.EndTime} ms: {word.Text}");
                }

                if (!string.IsNullOrEmpty(lyrics.SyncedLyrics))
                {
                    Console.WriteLine("\nSynced Lyrics (LRC):");
                    Console.WriteLine(lyrics.SyncedLyrics);
                }

                if (!string.IsNullOrEmpty(lyrics.PlainLyrics))
                {
                    Console.WriteLine("\nPlain Lyrics:");
                    Console.WriteLine(lyrics.PlainLyrics);
                }
            }

            // 方法5: 通过 ID 获取歌词（如果你已知 ID）
            Console.WriteLine("\n=== LRCLIB API Get by ID ===");
            var lyricsById = ProviderHelper.LRCLIBApi.GetById(2268843).Result;
            Console.WriteLine($"Word sync: {lyricsById?.HasWordSync}");
            Console.WriteLine($"Lines: {lyricsById?.ParseLyrics()?.Lines?.Count}");
        }
    }
}