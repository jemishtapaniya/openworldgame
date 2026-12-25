using System;
using System.Threading.Tasks;
using UnityEngine;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace BusGame.Map
{
    public enum GpsFailureReason
    {
        None = 0,
        PermissionDenied = 1,
        PermissionPermanentlyDenied = 2,
        GpsDisabled = 3,
        Timeout = 4,
        InaccurateFix = 5,
        Failed = 6,
        InvalidCoordinates = 7
    }

    public struct GpsResult
    {
        public bool Success;
        public double Latitude;
        public double Longitude;
        public float AccuracyMeters;
        public GpsFailureReason Failure;
        public string ErrorMessage;
    }

    /// <summary>
    /// Acquires a real, accurate device GPS fix on Android using runtime FineLocation permission
    /// callbacks. NEVER silently falls back to a default city when permission is denied,
    /// GPS is off, or a fix times out.
    /// </summary>
    public class LocationProvider
    {
        public const float DesiredAccuracyMeters = 5f;
        public const float GoodAccuracyMeters = 45f;
        public const float MaxAcceptableAccuracyMeters = 150f;

        public async Task<GpsResult> GetAccurateDeviceGpsAsync(
            float timeoutSeconds = 22f,
            Action<string> onProgress = null)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // 1. Request Android Precise Location permission (ACCESS_FINE_LOCATION)
            if (!Permission.HasUserAuthorizedPermission(Permission.FineLocation))
            {
                onProgress?.Invoke("Requesting precise location permission...");

                bool resolved = false;
                bool granted = false;
                bool dontAskAgain = false;

                var callbacks = new PermissionCallbacks();
                callbacks.PermissionGranted += _ => { granted = true; resolved = true; };
                callbacks.PermissionDenied += _ => { granted = false; resolved = true; };
                callbacks.PermissionDeniedAndDontAskAgain += _ => { granted = false; dontAskAgain = true; resolved = true; };

                Permission.RequestUserPermission(Permission.FineLocation, callbacks);

                float permWait = 0f;
                while (!resolved && permWait < 25f)
                {
                    if (Permission.HasUserAuthorizedPermission(Permission.FineLocation))
                    {
                        granted = true;
                        resolved = true;
                        break;
                    }
                    await Task.Delay(200);
                    permWait += 0.2f;
                }

                if (!granted && !Permission.HasUserAuthorizedPermission(Permission.FineLocation))
                {
                    if (dontAskAgain)
                    {
                        return Fail(GpsFailureReason.PermissionPermanentlyDenied,
                            "Precise location denied. Enable Location permission in Android App Settings, then tap Retry.");
                    }
                    return Fail(GpsFailureReason.PermissionDenied,
                        "Location permission is required to find your position. Allow Precise Location and tap Retry.");
                }
            }
#endif

            // 2. Ensure device GPS / Location toggle is enabled
            if (!Input.location.isEnabledByUser)
            {
                return Fail(GpsFailureReason.GpsDisabled,
                    "GPS / Location is turned OFF on your phone. Turn on Location Services and tap Retry.");
            }

            // 3. Start location service and wait for an accurate, valid non-(0,0) fix
            onProgress?.Invoke("Starting GPS — move near open sky for faster lock...");
            Input.location.Start(DesiredAccuracyMeters, 1f);

            try
            {
                float waited = 0f;
                while (Input.location.status == LocationServiceStatus.Initializing && waited < timeoutSeconds)
                {
                    int left = Mathf.CeilToInt(timeoutSeconds - waited);
                    onProgress?.Invoke($"Initializing GPS... ({left}s remaining)");
                    await Task.Delay(300);
                    waited += 0.3f;
                }

                if (Input.location.status == LocationServiceStatus.Failed)
                {
                    return Fail(GpsFailureReason.Failed,
                        "Could not read GPS location from device. Check Location settings and tap Retry.");
                }

                if (Input.location.status != LocationServiceStatus.Running)
                {
                    return Fail(GpsFailureReason.Timeout,
                        "GPS timed out while starting. Make sure Location is ON (High Accuracy) and tap Retry.");
                }

                bool hasCandidate = false;
                double bestLat = 0;
                double bestLon = 0;
                float bestAcc = float.MaxValue;

                while (waited < timeoutSeconds)
                {
                    if (Input.location.status == LocationServiceStatus.Failed)
                        break;

                    LocationInfo data = Input.location.lastData;
                    double lat = data.latitude;
                    double lon = data.longitude;
                    float acc = data.horizontalAccuracy;

                    if (IsValidCoordinate(lat, lon) && acc > 0f)
                    {
                        if (acc < bestAcc)
                        {
                            bestAcc = acc;
                            bestLat = lat;
                            bestLon = lon;
                            hasCandidate = true;
                        }

                        if (bestAcc <= GoodAccuracyMeters)
                        {
                            return new GpsResult
                            {
                                Success = true,
                                Latitude = bestLat,
                                Longitude = bestLon,
                                AccuracyMeters = bestAcc,
                                Failure = GpsFailureReason.None
                            };
                        }

                        onProgress?.Invoke($"Refining GPS accuracy (±{Mathf.RoundToInt(bestAcc)} m)...");
                    }
                    else
                    {
                        int left = Mathf.CeilToInt(timeoutSeconds - waited);
                        onProgress?.Invoke($"Waiting for GPS fix... ({left}s remaining)");
                    }

                    await Task.Delay(400);
                    waited += 0.4f;
                }

                if (hasCandidate && bestAcc <= MaxAcceptableAccuracyMeters)
                {
                    return new GpsResult
                    {
                        Success = true,
                        Latitude = bestLat,
                        Longitude = bestLon,
                        AccuracyMeters = bestAcc,
                        Failure = GpsFailureReason.None
                    };
                }

                if (hasCandidate)
                {
                    return Fail(GpsFailureReason.InaccurateFix,
                        $"GPS signal too weak (±{Mathf.RoundToInt(bestAcc)} m). Move near a window or outdoors and tap Retry.");
                }

                return Fail(GpsFailureReason.Timeout,
                    "Timed out waiting for a GPS fix. Move outdoors with GPS ON and tap Retry.");
            }
            finally
            {
                Input.location.Stop();
            }
        }

        public static bool IsValidCoordinate(double lat, double lon)
        {
            if (double.IsNaN(lat) || double.IsNaN(lon) || double.IsInfinity(lat) || double.IsInfinity(lon))
                return false;
            if (lat < -85.0 || lat > 85.0 || lon < -180.0 || lon > 180.0)
                return false;
            // Reject uninitialized (0, 0) "Null Island" GPS placeholders
            if (Math.Abs(lat) < 0.0005 && Math.Abs(lon) < 0.0005)
                return false;
            return true;
        }

        private static GpsResult Fail(GpsFailureReason reason, string message)
        {
            return new GpsResult
            {
                Success = false,
                Failure = reason,
                ErrorMessage = message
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
