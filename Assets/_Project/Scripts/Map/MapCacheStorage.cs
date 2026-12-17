using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Persists downloaded Overpass OSM JSON and Elevation JSON payloads to disk under
    /// Application.persistentDataPath/MapCache so repeated drives never re-hit rate-limited APIs.
    /// </summary>
    public class MapCacheStorage
    {
        private readonly string _cacheDir;

        public MapCacheStorage(string subFolder = "MapCache")
        {
            _cacheDir = Path.Combine(Application.persistentDataPath, subFolder);
            Directory.CreateDirectory(_cacheDir);
        }

        public string GetOsmCachePath(double centerLat, double centerLon, TileCoord coord)
        {
            // Quantize origin bucket to 4 decimals (~11m) + tile index
            string key = string.Format(
                CultureInfo.InvariantCulture,
                "osm_{0:F4}_{1:F4}_{2}_{3}.json",
                centerLat, centerLon, coord.x, coord.z);
            return Path.Combine(_cacheDir, key);
        }

        public string GetElevationCachePath(double centerLat, double centerLon, TileCoord coord)
        {
            string key = string.Format(
                CultureInfo.InvariantCulture,
                "elev_{0:F4}_{1:F4}_{2}_{3}.json",
                centerLat, centerLon, coord.x, coord.z);
            return Path.Combine(_cacheDir, key);
        }

        public bool TryLoadOsmJson(double centerLat, double centerLon, TileCoord coord, out string json)
        {
            string path = GetOsmCachePath(centerLat, centerLon, coord);
            if (File.Exists(path))
            {
                try
                {
                    json = File.ReadAllText(path, Encoding.UTF8);
                    return !string.IsNullOrEmpty(json);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[MapCacheStorage] Read failed ({path}): {ex.Message}");
                }
            }
            json = null;
            return false;
        }

        public void SaveOsmJson(double centerLat, double centerLon, TileCoord coord, string json)
        {
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                string path = GetOsmCachePath(centerLat, centerLon, coord);
                File.WriteAllText(path, json, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MapCacheStorage] Write failed: {ex.Message}");
            }
        }

        public bool TryLoadElevation(double centerLat, double centerLon, TileCoord coord, out ElevationGridData data)
        {
            string path = GetElevationCachePath(centerLat, centerLon, coord);
            if (File.Exists(path))
            {
                try
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    data = JsonUtility.FromJson<ElevationGridData>(json);
                    if (data != null && data.heightsMeters != null && data.heightsMeters.Length > 0)
                        return true;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[MapCacheStorage] Elevation read failed: {ex.Message}");
                }
            }
            data = null;
            return false;
        }

        public void SaveElevation(double centerLat, double centerLon, TileCoord coord, ElevationGridData data)
        {
            if (data == null) return;
            try
            {
                string path = GetElevationCachePath(centerLat, centerLon, coord);
                File.WriteAllText(path, JsonUtility.ToJson(data), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MapCacheStorage] Elevation write failed: {ex.Message}");
            }
        }
    }
}
