using System;
using UnityEngine;

namespace BusGame.Utils
{
    /// <summary>
    /// Geodetic coordinate conversion and distance utilities using a local tangent-plane
    /// projection anchored at the active world origin (latitude, longitude).
    /// </summary>
    public static class GeoUtils
    {
        public const double EarthRadiusMeters = 6378137.0;
        public const double MetersPerDegreeLat = 111320.0;

        /// <summary>
        /// Converts a WGS84 (lat, lon) coordinate into local Unity world meters (x = East, z = North)
        /// relative to the provided origin coordinate.
        /// </summary>
        public static Vector3 LatLonToWorld(double lat, double lon, double originLat, double originLon, float y = 0f)
        {
            double metersPerLon = MetersPerDegreeLat * Math.Cos(originLat * Math.PI / 180.0);
            float x = (float)((lon - originLon) * metersPerLon);
            float z = (float)((lat - originLat) * MetersPerDegreeLat);
            return new Vector3(x, y, z);
        }

        /// <summary>
        /// Converts a local Unity world position (x = East, z = North) back into WGS84 (lat, lon).
        /// </summary>
        public static (double lat, double lon) WorldToLatLon(Vector3 worldPos, double originLat, double originLon)
        {
            double metersPerLon = MetersPerDegreeLat * Math.Cos(originLat * Math.PI / 180.0);
            if (Math.Abs(metersPerLon) < 1e-6) metersPerLon = 1e-6;
            double lat = originLat + (worldPos.z / MetersPerDegreeLat);
            double lon = originLon + (worldPos.x / metersPerLon);
            return (lat, lon);
        }

        /// <summary>
        /// Computes the Haversine distance in meters between two WGS84 coordinates.
        /// </summary>
        public static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
        {
            double dLat = (lat2 - lat1) * Math.PI / 180.0;
            double dLon = (lon2 - lon1) * Math.PI / 180.0;
            double rLat1 = lat1 * Math.PI / 180.0;
            double rLat2 = lat2 * Math.PI / 180.0;

            double a = Math.Sin(dLat * 0.5) * Math.Sin(dLat * 0.5) +
                       Math.Cos(rLat1) * Math.Cos(rLat2) *
                       Math.Sin(dLon * 0.5) * Math.Sin(dLon * 0.5);
            double c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));
            return EarthRadiusMeters * c;
        }

        /// <summary>
        /// Converts a Unity Y-axis heading (degrees clockwise from North/+Z) to [0, 360).
        /// </summary>
        public static float NormalizeHeading(float eulerY)
        {
            float h = eulerY % 360f;
            return h < 0f ? h + 360f : h;
        }
    }
}
