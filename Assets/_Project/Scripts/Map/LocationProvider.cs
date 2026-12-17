using System.Threading.Tasks;
using BusGame.Core;
using UnityEngine;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace BusGame.Map
{
    public struct GeoCoordinate
    {
        public double Latitude;
        public double Longitude;
        public bool FromDeviceGps;
    }

    /// <summary>
    /// Resolves starting GPS coordinates on Android via Unity Input.location (with runtime permission)
    /// or falls back cleanly to a user-selected latitude/longitude.
    /// </summary>
    public class LocationProvider
    {
        public async Task<GeoCoordinate> GetDeviceGpsOrFallbackAsync(double fallbackLat, double fallbackLon, float timeoutSeconds = 8f)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.FineLocation))
            {
                Permission.RequestUserPermission(Permission.FineLocation);
                float permWait = 0f;
                while (!Permission.HasUserAuthorizedPermission(Permission.FineLocation) && permWait < 6f)
                {
                    await Task.Delay(250);
                    permWait += 0.25f;
                }
            }
#endif
            if (!Input.location.isEnabledByUser)
            {
                return new GeoCoordinate
                {
                    Latitude = fallbackLat,
                    Longitude = fallbackLon,
                    FromDeviceGps = false
                };
            }

            Input.location.Start(5f, 5f);
            float waited = 0f;
            while (Input.location.status == LocationServiceStatus.Initializing && waited < timeoutSeconds)
            {
                await Task.Delay(250);
                waited += 0.25f;
            }

            if (Input.location.status == LocationServiceStatus.Running)
            {
                var data = Input.location.lastData;
                Input.location.Stop();
                return new GeoCoordinate
                {
                    Latitude = data.latitude,
                    Longitude = data.longitude,
                    FromDeviceGps = true
                };
            }

            Input.location.Stop();
            return new GeoCoordinate
            {
                Latitude = fallbackLat,
                Longitude = fallbackLon,
                FromDeviceGps = false
            };
        }

        public static (double lat, double lon, string label)[] GetPresetCities()
        {
            return new[]
            {
                (28.6139, 77.2090, "New Delhi, India"),
                (51.5074, -0.1278, "London, UK"),
                (40.7580, -73.9855, "New York (Times Sq)"),
                (35.6812, 139.7671, "Tokyo, Japan"),
                (37.7749, -122.4194, "San Francisco, USA"),
                (48.8566, 2.3522, "Paris, France")
            };
        }
    }
}
