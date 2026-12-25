using BusGame.Map;
using BusGame.Utils;
using UnityEngine;
using UnityEngine.UI;

namespace BusGame.UI
{
    /// <summary>
    /// Renders a lightweight live top-down OpenStreetMap minimap directly into a Texture2D
    /// (zero extra camera render pass), showing roads, parks, water, and the bus heading.
    /// </summary>
    public class MinimapRenderer : MonoBehaviour
    {
        [SerializeField] private int textureSize = 160;
        [SerializeField] private float viewRadiusMeters = 210f;
        [SerializeField] private float refreshInterval = 0.16f;

        private RawImage _targetImage;
        private MapChunkManager _mapManager;
        private Transform _busTransform;
        private WorldOriginShifter _originShifter;

        private Texture2D _tex;
        private Color32[] _clearBuffer;
        private Color32[] _pixels;
        private float _timer;

        private static readonly Color32 BgColor = new Color32(22, 26, 34, 230);
        private static readonly Color32 ParkColor = new Color32(42, 92, 52, 255);
        private static readonly Color32 WaterColor = new Color32(34, 96, 146, 255);
        private static readonly Color32 RoadColor = new Color32(180, 186, 198, 255);
        private static readonly Color32 BusColor = new Color32(255, 200, 40, 255);

