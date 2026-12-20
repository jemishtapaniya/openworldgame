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
    /// <summary>
    /// Downloads and parses OpenStreetMap features (roads, buildings, water, parks, traffic signals)
    /// for a 500m map tile via Overpass API, with strict 1-at-a-time request serialization,
    /// multiple mirror fallback, disk JSON caching, and offline synthetic fallback.
    /// </summary>
    public class OsmOverpassClient
    {
        private static readonly string[] OverpassEndpoints =
        {
            "https://overpass-api.de/api/interpreter",
            "https://overpass.private.coffee/api/interpreter",
            "https://maps.mail.ru/osm/tools/overpass/api/interpreter",
            "https://overpass.kumi.systems/api/interpreter"
        };

        private static readonly Regex DigitsRegex = new Regex(@"\d+", RegexOptions.Compiled);
        private static readonly SemaphoreSlim RequestGate = new SemaphoreSlim(1, 1);

        private readonly MapCacheStorage _cache;
        private float _lastNetworkRequestTime = -10f;
        private const float MinRequestIntervalSeconds = 0.85f;

        public string LastErrorMessage { get; private set; } = string.Empty;

        public OsmOverpassClient(MapCacheStorage cache)
        {
            _cache = cache;
        }

        public async Task<MapTileData> FetchTileAsync(
            TileCoord coord,
            float tileSizeMeters,
            double originLat,
            double originLon,
            bool allowNetwork = true)
        {
            // 1. Check disk cache first (only accept valid non-empty JSON)
            if (_cache.TryLoadOsmJson(originLat, originLon, coord, out string cachedJson))
            {
                MapTileData parsed = ParseOverpassJson(cachedJson, coord, originLat, originLon);
                if (parsed != null && (parsed.Roads.Count > 0 || parsed.Buildings.Count > 0))
                    return parsed;
            }

            // 2. Query Overpass API (strictly serialized so 9 tiles never cause HTTP 429)
            if (allowNetwork)
            {
                await RequestGate.WaitAsync();
                try
                {
                    // Re-check cache in case it finished while queued
                    if (_cache.TryLoadOsmJson(originLat, originLon, coord, out string lateCached))
                    {
                        MapTileData lateParsed = ParseOverpassJson(lateCached, coord, originLat, originLon);
                        if (lateParsed != null && (lateParsed.Roads.Count > 0 || lateParsed.Buildings.Count > 0))
                            return lateParsed;
                    }

                    Vector3 swWorld = new Vector3((coord.x - 0.52f) * tileSizeMeters, 0f, (coord.z - 0.52f) * tileSizeMeters);
                    Vector3 neWorld = new Vector3((coord.x + 0.52f) * tileSizeMeters, 0f, (coord.z + 0.52f) * tileSizeMeters);
                    (double south, double west) = GeoUtils.WorldToLatLon(swWorld, originLat, originLon);
                    (double north, double east) = GeoUtils.WorldToLatLon(neWorld, originLat, originLon);

                    string query = BuildOverpassQuery(south, west, north, east);

                    for (int attempt = 0; attempt < OverpassEndpoints.Length; attempt++)
                    {
                        await WaitRateLimitAsync();
                        var (responseJson, err) = await PostOverpassAsync(OverpassEndpoints[attempt], query);
                        if (!string.IsNullOrEmpty(responseJson))
                        {
                            MapTileData parsed = ParseOverpassJson(responseJson, coord, originLat, originLon);
                            if (parsed != null)
                            {
                                _cache.SaveOsmJson(originLat, originLon, coord, responseJson);
                                LastErrorMessage = string.Empty;
                                return parsed;
                            }
                            LastErrorMessage = "Parse err";
                        }
                        else
                        {
                            LastErrorMessage = err;
                        }
                    }
                }
                finally
                {
                    RequestGate.Release();
                }
            }

            // 3. Offline / Rate-limit fallback: deterministic city grid so driving is never blocked
            Debug.LogWarning($"[OsmOverpassClient] Using procedural fallback tile for {coord} ({LastErrorMessage}).");
            return GenerateFallbackTile(coord, tileSizeMeters);
        }

        private async Task WaitRateLimitAsync()
        {
            float elapsed = Time.realtimeSinceStartup - _lastNetworkRequestTime;
            if (elapsed < MinRequestIntervalSeconds)
            {
                int waitMs = Mathf.CeilToInt((MinRequestIntervalSeconds - elapsed) * 1000f);
                await Task.Delay(waitMs);
            }
            _lastNetworkRequestTime = Time.realtimeSinceStartup;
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

        private static async Task<(string json, string error)> PostOverpassAsync(string url, string query)
        {
            byte[] bodyRaw = Encoding.UTF8.GetBytes("data=" + UnityWebRequest.EscapeURL(query));

            using (UnityWebRequest req = new UnityWebRequest(url, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(bodyRaw);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/x-www-form-urlencoded; charset=UTF-8");
                req.SetRequestHeader("User-Agent", "CityBusOpenWorldUnity/1.0 (Android)");
                req.timeout = 20;

                var op = req.SendWebRequest();
                while (!op.isDone)
                {
                    await Task.Yield();
                }

                if (req.result == UnityWebRequest.Result.Success)
                {
                    string text = req.downloadHandler.text;
                    if (!string.IsNullOrEmpty(text) && text.Contains("\"elements\""))
                        return (text, string.Empty);
                    return (null, "Bad JSON");
                }

                string err = req.responseCode > 0 ? $"HTTP {req.responseCode}" : req.error;
                Debug.LogWarning($"[OsmOverpassClient] Overpass request failed ({url}): {err}");
                return (null, err);
            }
        }

        public static MapTileData ParseOverpassJson(string json, TileCoord coord, double originLat, double originLon)
        {
            var root = SimpleJson.DeserializeObject(json);
            if (root == null || !root.TryGetValue("elements", out object elementsObj)) return null;
            if (!(elementsObj is List<object> elements)) return null;

            var nodes = new Dictionary<long, (double lat, double lon, bool isSignal)>();
            var ways = new List<Dictionary<string, object>>();

            for (int i = 0; i < elements.Count; i++)
            {
                if (!(elements[i] is Dictionary<string, object> el)) continue;
                string type = el.TryGetValue("type", out object tObj) ? tObj as string : null;

                if (type == "node")
                {
                    long id = SimpleJson.AsLong(el["id"]);
                    double lat = SimpleJson.AsDouble(el["lat"]);
                    double lon = SimpleJson.AsDouble(el["lon"]);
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
                    {
                        tile.Roads.Add(BuildRoad(wayId, hwType, tags, worldPoints, nodeIdList));
                    }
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
            int lanes = 2;
            if (tags.TryGetValue("lanes", out object lanesObj) && int.TryParse(lanesObj?.ToString(), out int parsedLanes))
                lanes = Mathf.Clamp(parsedLanes, 1, 6);
            else if (hwType.StartsWith("motorway") || hwType.StartsWith("trunk"))
                lanes = 4;
            else if (hwType == "service" || hwType == "living_street")
                lanes = 1;

            bool oneway = tags.TryGetValue("oneway", out object owObj) &&
                          (string.Equals(owObj?.ToString(), "yes", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(owObj?.ToString(), "true", StringComparison.OrdinalIgnoreCase));

            float width = Mathf.Max(5.5f, lanes * 3.5f);
            float speedLimit = ParseSpeedLimit(tags, hwType);
            string name = tags.TryGetValue("name", out object nObj) ? nObj as string : hwType;

            return new OsmRoad
            {
                WayId = wayId,
                Name = name ?? hwType,
                HighwayType = hwType,
                Lanes = lanes,
                IsOneWay = oneway,
                WidthMeters = width,
                SpeedLimitKmh = speedLimit,
                Points = pts,
                NodeIds = nodeIds
            };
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
                // Deterministic variation based on wayId
                height = 7f + (Math.Abs(wayId) % 5) * 3.2f;
            }

            var footprint = ExtractClosedFootprintXZ(pts);
            return new OsmBuilding
            {
                WayId = wayId,
                HeightMeters = height,
                ColorVariant = (int)(Math.Abs(wayId) % 4),
                FootprintXZ = footprint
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
                {
                    list.Add(p);
                }
            }
            if (list.Count > 2 && Vector2.SqrMagnitude(list[0] - list[list.Count - 1]) < 0.25f)
            {
                list.RemoveAt(list.Count - 1);
            }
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

        /// <summary>
        /// Deterministic fallback city block generator used only when network/Overpass is unreachable.
        /// Ensures roads always connect across neighboring 500m tiles.
        /// </summary>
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
            float step = tileSizeMeters / 3f; // 3x3 avenues per 500m tile

            long idCounter = ((long)coord.x * 100000L) + coord.z * 1000L;

            // North-South and East-West grid roads aligned at tile boundaries
            for (int i = -1; i <= 1; i++)
            {
                float offset = i * step;
                float roadWidth = i == 0 ? 11f : 8f;
                string hw = i == 0 ? "primary" : "secondary";
                float speed = i == 0 ? 60f : 40f;

                // Vertical road
                long vBase = Math.Abs(idCounter) * 100 + (i + 2) * 10;
                tile.Roads.Add(new OsmRoad
                {
                    WayId = vBase,
                    Name = $"Avenue {coord.x}_{i}",
                    HighwayType = hw,
                    WidthMeters = roadWidth,
                    SpeedLimitKmh = speed,
                    Lanes = 2,
                    Points = new List<Vector3>
                    {
                        new Vector3(cx + offset, 0f, cz - half),
                        new Vector3(cx + offset, 0f, cz),
                        new Vector3(cx + offset, 0f, cz + half)
                    },
                    NodeIds = new List<long> { vBase + 1, vBase + 2, vBase + 3 }
                });

                // Horizontal road
                long hBase = Math.Abs(idCounter) * 100 + (i + 6) * 10;
                tile.Roads.Add(new OsmRoad
                {
                    WayId = hBase,
                    Name = $"Street {coord.z}_{i}",
                    HighwayType = hw,
                    WidthMeters = roadWidth,
                    SpeedLimitKmh = speed,
                    Lanes = 2,
                    Points = new List<Vector3>
                    {
                        new Vector3(cx - half, 0f, cz + offset),
                        new Vector3(cx, 0f, cz + offset),
                        new Vector3(cx + half, 0f, cz + offset)
                    },
                    NodeIds = new List<long> { hBase + 1, hBase + 2, hBase + 3 }
                });
            }

            tile.TrafficSignals.Add(new OsmTrafficSignal
            {
                NodeId = Math.Abs(idCounter) * 100 + 999,
                WorldPos = new Vector3(cx, 0f, cz)
            });

            // City blocks (buildings + a park)
            System.Random rng = new System.Random(coord.GetHashCode() ^ 0x5F3759DF);
            for (int bx = -1; bx <= 1; bx++)
            {
                for (int bz = -1; bz <= 1; bz++)
                {
                    float blockCenterX = cx + (bx + 0.5f) * step * 0.65f;
                    float blockCenterZ = cz + (bz + 0.5f) * step * 0.65f;
                    if (Mathf.Abs(blockCenterX - cx) < 18f || Mathf.Abs(blockCenterZ - cz) < 18f)
                        continue;

                    if (bx == 0 && bz == 0)
                    {
                        tile.Areas.Add(new OsmPolygonArea
                        {
                            WayId = idCounter + 500,
                            IsWater = false,
                            FootprintXZ = MakeRect(blockCenterX, blockCenterZ, 45f, 45f)
                        });
                        continue;
                    }

                    float w = 22f + (float)rng.NextDouble() * 18f;
                    float d = 22f + (float)rng.NextDouble() * 18f;
                    float h = 10f + (float)rng.NextDouble() * 26f;

                    tile.Buildings.Add(new OsmBuilding
                    {
                        WayId = idCounter + bx * 10 + bz,
                        HeightMeters = h,
                        ColorVariant = rng.Next(0, 4),
                        FootprintXZ = MakeRect(blockCenterX, blockCenterZ, w, d)
                    });
                }
            }

            return tile;
        }

        private static List<Vector2> MakeRect(float cx, float cz, float w, float d)
        {
            float hw = w * 0.5f;
            float hd = d * 0.5f;
            return new List<Vector2>
            {
                new Vector2(cx - hw, cz - hd),
                new Vector2(cx + hw, cz - hd),
                new Vector2(cx + hw, cz + hd),
                new Vector2(cx - hw, cz + hd)
            };
        }
    }
}
