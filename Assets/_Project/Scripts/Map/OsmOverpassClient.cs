using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BusGame.Utils;
using UnityEngine;
using UnityEngine.Networking;

namespace BusGame.Map
{
    public enum OsmFailureReason
    {
        None = 0,
        NoInternet = 1,
        Timeout = 2,
        RateLimit = 3,
        HttpError = 4,
        EmptyData = 5,
        ParseError = 6
    }

    public struct OsmFetchResult
    {
        public bool Success;
        public MapTileData Data;
        public bool FromCache;
        public OsmFailureReason FailureReason;
        public string ErrorMessage;
        public string Endpoint;
        public long HttpStatus;
        public long ElapsedMs;
        public float RetryAfterSeconds;
        public int ByteCount;

        public string ShortReasonLabel
        {
            get
            {
                switch (FailureReason)
                {
                    case OsmFailureReason.NoInternet: return "no internet";
                    case OsmFailureReason.Timeout:    return "timeout";
                    case OsmFailureReason.RateLimit:  return "rate limit";
                    case OsmFailureReason.EmptyData:  return "empty data";
                    case OsmFailureReason.ParseError: return "parse error";
                    case OsmFailureReason.HttpError:  return HttpStatus > 0 ? $"HTTP {HttpStatus}" : "server error";
                    default:                          return string.Empty;
                }
            }
        }
    }

    /// <summary>
    /// Resilient OpenStreetMap tile client using small tiles, strict rate-limiting,
    /// per-endpoint cooldowns with Retry-After support, atomic disk caching, and exact
    /// failure categorization. NEVER silently substitutes fake grid roads!
    /// </summary>
    public class OsmOverpassClient
    {
        private const string UserAgent = "CityBusOpenWorld/3.2 (Unity Android free-roam; +https://github.com/jemishtapaniya/openworldgame)";
        private const string OsmApiHost = "api.openstreetmap.org";

        private static readonly string[] OverpassEndpoints =
        {
            "https://overpass-api.de/api/interpreter",
            "https://overpass.private.coffee/api/interpreter",
            "https://maps.mail.ru/osm/tools/overpass/api/interpreter",
            "https://overpass.kumi.systems/api/interpreter"
        };

        private static readonly Regex DigitsRegex = new Regex(@"\d+", RegexOptions.Compiled);
        private static readonly SemaphoreSlim RequestGate = new SemaphoreSlim(1, 1);

        // Polite per-host usage limits & cooldowns (avoids HTTP 429 bans!)
        private const float MinIntervalPerHostSeconds = 1.5f;
        private static readonly Dictionary<string, float> HostLastRequestTime = new Dictionary<string, float>();
        private static readonly Dictionary<string, float> EndpointCooldownUntil = new Dictionary<string, float>();
        private static readonly Dictionary<string, int> EndpointConsecutiveFailures = new Dictionary<string, int>();

        private readonly MapCacheStorage _cache;

        public string LastErrorMessage { get; private set; } = string.Empty;
        public OsmFailureReason LastFailureReason { get; private set; } = OsmFailureReason.None;

        public OsmOverpassClient(MapCacheStorage cache)
        {
            _cache = cache;
        }

        public static void ClearCooldowns()
        {
            EndpointCooldownUntil.Clear();
            EndpointConsecutiveFailures.Clear();
        }

        public async Task<OsmFetchResult> FetchTileAsync(
            TileCoord coord,
            float tileSizeMeters,
            double originLat,
            double originLon,
            bool allowNetwork = true)
        {
            // Small overlap ensures roads crossing tile borders connect cleanly without gaps
            Vector3 swWorld = new Vector3((coord.x - 0.52f) * tileSizeMeters, 0f, (coord.z - 0.52f) * tileSizeMeters);
            Vector3 neWorld = new Vector3((coord.x + 0.52f) * tileSizeMeters, 0f, (coord.z + 0.52f) * tileSizeMeters);
            (double south, double west) = GeoUtils.WorldToLatLon(swWorld, originLat, originLon);
            (double north, double east) = GeoUtils.WorldToLatLon(neWorld, originLat, originLon);

            // 1. Check bbox-snapped disk cache first (reused even if GPS origin shifts slightly!)
            if (TryLoadFromCache(coord, originLat, originLon, south, west, north, east, out MapTileData cachedTile))
            {
                LastFailureReason = OsmFailureReason.None;
                LastErrorMessage = string.Empty;
                return new OsmFetchResult
                {
                    Success = true,
                    Data = cachedTile,
                    FromCache = true,
                    FailureReason = OsmFailureReason.None
                };
            }

            if (!allowNetwork)
            {
                return RecordFailure(coord, OsmFailureReason.NoInternet, "Network downloads disabled", "offline", 0, 0, 5f, 0);
            }

            // 2. Immediate offline check (avoid wasting 20s hanging on dead sockets)
            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                return RecordFailure(coord, OsmFailureReason.NoInternet, "No internet connection", "device", 0, 0, 4f, 0);
            }

