using System.Collections.Generic;
using BusGame.Map;
using UnityEngine;

namespace BusGame.Traffic
{
    public class RoadGraphNode
    {
        public long NodeId;
        public int Layer;
        public TileCoord OwnerTile;
        public Vector3 Position;
        public List<RoadGraphEdge> Outgoing = new List<RoadGraphEdge>();
        public int Degree;
        public TrafficSignalController Signal;

        public bool IsJunction => Degree >= 3;
    }

    public class RoadGraphEdge
    {
        public TileCoord OwnerTile;
        public int Layer;
        public RoadGraphNode From;
        public RoadGraphNode To;
        public float SpeedLimitMps;
        public float RoadWidth;
        public float Length;
        public Vector3 Direction;
        public bool IsOneWay;
    }

    /// <summary>
    /// Dynamic layer-isolated directed road graph built incrementally from streamed OSM MapTileData chunks.
    /// Roads on different layers (e.g., bridge flyovers vs ground streets) NEVER join.
    /// </summary>
    public class RoadGraph
    {
        private readonly Dictionary<NodeLayerKey, RoadGraphNode> _layerNodes = new Dictionary<NodeLayerKey, RoadGraphNode>();
        private readonly Dictionary<long, RoadGraphNode> _groundNodes = new Dictionary<long, RoadGraphNode>();
        private readonly List<RoadGraphEdge> _edges = new List<RoadGraphEdge>();
        private readonly ElevationService _elevation;
        private readonly float _tileSize;

        public IReadOnlyList<RoadGraphEdge> Edges => _edges;
        public IReadOnlyDictionary<long, RoadGraphNode> Nodes => _groundNodes;
        public IEnumerable<RoadGraphNode> AllLayerNodes => _layerNodes.Values;

        public RoadGraph(ElevationService elevation, float tileSizeMeters)
        {
            _elevation = elevation;
            _tileSize = tileSizeMeters;
        }

        public void AddTile(MapTileData tile, Vector3 currentWorldShiftOffset)
        {
            if (tile == null || tile.Roads == null) return;

            var bridgeNodeCounts = TileMeshBuilder.ComputeBridgeNodeCounts(tile.Roads);

            for (int r = 0; r < tile.Roads.Count; r++)
            {
                OsmRoad road = tile.Roads[r];
                if (road.Points.Count < 2 || road.NodeIds.Count != road.Points.Count) continue;

                float speedMps = Mathf.Max(5f, road.SpeedLimitKmh / 3.6f);
                float[] brOffsets = road.IsBridge ? TileMeshBuilder.ComputeBridgeOffsets(road, bridgeNodeCounts) : null;

                for (int i = 0; i < road.Points.Count - 1; i++)
                {
                    long idA = road.NodeIds[i];
                    long idB = road.NodeIds[i + 1];
                    if (idA == idB) continue;

                    float brA = brOffsets != null ? brOffsets[i] : 0f;
                    float brB = brOffsets != null ? brOffsets[i + 1] : 0f;
                    RoadGraphNode nodeA = GetOrCreateNode(idA, road.Layer, tile.Coord, road.Points[i], currentWorldShiftOffset, brA);
                    RoadGraphNode nodeB = GetOrCreateNode(idB, road.Layer, tile.Coord, road.Points[i + 1], currentWorldShiftOffset, brB);

                    Vector3 delta = nodeB.Position - nodeA.Position;
                    float len = delta.magnitude;
                    if (len < 1.5f) continue;

                    Vector3 dir = delta / len;
                    var fwdEdge = new RoadGraphEdge
                    {
                        OwnerTile = tile.Coord,
                        Layer = road.Layer,
                        From = nodeA,
                        To = nodeB,
                        SpeedLimitMps = speedMps,
                        RoadWidth = road.WidthMeters,
                        Length = len,
                        Direction = dir,
                        IsOneWay = road.IsOneWay
                    };
                    nodeA.Outgoing.Add(fwdEdge);
                    _edges.Add(fwdEdge);
                    nodeA.Degree++;
                    nodeB.Degree++;

                    if (!road.IsOneWay)
                    {
                        var revEdge = new RoadGraphEdge
                        {
                            OwnerTile = tile.Coord,
                            Layer = road.Layer,
                            From = nodeB,
                            To = nodeA,
                            SpeedLimitMps = speedMps,
                            RoadWidth = road.WidthMeters,
                            Length = len,
                            Direction = -dir,
                            IsOneWay = false
                        };
                        nodeB.Outgoing.Add(revEdge);
                        _edges.Add(revEdge);
                    }
                }
            }
        }

        public void RemoveTile(TileCoord coord)
        {
            for (int i = _edges.Count - 1; i >= 0; i--)
            {
                if (_edges[i].OwnerTile.Equals(coord))
                {
                    RoadGraphEdge edge = _edges[i];
                    edge.From?.Outgoing.Remove(edge);
                    _edges.RemoveAt(i);
                }
            }

            var deadKeys = new List<NodeLayerKey>();
            foreach (var kvp in _layerNodes)
            {
                if (kvp.Value.OwnerTile.Equals(coord) && kvp.Value.Outgoing.Count == 0)
                    deadKeys.Add(kvp.Key);
            }
            for (int i = 0; i < deadKeys.Count; i++)
            {
                var k = deadKeys[i];
                _layerNodes.Remove(k);
                if (k.Layer == 0) _groundNodes.Remove(k.NodeId);
            }
        }

        public void Clear()
        {
            _layerNodes.Clear();
            _groundNodes.Clear();
            _edges.Clear();
        }

        public void ShiftAllNodes(Vector3 delta)
        {
            foreach (var kvp in _layerNodes)
                kvp.Value.Position += delta;
        }

        private RoadGraphNode GetOrCreateNode(long id, int layer, TileCoord tileCoord, Vector3 rawPos, Vector3 worldShiftOffset, float bridgeElevationOffset)
        {
            var key = new NodeLayerKey(id, layer);
            if (_layerNodes.TryGetValue(key, out RoadGraphNode existing))
            {
                if (bridgeElevationOffset > 0.01f)
                {
                    float candidateY = (_elevation != null ? _elevation.SampleHeight(rawPos.x, rawPos.z, _tileSize) : rawPos.y) + bridgeElevationOffset + worldShiftOffset.y;
                    if (candidateY > existing.Position.y)
                        existing.Position = new Vector3(existing.Position.x, candidateY, existing.Position.z);
                }
                return existing;
            }

            float y = (_elevation != null ? _elevation.SampleHeight(rawPos.x, rawPos.z, _tileSize) : rawPos.y) + bridgeElevationOffset;
            var node = new RoadGraphNode
            {
                NodeId = id,
                Layer = layer,
                OwnerTile = tileCoord,
                Position = new Vector3(rawPos.x, y, rawPos.z) + worldShiftOffset
            };
            _layerNodes[key] = node;
            if (layer == 0 && !_groundNodes.ContainsKey(id))
                _groundNodes[id] = node;
            return node;
        }
    }
}
