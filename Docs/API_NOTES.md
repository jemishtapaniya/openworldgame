# External Free APIs & Rate-Limit Strategy

## 1. OpenStreetMap Overpass API
- **Primary Endpoint**: `https://overpass-api.de/api/interpreter`
- **Fallback Mirror**: `https://overpass.kumi.systems/api/interpreter`
- **Method**: `POST` with `data=<Overpass QL query>`
- **Query Scope per 500m Tile**:
  ```
  [out:json][timeout:25];
  (
    way["highway"](south,west,north,east);
    way["building"](south,west,north,east);
    way["natural"="water"](south,west,north,east);
    way["waterway"="riverbank"](south,west,north,east);
    way["leisure"="park"](south,west,north,east);
    way["landuse"~"grass|forest|meadow|recreation_ground"](south,west,north,east);
    node["highway"="traffic_signals"](south,west,north,east);
  );
  out body;
  >;
  out skel qt;
  ```
- **Caching & Throttling**:
  - Tile JSON saved to `Application.persistentDataPath/MapCache/osm_<tx>_<ty>.json`.
  - Maximum 1 concurrent Overpass request in flight (queued with `0.5s` cooldown) to respect Overpass fair-use limits.
  - If offline or rate-limited, `ProceduralFallbackMapGenerator` synthesizes a deterministic city grid for the tile so driving is never blocked.

## 2. Elevation API (Open-Elevation / Open-Meteo SRTM)
- **Primary Endpoint**: `https://api.open-elevation.com/api/v1/lookup`
  - Payload: `{"locations": [{"latitude": ..., "longitude": ...}, ...]}`
- **Secondary Free SRTM Endpoint**: `https://api.open-meteo.com/v1/elevation?latitude=...&longitude=...`
- **Sampling Strategy**:
  - Sample an `11 × 11` grid (every 50 m) per 500 m chunk and bilinearly interpolate vertex heights.
  - Normalized relative to the session origin elevation so roads and buildings sit seamlessly on local terrain.
  - Cached to `Application.persistentDataPath/MapCache/elev_<tx>_<ty>.json`.

## 3. OSRM (Optional Routing)
- **Endpoint**: `https://router.project-osrm.org/route/v1/driving/{lon1},{lat1};{lon2},{lat2}?overview=full&geometries=geojson`
- **Usage**: Optional road-snapping and route polyline preview in `OsrmRouteService.cs` if the user sets a destination pin on the map.
