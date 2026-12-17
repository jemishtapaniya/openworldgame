using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using BusGame.Utils;
using UnityEngine;
using UnityEngine.Networking;

namespace BusGame.Map
{
    /// <summary>
    /// Optional OSRM client for fetching real-world drivable road routes between two GPS coordinates.
    /// </summary>
    public class OsrmRouteService
    {
        private const string BaseUrl = "https://router.project-osrm.org/route/v1/driving";

        public async Task<List<Vector3>> FetchDrivingRouteAsync(
            double startLat, double startLon,
            double endLat, double endLon,
            double originLat, double originLon)
        {
            string url = string.Format(
                CultureInfo.InvariantCulture,
                "{0}/{1:F6},{2:F6};{3:F6},{4:F6}?overview=full&geometries=geojson",
                BaseUrl, startLon, startLat, endLon, endLat);

            using (UnityWebRequest req = UnityWebRequest.Get(url))
            {
                req.timeout = 12;
                var op = req.SendWebRequest();
                while (!op.isDone) await Task.Yield();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[OsrmRouteService] Request failed: {req.error}");
                    return null;
                }

                var root = SimpleJson.DeserializeObject(req.downloadHandler.text);
                if (root == null || !root.TryGetValue("routes", out object routesObj) || !(routesObj is List<object> routes) || routes.Count == 0)
                    return null;

                if (!(routes[0] is Dictionary<string, object> route0)) return null;
                if (!route0.TryGetValue("geometry", out object geomObj) || !(geomObj is Dictionary<string, object> geom)) return null;
                if (!geom.TryGetValue("coordinates", out object coordsObj) || !(coordsObj is List<object> coords)) return null;

                var waypoints = new List<Vector3>(coords.Count);
                for (int i = 0; i < coords.Count; i++)
                {
                    if (coords[i] is List<object> pair && pair.Count >= 2)
                    {
                        double lon = SimpleJson.AsDouble(pair[0]);
                        double lat = SimpleJson.AsDouble(pair[1]);
                        waypoints.Add(GeoUtils.LatLonToWorld(lat, lon, originLat, originLon));
                    }
                }
                return waypoints;
            }
        }
    }
}
