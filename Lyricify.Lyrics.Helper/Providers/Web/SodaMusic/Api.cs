using Newtonsoft.Json.Linq;

namespace Lyricify.Lyrics.Providers.Web.SodaMusic
{
    public class Api : BaseApi
    {
        protected override string HttpRefer => "https://api.qishui.com/";

        protected override Dictionary<string, string>? AdditionalHeaders => null;

        protected override string? HttpUserAgent => UserAgent;

        protected override string? HttpCookie => null;

        public new const string UserAgent = "LunaPC/2.1.0(12292405)";

        private const string WebUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";

        private static readonly HttpClient SodaHttpClient = new();

        // 车机搜索返回 data.list，转换为原有的 ResultGroups[].Data[].Entity.Track。
        public async Task<SearchResult?> Search(string keyword)
        {
            var url = "https://api-vehicle.volcengine.com/v2/search/type" +
                $"?keyword={Uri.EscapeDataString(keyword)}&search_source=qishui&search_type=music&limit=20";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");

            using var response = await SodaHttpClient.SendAsync(request).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return ParseVehicleSearchResponse(json, keyword);
        }

        private static SearchResult? ParseVehicleSearchResponse(string json, string keyword)
        {
            var result = json.ToEntity<JObject>();
            if (result?.Value<int?>("errno") != 0 || result["data"] is not JObject data ||
                data["list"] is not JArray items)
                return null;

            var group = new ResultGroup
            {
                Id = "track",
                HasMore = data.Value<bool?>("has_more") ?? false,
                Data = new(),
            };

            foreach (var item in items.OfType<JObject>())
            {
                var id = item.Value<string>("item_id");
                var title = item.Value<string>("title");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title)) continue;

                var artist = (item["author_info"] as JObject)?.Value<string>("name");
                int.TryParse(item.Value<string>("duration"), out var seconds);
                var track = new TrackContainer
                {
                    Id = id,
                    Name = title,
                    Artists = ParseArtists(artist, keyword),
                    Album = new Album { Name = item.Value<string>("collection_name") ?? string.Empty },
                    Duration = seconds > 0 && seconds <= int.MaxValue / 1000 ? seconds * 1000 : 0,
                    LabelInfo = item["qishui_label_info"]?.ToObject<LabelInfo>(),
                };
                var cover = item.Value<string>("cover_url");
                if (!string.IsNullOrEmpty(cover))
                    track.Album.UrlCover = new UrlWithTemplate { Urls = new() { cover } };

                group.Data.Add(new ResultGroupItem
                {
                    Meta = new Meta { ItemType = "track" },
                    Entity = new Entity { Track = track },
                });
            }

            return new SearchResult
            {
                StatusCode = 0,
                StatusInfo = new StatusInfo { StatusMsg = result.Value<string>("msg") },
                ResultGroups = new() { group },
            };
        }

        private static List<Artist> ParseArtists(string? name, string keyword)
        {
            if (string.IsNullOrWhiteSpace(name)) return new();

            // 车机接口用 / 分隔艺人。搜索词中含完整艺名（如 AC/DC）时保留原名。
            if (keyword.Contains(name, StringComparison.OrdinalIgnoreCase))
                return new() { new Artist { Name = name } };

            return name.Split('/').Select(part => part.Trim())
                .Where(part => part.Length > 0)
                .Select(part => new Artist { Name = part }).ToList();
        }

        public async Task<TrackDetailResult?> GetDetail(string id)
        {
            try
            {
                var query = new Dictionary<string, string>
                {
                    { "track_id", id },
                    { "device_platform", "web" },
                };

                using var request = new HttpRequestMessage(HttpMethod.Get, BuildH5Url("seo_track", query));
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                request.Headers.TryAddWithoutValidation("User-Agent", WebUserAgent);

                using var response = await SodaHttpClient.SendAsync(request).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var resp = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var result = resp.ToEntity<TrackDetailResult>();

                if (result?.SeoTrack != null)
                {
                    result.Track ??= result.SeoTrack.Track;
                    result.TrackPlayer ??= result.SeoTrack.TrackPlayer;
                }

                return result;
            }
            catch
            {
                return null;
            }
        }

        private static string BuildH5Url(string path, Dictionary<string, string> query)
        {
            return $"https://beta-luna.douyin.com/luna/h5/{path}?" + string.Join("&", query.Select(pair =>
                $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        }
    }
}
