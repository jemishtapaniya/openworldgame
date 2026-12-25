using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Persists downloaded OSM JSON and Elevation JSON payloads atomically to disk under
    /// Application.persistentDataPath/MapCache. Uses bbox-snapped keys for OSM so nearby
    /// GPS starts reuse cached tiles without re-downloading from rate-limited servers.
    /// </summary>
    public class MapCacheStorage
    {
        private readonly string _cacheDir;

        public MapCacheStorage(string subFolder = "MapCache")
        {
            _cacheDir = Path.Combine(Application.persistentDataPath, subFolder);
            Directory.CreateDirectory(_cacheDir);
        }

        public string GetBboxOsmCachePath(double south, double west, double north, double east)
        {
            string key = string.Format(
                CultureInfo.InvariantCulture,
                "osmb_{0:F4}_{1:F4}_{2:F4}_{3:F4}.json",
                south, west, north, east);
            return Path.Combine(_cacheDir, key);
        }

        public string GetOsmCachePath(double centerLat, double centerLon, TileCoord coord)
        {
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

        public bool TryLoadOsmJsonByBbox(double south, double west, double north, double east, out string json, out string loadedPath)
        {
            string path = GetBboxOsmCachePath(south, west, north, east);
            loadedPath = path;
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

        public void SaveOsmJsonByBbox(double south, double west, double north, double east, string json)
        {
            if (string.IsNullOrEmpty(json)) return;
            WriteAtomic(GetBboxOsmCachePath(south, west, north, east), json);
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
            WriteAtomic(GetOsmCachePath(centerLat, centerLon, coord), json);
        }

        public void DeleteFileSafe(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                File.Delete(path);
                Debug.LogWarning($"[MapCacheStorage] Removed invalid cache file: {path}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MapCacheStorage] Delete failed ({path}): {ex.Message}");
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
            WriteAtomic(GetElevationCachePath(centerLat, centerLon, coord), JsonUtility.ToJson(data));
        }

        private static void WriteAtomic(string targetPath, string content)
        {
            string tmpPath = targetPath + ".tmp";
            try
            {
                File.WriteAllText(tmpPath, content, Encoding.UTF8);
                if (File.Exists(targetPath)) File.Delete(targetPath);
                File.Move(tmpPath, targetPath);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MapCacheStorage] Atomic write failed ({targetPath}): {ex.Message}");
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            }
        }
    }
}