            // 3. Serialize network calls (strictly 1 at a time across the app to respect OSM/Overpass limits)
            await RequestGate.WaitAsync();
            try
            {
                // Re-check cache in case another queued request already wrote this tile
                if (TryLoadFromCache(coord, originLat, originLon, south, west, north, east, out MapTileData lateCached))
                {
                    LastFailureReason = OsmFailureReason.None;
                    LastErrorMessage = string.Empty;
                    return new OsmFetchResult
                    {
                        Success = true,
                        Data = lateCached,
                        FromCache = true,
                        FailureReason = OsmFailureReason.None
                    };
                }

                OsmFetchResult bestFailure = default;
                bestFailure.FailureReason = OsmFailureReason.Timeout;
                bestFailure.RetryAfterSeconds = 5f;
                bool triedAnyEndpoint = false;

                // 3A. Prefer filtered Overpass API mirrors first (~4-5x smaller mobile payload than raw OSM v0.6!)
                string query = BuildOverpassQuery(south, west, north, east);
                for (int i = 0; i < OverpassEndpoints.Length; i++)
                {
                    string ep = OverpassEndpoints[i];
                    if (IsOnCooldown(ep, out float remain))
                    {
                        bestFailure.RetryAfterSeconds = Mathf.Min(bestFailure.RetryAfterSeconds > 0f ? bestFailure.RetryAfterSeconds : remain, remain);
                        continue;
                    }

                    triedAnyEndpoint = true;
                    string host = GetHost(ep);
                    await WaitHostRateLimitAsync(host);
                    OsmFetchResult res = await PostOverpassWithSaveAsync(ep, query, coord, originLat, originLon, south, west, north, east);
                    if (res.Success)
                    {
                        MarkSuccess(ep);
                        LastFailureReason = OsmFailureReason.None;
                        LastErrorMessage = string.Empty;
                        return res;
                    }

                    MarkFailure(ep, res.FailureReason, res.RetryAfterSeconds);
                    bestFailure = res;
                }

                // 3B. Fallback to official OpenStreetMap v0.6 JSON map endpoint (great for small 300m tiles!)
                string osmEp = "https://api.openstreetmap.org/api/0.6/map.json";
                if (!IsOnCooldown(osmEp, out float osmRemain))
                {
                    triedAnyEndpoint = true;
                    await WaitHostRateLimitAsync(OsmApiHost);
                    OsmFetchResult res = await GetOfficialOsmMapJsonAsync(south, west, north, east, coord, originLat, originLon);
                    if (res.Success)
                    {
                        MarkSuccess(osmEp);
                        LastFailureReason = OsmFailureReason.None;
                        LastErrorMessage = string.Empty;
                        return res;
                    }
                    MarkFailure(osmEp, res.FailureReason, res.RetryAfterSeconds);
                    bestFailure = res;
                }
                else if (!triedAnyEndpoint)
                {
                    return RecordFailure(coord, OsmFailureReason.RateLimit,
                        $"All map servers cooling down ({Mathf.CeilToInt(osmRemain)}s)", "cooldown", 429, 0,
                        Mathf.Clamp(osmRemain, 2f, 30f), 0);
                }

                if (!triedAnyEndpoint)
                {
                    float wait = Mathf.Clamp(bestFailure.RetryAfterSeconds, 2f, 30f);
                    return RecordFailure(coord, OsmFailureReason.RateLimit,
                        $"Waiting for map server limit ({Mathf.CeilToInt(wait)}s)", "cooldown", 429, 0, wait, 0);
                }

                return RecordFailure(coord, bestFailure.FailureReason, bestFailure.ErrorMessage,
                    bestFailure.Endpoint, bestFailure.HttpStatus, bestFailure.ElapsedMs,
                    Mathf.Max(2.5f, bestFailure.RetryAfterSeconds), bestFailure.ByteCount);
            }
            finally
            {
                RequestGate.Release();
            }
        }

