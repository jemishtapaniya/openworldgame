using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using BusGame.Utils;
using UnityEngine;
using UnityEngine.Networking;

namespace BusGame.Map
{
    /// <summary>
    /// Fetches terrain elevations using free Open-Elevation / Open-Meteo SRTM APIs,
    /// caches 11x11 grids per 500m tile, and provides smooth bilinear terrain height sampling.
    /// </summary>
    public class ElevationService
    {
        private const string OpenElevationUrl = "https://api.open-elevation.com/api/v1/lookup";
        private const string OpenMeteoElevationUrl = "https://api.open-meteo.com/v1/elevation";
        private const int GridResolution = 11;

        private readonly MapCacheStorage _cache;
        private readonly Dictionary<TileCoord, ElevationGridData> _loadedGrids = new Dictionary<TileCoord, ElevationGridData>();
        private float _originElevationMeters;
        private bool _hasOriginElevation;

        public ElevationService(MapCacheStorage cache)
        {
            _cache = cache;
        }

        public void ResetOriginElevation()
        {
            _loadedGrids.Clear();
            _originElevationMeters = 0f;
            _hasOriginElevation = false;
        }

        public async Task<ElevationGridData> FetchTileElevationAsync(
            TileCoord coord,
            float tileSizeMeters,
            double originLat,
            double originLon,
            bool allowNetwork = true)
        {
            if (_loadedGrids.TryGetValue(coord, out ElevationGridData existing))
                return existing;

            if (_cache.TryLoadElevation(originLat, originLon, coord, out ElevationGridData cached))
            {
                _loadedGrids[coord] = cached;
                return cached;
            }

            int total = GridResolution * GridResolution;
            float[] rawElevations = null;

            if (allowNetwork)
            {
                var coords = new List<(double lat, double lon)>(total);
                float minX = (coord.x - 0.5f) * tileSizeMeters;
                float minZ = (coord.z - 0.5f) * tileSizeMeters;
                float step = tileSizeMeters / (GridResolution - 1);

                for (int gz = 0; gz < GridResolution; gz++)
                {
                    for (int gx = 0; gx < GridResolution; gx++)
                    {
                        Vector3 worldPt = new Vector3(minX + gx * step, 0f, minZ + gz * step);
                        coords.Add(GeoUtils.WorldToLatLon(worldPt, originLat, originLon));
                    }
                }

                // Try Open-Meteo batch SRTM first (fast, high uptime) then Open-Elevation
                rawElevations = await QueryOpenMeteoAsync(coords);
                if (rawElevations == null)
                {
                    rawElevations = await QueryOpenElevationAsync(coords);
                }
            }

            if (rawElevations == null || rawElevations.Length != total)
            {
                rawElevations = new float[total]; // Flat fallback (0m relative)
            }
            else
            {
                if (!_hasOriginElevation)
                {
                    _originElevationMeters = rawElevations[total / 2];
                    _hasOriginElevation = true;
                }
                for (int i = 0; i < total; i++)
                {
                    // Clamp city elevation gently to eliminate sudden hills/cliffs across tile borders
                    rawElevations[i] = Mathf.Clamp(rawElevations[i] - _originElevationMeters, -8f, 8f);
                }
                // Apply a 2-pass 3x3 smoothing filter so city roads remain smooth and continuous
                for (int pass = 0; pass < 2; pass++)
                {
                    float[] smoothed = new float[total];
                    for (int gz = 0; gz < GridResolution; gz++)
                    {
                        for (int gx = 0; gx < GridResolution; gx++)
                        {
                            float sum = 0f;
                            int cnt = 0;
                            for (int dz = -1; dz <= 1; dz++)
                            {
                                for (int dx = -1; dx <= 1; dx++)
                                {
                                    int nx = gx + dx;
                                    int nz = gz + dz;
                                    if (nx >= 0 && nx < GridResolution && nz >= 0 && nz < GridResolution)
                                    {
                                        sum += rawElevations[nz * GridResolution + nx];
                                        cnt++;
                                    }
                                }
                            }
                            smoothed[gz * GridResolution + gx] = sum / Mathf.Max(1, cnt);
                        }
                    }
                    rawElevations = smoothed;
                }
            }

            var grid = new ElevationGridData
            {
                gridSize = GridResolution,
                heightsMeters = rawElevations
            };

            _loadedGrids[coord] = grid;
            _cache.SaveElevation(originLat, originLon, coord, grid);
            return grid;
        }

