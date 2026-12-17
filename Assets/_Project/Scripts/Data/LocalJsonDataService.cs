using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using BusGame.Auth;
using BusGame.Core;
using UnityEngine;

namespace BusGame.Data
{
    /// <summary>
    /// Local JSON disk implementation of IDataService.
    /// Stores profile and last GPS coordinates/heading under Application.persistentDataPath/Data.
    /// </summary>
    public class LocalJsonDataService : IDataService
    {
        private readonly string _dataDir;

        public LocalJsonDataService(string customDir = null)
        {
            _dataDir = string.IsNullOrEmpty(customDir)
                ? Path.Combine(Application.persistentDataPath, "Data")
                : customDir;
            Directory.CreateDirectory(_dataDir);
        }

        private string GetActiveUserKey()
        {
            if (ServiceLocator.TryGet<IAuthService>(out var auth) && auth.CurrentSession != null)
            {
                return auth.CurrentSession.userId;
            }
            return "guest";
        }

        public async Task SaveUserProfile(UserProfile profile)
        {
            if (profile == null || string.IsNullOrEmpty(profile.userId)) return;
            await Task.Yield();

            string path = Path.Combine(_dataDir, $"profile_{profile.userId}.json");
            WriteAtomic(path, JsonUtility.ToJson(profile, true));
        }

        public async Task<UserProfile> LoadUserProfile(string userId)
        {
            await Task.Yield();
            if (string.IsNullOrEmpty(userId)) return null;

            string path = Path.Combine(_dataDir, $"profile_{userId}.json");
            if (!File.Exists(path)) return null;

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                return JsonUtility.FromJson<UserProfile>(json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LocalJsonDataService] Failed to read profile: {ex.Message}");
                return null;
            }
        }

        public async Task SavePosition(double lat, double lon, float rotation)
        {
            await Task.Yield();
            string uid = GetActiveUserKey();
            var pos = new SavedPosition
            {
                latitude = lat,
                longitude = lon,
                rotationY = rotation,
                updatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };

            string path = Path.Combine(_dataDir, $"position_{uid}.json");
            WriteAtomic(path, JsonUtility.ToJson(pos, true));
        }

        public async Task<SavedPosition> LoadLastPosition()
        {
            await Task.Yield();
            string uid = GetActiveUserKey();
            string path = Path.Combine(_dataDir, $"position_{uid}.json");
            if (!File.Exists(path)) return null;

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                return JsonUtility.FromJson<SavedPosition>(json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LocalJsonDataService] Failed to read last position: {ex.Message}");
                return null;
            }
        }

        private static void WriteAtomic(string path, string content)
        {
            try
            {
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, content, Encoding.UTF8);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LocalJsonDataService] Atomic write failed ({path}): {ex.Message}");
            }
        }
    }
}