        private bool TryLoadFromCache(
            TileCoord coord, double originLat, double originLon,
            double south, double west, double north, double east,
            out MapTileData tile)
        {
            tile = null;
            if (_cache.TryLoadOsmJsonByBbox(south, west, north, east, out string json, out string path) ||
                TryLoadLegacyCache(originLat, originLon, coord, out json, out path))
            {
                var parseStatus = TryParseOverpassJson(json, coord, originLat, originLon, out MapTileData parsed, out string parseErr);
                if (parseStatus == OsmFailureReason.None && parsed != null && (parsed.Roads.Count > 0 || parsed.Buildings.Count > 0))
                {
                    tile = parsed;
                    return true;
                }

                // Evict corrupt or empty cache file so next load fetches fresh data
                Debug.LogWarning($"[OsmOverpassClient] Invalid cached tile {coord} ({parseStatus}: {parseErr}); evicting cache.");
                _cache.DeleteFileSafe(path);
            }
            return false;
        }

        private bool TryLoadLegacyCache(double originLat, double originLon, TileCoord coord, out string json, out string path)
        {
            path = _cache.GetOsmCachePath(originLat, originLon, coord);
            return _cache.TryLoadOsmJson(originLat, originLon, coord, out json);
        }

        private OsmFetchResult RecordFailure(
            TileCoord coord, OsmFailureReason reason, string message,
            string endpoint, long httpStatus, long elapsedMs, float retryAfter, int byteCount)
        {
            LastFailureReason = reason;
            LastErrorMessage = $"{reason}: {message}";
            Debug.LogWarning(
                $"[OsmOverpassClient] TILE FAIL {coord} | reason={reason} | endpoint={endpoint} | " +
                $"http={httpStatus} | ms={elapsedMs} | bytes={byteCount} | retryIn={retryAfter:F1}s | detail={message}");

            return new OsmFetchResult
            {
                Success = false,
                Data = null,
                FromCache = false,
                FailureReason = reason,
                ErrorMessage = message,
                Endpoint = endpoint,
                HttpStatus = httpStatus,
                ElapsedMs = elapsedMs,
                RetryAfterSeconds = retryAfter,
                ByteCount = byteCount
            };
        }

        private static bool IsOnCooldown(string endpoint, out float remainingSec)
        {
            if (EndpointCooldownUntil.TryGetValue(endpoint, out float until))
            {
                remainingSec = until - Time.realtimeSinceStartup;
                if (remainingSec > 0f) return true;
            }
            remainingSec = 0f;
            return false;
        }

        private static void MarkSuccess(string endpoint)
        {
            EndpointConsecutiveFailures[endpoint] = 0;
            EndpointCooldownUntil.Remove(endpoint);
        }

        private static void MarkFailure(string endpoint, OsmFailureReason reason, float retryAfterHeader)
        {
            int fails = EndpointConsecutiveFailures.TryGetValue(endpoint, out int prev) ? prev + 1 : 1;
            EndpointConsecutiveFailures[endpoint] = fails;

            float baseDelay;
            if (reason == OsmFailureReason.RateLimit) baseDelay = 6f;
            else if (reason == OsmFailureReason.Timeout) baseDelay = 5f;
            else if (reason == OsmFailureReason.HttpError) baseDelay = 4f;
            else baseDelay = 2f;

            float expDelay = Mathf.Min(90f, baseDelay * Mathf.Pow(2f, Mathf.Clamp(fails - 1, 0, 4)));
            float cooldown = Mathf.Max(expDelay, retryAfterHeader);
            EndpointCooldownUntil[endpoint] = Time.realtimeSinceStartup + cooldown;
        }

        private static string GetHost(string url)
        {
            try { return new Uri(url).Host; }
            catch { return url; }
        }

        private static async Task WaitHostRateLimitAsync(string host)
        {
            if (HostLastRequestTime.TryGetValue(host, out float last))
            {
                float elapsed = Time.realtimeSinceStartup - last;
                if (elapsed < MinIntervalPerHostSeconds)
                {
                    int waitMs = Mathf.CeilToInt((MinIntervalPerHostSeconds - elapsed) * 1000f);
                    await Task.Delay(waitMs);
                }
            }
            HostLastRequestTime[host] = Time.realtimeSinceStartup;
        }

        private async Task<OsmFetchResult> GetOfficialOsmMapJsonAsync(
            double south, double west, double north, double east,
            TileCoord coord, double originLat, double originLon)
        {
            string url = string.Format(
                CultureInfo.InvariantCulture,
                "https://api.openstreetmap.org/api/0.6/map.json?bbox={0:F6},{1:F6},{2:F6},{3:F6}",
                west, south, east, north);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            using (UnityWebRequest req = UnityWebRequest.Get(url))
            {
                req.SetRequestHeader("Accept", "application/json");
                req.SetRequestHeader("User-Agent", UserAgent);
                req.timeout = 18;

                var op = req.SendWebRequest();
                while (!op.isDone) await Task.Yield();
                sw.Stop();

                return HandleWebResponse(req, "api.openstreetmap.org/api/0.6/map.json", sw.ElapsedMilliseconds, coord, originLat, originLon, south, west, north, east);
            }
        }