        public void Initialize(RawImage targetImage, MapChunkManager mapManager, Transform bus, WorldOriginShifter shifter)
        {
            if (_mapManager != null)
            {
                _mapManager.OnTilesCleared -= ClearAndRefresh;
                _mapManager.OnTileLoaded -= HandleTileLoaded;
            }

            _targetImage = targetImage;
            _mapManager = mapManager;
            _busTransform = bus;
            _originShifter = shifter;

            _tex = new Texture2D(textureSize, textureSize, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            int total = textureSize * textureSize;
            _clearBuffer = new Color32[total];
            _pixels = new Color32[total];
            for (int i = 0; i < total; i++) _clearBuffer[i] = BgColor;

            if (_targetImage != null) _targetImage.texture = _tex;

            if (_mapManager != null)
            {
                _mapManager.OnTilesCleared += ClearAndRefresh;
                _mapManager.OnTileLoaded += HandleTileLoaded;
            }
            ClearAndRefresh();
        }

        private void OnDestroy()
        {
            if (_mapManager != null)
            {
                _mapManager.OnTilesCleared -= ClearAndRefresh;
                _mapManager.OnTileLoaded -= HandleTileLoaded;
            }
        }

        private void HandleTileLoaded(LoadedMapTile _) => ForceRefresh();

        public void ClearAndRefresh()
        {
            if (_tex == null || _clearBuffer == null) return;
            System.Array.Copy(_clearBuffer, _pixels, _pixels.Length);
            _tex.SetPixels32(_pixels);
            _tex.Apply(false);
            _timer = 0f;
        }

        public void ForceRefresh()
        {
            if (_tex == null || _mapManager == null || _busTransform == null) return;
            RenderMap();
            _timer = 0f;
        }

        private void Update()
        {
            if (_tex == null || _mapManager == null || _busTransform == null) return;

            _timer += Time.unscaledDeltaTime;
            if (_timer < refreshInterval) return;
            _timer = 0f;

            RenderMap();
        }

        private void RenderMap()
        {
            System.Array.Copy(_clearBuffer, _pixels, _pixels.Length);

            Vector3 originShift = _originShifter != null ? _originShifter.AccumulatedOffset : Vector3.zero;
            Vector3 busOriginPos = _busTransform.position + originShift;
            float yawRad = _busTransform.eulerAngles.y * Mathf.Deg2Rad;
            float cos = Mathf.Cos(yawRad);
            float sin = Mathf.Sin(yawRad);
            float scale = (textureSize * 0.5f) / viewRadiusMeters;
            float half = textureSize * 0.5f;

            foreach (var kvp in _mapManager.LoadedTiles)
            {
                MapTileData tile = kvp.Value.Data;
                if (tile == null) continue;

                // Areas (Water & Parks) as bounding-box approximations for fast mobile blitting
                for (int a = 0; a < tile.Areas.Count; a++)
                {
                    OsmPolygonArea area = tile.Areas[a];
                    if (area.FootprintXZ.Count < 3) continue;
                    Color32 c = area.IsWater ? WaterColor : ParkColor;
                    for (int i = 0; i < area.FootprintXZ.Count; i++)
                    {
                        Vector2 p0 = area.FootprintXZ[i];
                        Vector2 p1 = area.FootprintXZ[(i + 1) % area.FootprintXZ.Count];
                        DrawWorldLine(p0.x, p0.y, p1.x, p1.y, busOriginPos, cos, sin, scale, half, c, 2);
                    }
                }

                // Roads
                for (int r = 0; r < tile.Roads.Count; r++)
                {
                    OsmRoad road = tile.Roads[r];
                    int thick = road.WidthMeters >= 10f ? 2 : 1;
                    for (int i = 0; i < road.Points.Count - 1; i++)
                    {
                        Vector3 p0 = road.Points[i];
                        Vector3 p1 = road.Points[i + 1];
                        DrawWorldLine(p0.x, p0.z, p1.x, p1.z, busOriginPos, cos, sin, scale, half, RoadColor, thick);
                    }
                }
            }

            // Draw player bus triangle/dot at center pointing UP (heading-up minimap)
            int cx = textureSize / 2;
            int cy = textureSize / 2;
            for (int dy = -4; dy <= 5; dy++)
            {
                int halfW = dy > 1 ? Mathf.Max(0, 4 - dy) : 3;
                for (int dx = -halfW; dx <= halfW; dx++)
                {
                    SetPixelSafe(cx + dx, cy + dy, BusColor);
                }
            }

            _tex.SetPixels32(_pixels);
            _tex.Apply(false);
        }

        private void DrawWorldLine(
            float wx0, float wz0, float wx1, float wz1,
            Vector3 busPos, float cos, float sin, float scale, float half,
            Color32 col, int thickness)
        {
            float dx0 = wx0 - busPos.x;
            float dz0 = wz0 - busPos.z;
            float dx1 = wx1 - busPos.x;
            float dz1 = wz1 - busPos.z;

            // Rotate into bus-heading-up space
            int x0 = Mathf.RoundToInt((dx0 * cos - dz0 * sin) * scale + half);
            int y0 = Mathf.RoundToInt((dx0 * sin + dz0 * cos) * scale + half);
            int x1 = Mathf.RoundToInt((dx1 * cos - dz1 * sin) * scale + half);
            int y1 = Mathf.RoundToInt((dx1 * sin + dz1 * cos) * scale + half);

            if ((x0 < 0 && x1 < 0) || (x0 >= textureSize && x1 >= textureSize) ||
                (y0 < 0 && y1 < 0) || (y0 >= textureSize && y1 >= textureSize))
                return;

            BresenhamLine(x0, y0, x1, y1, col, thickness);
        }

        private void BresenhamLine(int x0, int y0, int x1, int y1, Color32 col, int thickness)
        {
            int dx = Mathf.Abs(x1 - x0);
            int dy = Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;

            int maxSteps = textureSize * 2;
            while (maxSteps-- > 0)
            {
                for (int ty = -thickness + 1; ty < thickness; ty++)
                {
                    for (int tx = -thickness + 1; tx < thickness; tx++)
                    {
                        SetPixelSafe(x0 + tx, y0 + ty, col);
                    }
                }
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 > -dy) { err -= dy; x0 += sx; }
                if (e2 < dx) { err += dx; y0 += sy; }
            }
        }

        private void SetPixelSafe(int x, int y, Color32 col)
        {
            if ((uint)x < (uint)textureSize && (uint)y < (uint)textureSize)
            {
                _pixels[y * textureSize + x] = col;
            }
        }
    }
}
