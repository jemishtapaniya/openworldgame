using System;
using System.Threading.Tasks;

namespace BusGame.Data
{
    [Serializable]
    public class UserProfile
    {
        public string userId;
        public string email;
        public string displayName;
        public long lastLoginUnix;
    }

    [Serializable]
    public class SavedPosition
    {
        public double latitude;
        public double longitude;
        public float rotationY;
        public long updatedAtUnix;
    }

    /// <summary>
    /// Database-ready persistence interface. Swap LocalJsonDataService with a remote
    /// backend implementation (Firestore, Supabase, REST API) without changing callers.
    /// </summary>
    public interface IDataService
    {
        Task SaveUserProfile(UserProfile profile);
        Task<UserProfile> LoadUserProfile(string userId);

        Task SavePosition(double lat, double lon, float rotation);
        Task<SavedPosition> LoadLastPosition();
    }
}