        private async Task<OsmFetchResult> PostOverpassWithSaveAsync(
            string url, string query, TileCoord coord, double originLat, double originLon,
            double south, double west, double north, double east)
        {
            byte[] bodyRaw = Encoding.UTF8.GetBytes("data=" + UnityWebRequest.EscapeURL(query));
            var sw = System.Diagnostics.Stopwatch.StartNew();

            using (UnityWebRequest req = new UnityWebRequest(url, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(bodyRaw);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/x-www-form-urlencoded; charset=UTF-8");
                req.SetRequestHeader("Accept", "application/json");
                req.SetRequestHeader("User-Agent", UserAgent);
                req.timeout = 20;

                var op = req.SendWebRequest();
                while (!op.isDone) await Task.Yield();
                sw.Stop();

                return HandleWebResponse(req, url, sw.ElapsedMilliseconds, coord, originLat, originLon, south, west, north, east);
            }
        }

        private OsmFetchResult HandleWebResponse(
            UnityWebRequest req, string endpoint, long elapsedMs,
            TileCoord coord, double originLat, double originLon,
            double south, double west, double north, double east)
        {
            OsmFetchResult res = HandleWebResponseNoSave(req, endpoint, elapsedMs, coord, originLat, originLon, out string rawJson);
            if (res.Success && !string.IsNullOrEmpty(rawJson))
            {
                _cache.SaveOsmJsonByBbox(south, west, north, east, rawJson);
            }
            return res;
        }

        private static OsmFetchResult HandleWebResponseNoSave(
            UnityWebRequest req, string endpoint, long elapsedMs,
            TileCoord coord, double originLat, double originLon, out string rawJson)
        {
            rawJson = null;
            long code = req.responseCode;
            float retryAfter = ParseRetryAfterSeconds(req.GetResponseHeader("Retry-After"));

            if (req.result != UnityWebRequest.Result.Success)
            {
                string errText = req.error ?? "request failed";
                OsmFailureReason reason;
                if (code == 429)
                    reason = OsmFailureReason.RateLimit;
                else if (code == 504 || errText.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 || errText.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0)
                    reason = OsmFailureReason.Timeout;
                else if (code == 0 && (errText.IndexOf("resolve", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       errText.IndexOf("connect", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       errText.IndexOf("network", StringComparison.OrdinalIgnoreCase) >= 0))
                    reason = OsmFailureReason.NoInternet;
                else
                    reason = OsmFailureReason.HttpError;

                return new OsmFetchResult
                {
                    Success = false,
                    FailureReason = reason,
                    ErrorMessage = code > 0 ? $"HTTP {code}: {errText}" : errText,
                    Endpoint = endpoint,
                    HttpStatus = code,
                    ElapsedMs = elapsedMs,
                    RetryAfterSeconds = retryAfter > 0f ? retryAfter : (reason == OsmFailureReason.RateLimit ? 10f : 4f),
                    ByteCount = 0
                };
            }

            string text = req.downloadHandler != null ? req.downloadHandler.text : null;
            int bytes = !string.IsNullOrEmpty(text) ? Encoding.UTF8.GetByteCount(text) : 0;

            if (string.IsNullOrEmpty(text))
            {
                return new OsmFetchResult
                {
                    Success = false,
                    FailureReason = OsmFailureReason.EmptyData,
                    ErrorMessage = "Server returned empty body",
                    Endpoint = endpoint,
                    HttpStatus = code,
                    ElapsedMs = elapsedMs,
                    RetryAfterSeconds = 4f,
                    ByteCount = 0
                };
            }

            OsmFailureReason parseReason = TryParseOverpassJson(text, coord, originLat, originLon, out MapTileData parsed, out string parseErr);
            if (parseReason != OsmFailureReason.None)
            {
                return new OsmFetchResult
                {
                    Success = false,
                    FailureReason = parseReason,
                    ErrorMessage = parseErr,
                    Endpoint = endpoint,
                    HttpStatus = code,
                    ElapsedMs = elapsedMs,
                    RetryAfterSeconds = parseReason == OsmFailureReason.RateLimit ? 10f : 4f,
                    ByteCount = bytes
                };
            }

            if (parsed.Roads.Count == 0 && parsed.Buildings.Count == 0)
            {
                return new OsmFetchResult
                {
                    Success = false,
                    FailureReason = OsmFailureReason.EmptyData,
                    ErrorMessage = "No roads or buildings in tile response",
                    Endpoint = endpoint,
                    HttpStatus = code,
                    ElapsedMs = elapsedMs,
                    RetryAfterSeconds = 8f,
                    ByteCount = bytes
                };
            }

            rawJson = text;
            return new OsmFetchResult
            {
                Success = true,
                Data = parsed,
                FromCache = false,
                FailureReason = OsmFailureReason.None,
                Endpoint = endpoint,
                HttpStatus = code,
                ElapsedMs = elapsedMs,
                ByteCount = bytes
            };
        }

        private static float ParseRetryAfterSeconds(string headerVal)
        {
            if (string.IsNullOrEmpty(headerVal)) return 0f;
            if (float.TryParse(headerVal.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float secs))
                return Mathf.Clamp(secs, 2f, 120f);
            if (DateTimeOffset.TryParse(headerVal.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset dt))
            {
                float diff = (float)(dt - DateTimeOffset.UtcNow).TotalSeconds;
                return Mathf.Clamp(diff, 2f, 120f);
            }
            return 0f;
        }

        private static string BuildOverpassQuery(double south, double west, double north, double east)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "[out:json][timeout:18];(" +
                "way[\"highway\"~\"motorway|motorway_link|trunk|trunk_link|primary|primary_link|secondary|secondary_link|tertiary|tertiary_link|residential|unclassified|living_street|service|road\"]({0:F6},{1:F6},{2:F6},{3:F6});" +
                "way[\"building\"]({0:F6},{1:F6},{2:F6},{3:F6});" +
                "way[\"natural\"=\"water\"]({0:F6},{1:F6},{2:F6},{3:F6});" +
                "way[\"waterway\"=\"riverbank\"]({0:F6},{1:F6},{2:F6},{3:F6});" +
                "way[\"leisure\"=\"park\"]({0:F6},{1:F6},{2:F6},{3:F6});" +
                "way[\"landuse\"~\"grass|forest|meadow|recreation_ground\"]({0:F6},{1:F6},{2:F6},{3:F6});" +
                "node[\"highway\"=\"traffic_signals\"]({0:F6},{1:F6},{2:F6},{3:F6});" +
                ");out body;>;out skel qt;",
                south, west, north, east);
        }

        public static OsmFailureReason TryParseOverpassJson(
            string json, TileCoord coord, double originLat, double originLon,
            out MapTileData tile, out string error)
        {
            tile = null;
            error = string.Empty;
            if (string.IsNullOrEmpty(json))
            {
                error = "Empty JSON string";
                return OsmFailureReason.EmptyData;
            }
            if (json[0] == '\uFEFF') json = json.Substring(1);
            json = json.TrimStart();

            if (json.Length == 0)
            {
                error = "Whitespace-only response";
                return OsmFailureReason.EmptyData;
            }

            if (json[0] != '{')
            {
                string lower = json.Length > 200 ? json.Substring(0, 200).ToLowerInvariant() : json.ToLowerInvariant();
                if (lower.Contains("too many requests") || lower.Contains("rate limit"))
                {
                    error = "Overpass text rate-limit error";
                    return OsmFailureReason.RateLimit;
                }
                if (lower.Contains("timeout") || lower.Contains("runtime error"))
                {
                    error = "Overpass server timeout message";
                    return OsmFailureReason.Timeout;
                }
                error = "Non-JSON response (HTML/XML)";
                return OsmFailureReason.ParseError;
            }

            try
            {
                var root = SimpleJson.DeserializeObject(json);
                if (root == null)
                {
                    error = "JSON root deserialized to null";
                    return OsmFailureReason.ParseError;
                }
                if (root.TryGetValue("remark", out object remarkObj) && remarkObj is string remark && !string.IsNullOrEmpty(remark))
                {
                    if (remark.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        error = "Overpass remark timeout: " + remark;
                        return OsmFailureReason.Timeout;
                    }
                    if (remark.IndexOf("out of memory", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        error = "Overpass remark memory limit: " + remark;
                        return OsmFailureReason.HttpError;
                    }
                }
                if (!root.TryGetValue("elements", out object elementsObj) || !(elementsObj is List<object> elements))
                {
                    error = "Missing 'elements' array in JSON";
                    return OsmFailureReason.ParseError;
                }
                if (elements.Count == 0)
                {
                    error = "JSON 'elements' array is empty";
                    return OsmFailureReason.EmptyData;
                }

                tile = ParseElementsList(elements, coord, originLat, originLon);
                return OsmFailureReason.None;
            }
            catch (Exception ex)
            {
                error = "JSON parse exception: " + ex.Message;
                return OsmFailureReason.ParseError;
            }
        }

        public static MapTileData ParseOverpassJson(string json, TileCoord coord, double originLat, double originLon)
        {
            TryParseOverpassJson(json, coord, originLat, originLon, out MapTileData tile, out _);
            return tile;
        }

        private static MapTileData ParseElementsList(List<object> elements, TileCoord coord, double originLat, double originLon)
        {
            var nodes = new Dictionary<long, (double lat, double lon, bool isSignal)>();
            var ways = new List<Dictionary<string, object>>();

            for (int i = 0; i < elements.Count; i++)
            {
                if (!(elements[i] is Dictionary<string, object> el)) continue;
                string type = el.TryGetValue("type", out object tObj) ? tObj as string : null;

                if (type == "node")
                {
                    if (!el.TryGetValue("id", out object idObj) ||
                        !el.TryGetValue("lat", out object latObj) ||
                        !el.TryGetValue("lon", out object lonObj))
                        continue;

                    long id = SimpleJson.AsLong(idObj);
                    double lat = SimpleJson.AsDouble(latObj);
                    double lon = SimpleJson.AsDouble(lonObj);
                    bool isSignal = false;
                    if (el.TryGetValue("tags", out object tagsObj) && tagsObj is Dictionary<string, object> tags)
                    {
                        if (tags.TryGetValue("highway", out object hw) && (hw as string) == "traffic_signals")
                            isSignal = true;
                    }
                    nodes[id] = (lat, lon, isSignal);
                }
                else if (type == "way")
                {
                    ways.Add(el);
                }
            }

            var tile = new MapTileData { Coord = coord };

            foreach (var kvp in nodes)
            {
                if (kvp.Value.isSignal)
                {
                    tile.TrafficSignals.Add(new OsmTrafficSignal
                    {
                        NodeId = kvp.Key,
                        WorldPos = GeoUtils.LatLonToWorld(kvp.Value.lat, kvp.Value.lon, originLat, originLon)
                    });
                }
            }

            for (int i = 0; i < ways.Count; i++)
            {
                var way = ways[i];
                if (!way.TryGetValue("tags", out object tagsObj) || !(tagsObj is Dictionary<string, object> tags))
                    continue;
                if (!way.TryGetValue("nodes", out object wayNodesObj) || !(wayNodesObj is List<object> wayNodeIds))
                    continue;

                long wayId = way.TryGetValue("id", out object idObj) ? SimpleJson.AsLong(idObj) : i;

                var worldPoints = new List<Vector3>(wayNodeIds.Count);
                var nodeIdList = new List<long>(wayNodeIds.Count);

                for (int n = 0; n < wayNodeIds.Count; n++)
                {
                    long nid = SimpleJson.AsLong(wayNodeIds[n]);
                    if (nodes.TryGetValue(nid, out var nd))
                    {
                        worldPoints.Add(GeoUtils.LatLonToWorld(nd.lat, nd.lon, originLat, originLon));
                        nodeIdList.Add(nid);
                    }
                }

                if (worldPoints.Count < 2) continue;

                if (tags.TryGetValue("highway", out object highwayObj) && highwayObj is string hwType)
                {
                    if (IsDrivableHighway(hwType))
                        tile.Roads.Add(BuildRoad(wayId, hwType, tags, worldPoints, nodeIdList));
                }
                else if (tags.ContainsKey("building") && worldPoints.Count >= 3)
                {
                    tile.Buildings.Add(BuildBuilding(wayId, tags, worldPoints));
                }
                else if (IsWaterTag(tags) && worldPoints.Count >= 3)
                {
                    tile.Areas.Add(BuildArea(wayId, true, worldPoints));
                }
                else if (IsParkTag(tags) && worldPoints.Count >= 3)
                {
                    tile.Areas.Add(BuildArea(wayId, false, worldPoints));
                }
            }

            return tile;
        }

        private static bool IsDrivableHighway(string hw)
        {
            switch (hw)
            {
                case "motorway":
                case "motorway_link":
                case "trunk":
                case "trunk_link":
                case "primary":
                case "primary_link":
                case "secondary":
                case "secondary_link":
                case "tertiary":
                case "tertiary_link":
                case "residential":
                case "unclassified":
                case "living_street":
                case "service":
                case "road":
                    return true;
                default:
                    return false;
            }
        }

        private static OsmRoad BuildRoad(long wayId, string hwType, Dictionary<string, object> tags, List<Vector3> pts, List<long> nodeIds)
        {
            bool isRoundabout = false;
            if (tags.TryGetValue("junction", out object juncObj) && juncObj != null)
            {
                string jStr = juncObj.ToString().Trim().ToLowerInvariant();
                isRoundabout = jStr == "roundabout" || jStr == "circular";
            }

            int lanes = 2;
            if (tags.TryGetValue("lanes", out object lanesObj) && int.TryParse(lanesObj?.ToString().Trim(), out int parsedLanes))
                lanes = Mathf.Clamp(parsedLanes, 1, 8);
            else if (hwType.StartsWith("motorway") || hwType.StartsWith("trunk"))
                lanes = 4;
            else if (isRoundabout)
                lanes = 2;
            else if (hwType == "service" || hwType == "living_street")
                lanes = 1;

            bool oneway = isRoundabout;
            if (tags.TryGetValue("oneway", out object owObj) && owObj != null)
            {
                string ow = owObj.ToString().Trim().ToLowerInvariant();
                if (ow == "-1" || ow == "reverse")
                {
                    pts = new List<Vector3>(pts);
                    nodeIds = new List<long>(nodeIds);
                    pts.Reverse();
                    nodeIds.Reverse();
                    oneway = true;
                }
                else if (ow == "yes" || ow == "true" || ow == "1")
                {
                    oneway = true;
                }
                else if (ow == "no" || ow == "false" || ow == "0")
                {
                    oneway = false;
                }
            }

            bool isBridge = false;
            if (tags.TryGetValue("bridge", out object brObj) && brObj != null)
            {
                string bs = brObj.ToString().Trim().ToLowerInvariant();
                isBridge = bs != "no" && bs != "false" && bs != "0" && bs.Length > 0;
            }

            int layer = 0;
            if (tags.TryGetValue("layer", out object lyObj) && lyObj != null &&
                int.TryParse(lyObj.ToString().Trim(), out int parsedLayer))
            {
                layer = Mathf.Clamp(parsedLayer, -2, 3);
            }
            if (isBridge && layer <= 0) layer = 1;

            bool hasExplicitWidth = false;
            float width = Mathf.Max(6.5f, lanes * 3.5f);
            if (tags.TryGetValue("width", out object wObj) && wObj != null)
            {
                if (TryParseWidthMeters(wObj.ToString(), out float parsedWidth))
                {
                    width = Mathf.Clamp(parsedWidth, 3.8f, 36f);
                    hasExplicitWidth = true;
                }
            }

            float speedLimit = ParseSpeedLimit(tags, hwType);
            string name = tags.TryGetValue("name", out object nObj) ? nObj as string : hwType;

            return new OsmRoad
            {
                WayId = wayId,
                Name = name ?? hwType,
                HighwayType = hwType,
                Lanes = lanes,
                IsOneWay = oneway,
                IsRoundabout = isRoundabout,
                IsBridge = isBridge,
                Layer = layer,
                WidthMeters = width,
                HasExplicitWidth = hasExplicitWidth,
                SpeedLimitKmh = speedLimit,
                Points = pts,
                NodeIds = nodeIds
            };
        }

        private static bool TryParseWidthMeters(string raw, out float meters)
        {
            meters = 0f;
            if (string.IsNullOrEmpty(raw)) return false;
            Match m = Regex.Match(raw, @"[\d]+(\.[\d]+)?");
            if (!m.Success) return false;
            if (!float.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
                return false;

            string lower = raw.ToLowerInvariant();
            if (lower.Contains("ft") || lower.Contains("'"))
                val *= 0.3048f;
            meters = val;
            return true;
        }

        private static float ParseSpeedLimit(Dictionary<string, object> tags, string hwType)
        {
            if (tags.TryGetValue("maxspeed", out object msObj) && msObj != null)
            {
                string raw = msObj.ToString();
                Match m = DigitsRegex.Match(raw);
                if (m.Success && float.TryParse(m.Value, out float parsed))
                {
                    if (raw.IndexOf("mph", StringComparison.OrdinalIgnoreCase) >= 0)
                        parsed *= 1.60934f;
                    return Mathf.Clamp(parsed, 15f, 120f);
                }
            }

            switch (hwType)
            {
                case "motorway": return 80f;
                case "trunk": return 70f;
                case "primary": return 60f;
                case "secondary": return 50f;
                case "tertiary": return 40f;
                case "residential": return 30f;
                case "living_street":
                case "service": return 20f;
                default: return 40f;
            }
        }

        private static OsmBuilding BuildBuilding(long wayId, Dictionary<string, object> tags, List<Vector3> pts)
        {
            float height = 10f;
            if (tags.TryGetValue("height", out object hObj) && hObj != null)
            {
                Match m = Regex.Match(hObj.ToString(), @"[\d\.]+");
                if (m.Success && float.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedH))
                    height = Mathf.Clamp(parsedH, 3.5f, 180f);
            }
            else if (tags.TryGetValue("building:levels", out object lvlObj) && lvlObj != null)
            {
                if (float.TryParse(lvlObj.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float levels))
                    height = Mathf.Clamp(levels * 3.2f, 3.5f, 180f);
            }
            else
            {
                height = 7.5f + (Math.Abs(wayId) % 6) * 3.4f;
            }

            return new OsmBuilding
            {
                WayId = wayId,
                HeightMeters = height,
                ColorVariant = (int)(Math.Abs(wayId) % 4),
                FootprintXZ = ExtractClosedFootprintXZ(pts)
            };
        }

        private static OsmPolygonArea BuildArea(long wayId, bool isWater, List<Vector3> pts)
        {
            return new OsmPolygonArea
            {
                WayId = wayId,
                IsWater = isWater,
                FootprintXZ = ExtractClosedFootprintXZ(pts)
            };
        }

        private static List<Vector2> ExtractClosedFootprintXZ(List<Vector3> pts)
        {
            var list = new List<Vector2>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 p = new Vector2(pts[i].x, pts[i].z);
                if (list.Count == 0 || Vector2.SqrMagnitude(list[list.Count - 1] - p) > 0.04f)
                    list.Add(p);
            }
            if (list.Count > 2 && Vector2.SqrMagnitude(list[0] - list[list.Count - 1]) < 0.25f)
                list.RemoveAt(list.Count - 1);
            return list;
        }

        private static bool IsWaterTag(Dictionary<string, object> tags)
        {
            if (tags.TryGetValue("natural", out object nat) && (nat as string) == "water") return true;
            if (tags.TryGetValue("waterway", out object ww) && (ww as string) == "riverbank") return true;
            return tags.ContainsKey("water");
        }

        private static bool IsParkTag(Dictionary<string, object> tags)
        {
            if (tags.TryGetValue("leisure", out object leis) && (leis as string) == "park") return true;
            if (tags.TryGetValue("landuse", out object lu))
            {
                string s = lu as string;
                return s == "grass" || s == "forest" || s == "meadow" || s == "recreation_ground";
            }
            return false;
        }

        /// <summary>Kept ONLY for explicit offline test fixtures (never called automatically on failure).</summary>
        public static MapTileData GenerateFallbackTile(TileCoord coord, float tileSizeMeters)
        {
            var tile = new MapTileData
            {
                Coord = coord,
                IsFallbackSynthetic = true
            };

            float half = tileSizeMeters * 0.5f;
            float cx = coord.x * tileSizeMeters;
            float cz = coord.z * tileSizeMeters;
            float step = tileSizeMeters / 3f;
            long idCounter = ((long)coord.x * 100000L) + coord.z * 1000L;

            for (int i = -1; i <= 1; i++)
            {
                float offset = i * step;
                float roadWidth = i == 0 ? 11f : 8f;
                string hw = i == 0 ? "primary" : "secondary";
                float speed = i == 0 ? 60f : 40f;

                long vBase = Math.Abs(idCounter) * 100 + (i + 2) * 10;
                tile.Roads.Add(new OsmRoad
                {
                    WayId = vBase, Name = $"Avenue {coord.x}_{i}", HighwayType = hw,
                    WidthMeters = roadWidth, SpeedLimitKmh = speed, Lanes = 2,
                    Points = new List<Vector3> { new Vector3(cx + offset, 0f, cz - half), new Vector3(cx + offset, 0f, cz), new Vector3(cx + offset, 0f, cz + half) },
                    NodeIds = new List<long> { vBase + 1, vBase + 2, vBase + 3 }
                });

                long hBase = Math.Abs(idCounter) * 100 + (i + 6) * 10;
                tile.Roads.Add(new OsmRoad
                {
                    WayId = hBase, Name = $"Street {coord.z}_{i}", HighwayType = hw,
                    WidthMeters = roadWidth, SpeedLimitKmh = speed, Lanes = 2,
                    Points = new List<Vector3> { new Vector3(cx - half, 0f, cz + offset), new Vector3(cx, 0f, cz + offset), new Vector3(cx + half, 0f, cz + offset) },
                    NodeIds = new List<long> { hBase + 1, hBase + 2, hBase + 3 }
                });
            }
            return tile;
        }
    }
}
