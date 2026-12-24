using System;
using System.Collections.Generic;
using UnityEngine;

namespace BusGame.Map
{
    [Serializable]
    public struct TileCoord : IEquatable<TileCoord>
    {
        public int x;
        public int z;

        public TileCoord(int x, int z)
        {
            this.x = x;
            this.z = z;
        }

        public bool Equals(TileCoord other) => x == other.x && z == other.z;
        public override bool Equals(object obj) => obj is TileCoord other && Equals(other);
        public override int GetHashCode() => (x * 73856093) ^ (z * 19349663);
        public override string ToString() => $"({x},{z})";
    }

    public class OsmRoad
    {
        public long WayId;
        public string Name;
        public string HighwayType;
        public float WidthMeters;
        public float SpeedLimitKmh;
        public bool IsOneWay;
        public int Lanes;
        public bool IsBridge;
        public int Layer;
        public List<Vector3> Points = new List<Vector3>();
        public List<long> NodeIds = new List<long>();
    }

    public class OsmBuilding
    {
        public long WayId;
        public float HeightMeters;
        public int ColorVariant;
        public List<Vector2> FootprintXZ = new List<Vector2>();
    }

    public class OsmPolygonArea
    {
        public long WayId;
        public bool IsWater; // true = water, false = park/grass
        public List<Vector2> FootprintXZ = new List<Vector2>();
    }

    public class OsmTrafficSignal
    {
        public long NodeId;
        public Vector3 WorldPos;
    }

    public class MapTileData
    {
        public TileCoord Coord;
        public bool IsFallbackSynthetic;
        public List<OsmRoad> Roads = new List<OsmRoad>();
        public List<OsmBuilding> Buildings = new List<OsmBuilding>();
        public List<OsmPolygonArea> Areas = new List<OsmPolygonArea>();
        public List<OsmTrafficSignal> TrafficSignals = new List<OsmTrafficSignal>();
    }

    [Serializable]
    public class ElevationGridData
    {
        public int gridSize = 11;
        public float[] heightsMeters; // length = gridSize * gridSize, relative to world origin elevation
    }
}