        public float SampleHeight(float worldX, float worldZ, float tileSizeMeters)
        {
            int tx = Mathf.RoundToInt(worldX / tileSizeMeters);
            int tz = Mathf.RoundToInt(worldZ / tileSizeMeters);
            TileCoord coord = new TileCoord(tx, tz);

            if (!_loadedGrids.TryGetValue(coord, out ElevationGridData grid) || grid.heightsMeters == null)
                return 0f;

            float minX = (tx - 0.5f) * tileSizeMeters;
            float minZ = (tz - 0.5f) * tileSizeMeters;
            float u = Mathf.Clamp01((worldX - minX) / tileSizeMeters) * (grid.gridSize - 1);
            float v = Mathf.Clamp01((worldZ - minZ) / tileSizeMeters) * (grid.gridSize - 1);

            int x0 = Mathf.FloorToInt(u);
            int z0 = Mathf.FloorToInt(v);
            int x1 = Mathf.Min(x0 + 1, grid.gridSize - 1);
            int z1 = Mathf.Min(z0 + 1, grid.gridSize - 1);

            float fx = u - x0;
            float fz = v - z0;

            float h00 = grid.heightsMeters[z0 * grid.gridSize + x0];
            float h10 = grid.heightsMeters[z0 * grid.gridSize + x1];
            float h01 = grid.heightsMeters[z1 * grid.gridSize + x0];
            float h11 = grid.heightsMeters[z1 * grid.gridSize + x1];

            float h0 = Mathf.Lerp(h00, h10, fx);
            float h1 = Mathf.Lerp(h01, h11, fx);
            return Mathf.Lerp(h0, h1, fz);
        }

        private static async Task<float[]> QueryOpenMeteoAsync(List<(double lat, double lon)> points)
        {
            // Open-Meteo supports ~100 coords per GET; split into 2 batches if needed
            float[] result = new float[points.Count];
            const int batchSize = 80;

            for (int offset = 0; offset < points.Count; offset += batchSize)
            {
                int count = Mathf.Min(batchSize, points.Count - offset);
                var lats = new StringBuilder();
                var lons = new StringBuilder();
                for (int i = 0; i < count; i++)
                {
                    if (i > 0) { lats.Append(','); lons.Append(','); }
                    lats.Append(points[offset + i].lat.ToString("F5", CultureInfo.InvariantCulture));
                    lons.Append(points[offset + i].lon.ToString("F5", CultureInfo.InvariantCulture));
                }

                string url = $"{OpenMeteoElevationUrl}?latitude={lats}&longitude={lons}";
                using (UnityWebRequest req = UnityWebRequest.Get(url))
                {
                    req.timeout = 10;
                    var op = req.SendWebRequest();
                    while (!op.isDone) await Task.Yield();

                    if (req.result != UnityWebRequest.Result.Success)
                        return null;

                    var dict = SimpleJson.DeserializeObject(req.downloadHandler.text);
                    if (dict == null || !dict.TryGetValue("elevation", out object elevObj) || !(elevObj is List<object> list))
                        return null;

                    for (int i = 0; i < count && i < list.Count; i++)
                    {
                        result[offset + i] = (float)SimpleJson.AsDouble(list[i]);
                    }
                }
            }
            return result;
        }

        private static async Task<float[]> QueryOpenElevationAsync(List<(double lat, double lon)> points)
        {
            var sb = new StringBuilder("{\"locations\":[");
            for (int i = 0; i < points.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{{\"latitude\":{0:F5},\"longitude\":{1:F5}}}",
                    points[i].lat, points[i].lon);
            }
            sb.Append("]}");

            byte[] body = Encoding.UTF8.GetBytes(sb.ToString());
            using (UnityWebRequest req = new UnityWebRequest(OpenElevationUrl, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(body);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 12;

                var op = req.SendWebRequest();
                while (!op.isDone) await Task.Yield();

                if (req.result != UnityWebRequest.Result.Success)
                    return null;

                var dict = SimpleJson.DeserializeObject(req.downloadHandler.text);
                if (dict == null || !dict.TryGetValue("results", out object resObj) || !(resObj is List<object> results))
                    return null;

                float[] elevations = new float[points.Count];
                for (int i = 0; i < results.Count && i < elevations.Length; i++)
                {
                    if (results[i] is Dictionary<string, object> item && item.TryGetValue("elevation", out object e))
                        elevations[i] = (float)SimpleJson.AsDouble(e);
                }
                return elevations;
            }
        }
    }
}
