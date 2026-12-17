# BusGame — System Architecture

## 1. Overview
**BusGame** is an open-world Android bus driving simulator built in Unity (URP, C#, Android API 24+, ARM64). There are no levels, missions, or scores—only free-roam exploration of real-world cities streamed dynamically from OpenStreetMap (OSM) around the player's GPS coordinates or a chosen latitude/longitude.

## 2. Module Dependency Graph

```
                  +-------------------+
                  |   GameBootstrapper| (Core)
                  +---------+---------+
                            |
     +----------+-----------+-----------+-----------+
     |          |                       |           |
     v          v                       v           v
+--------+ +---------+           +------------+ +---------+
|  Auth  | |  Data   |           |    Map     | |   UI    |
|IAuthSvc| |IDataSvc |           |ChunkManager| | HUD/Menu|
+--------+ +----+----+           +-----+------+ +----+----+
                |                      |             |
                |         +------------+-----+       |
                |         |                  |       |
                v         v                  v       v
           +--------------------+      +------------------+
           |    BusController   |<---->|  TrafficManager  |
           |  (Vehicle + Audio) |      | (AI + Signals +  |
           +---------+----------+      |   Pedestrians)   |
                     |                 +------------------+
                     v
           +--------------------+
           |  DriverController  |
           | (IK Hands + Head)  |
           +--------------------+
```

## 3. Coordinate System & World Streaming
- **Origin Anchoring**: When a session starts at `(originLat, originLon)`, `GeoUtils` anchors Unity world `(0, 0, 0)` to that coordinate.
- **Local Projection**: Short-to-medium distances use an equirectangular tangent-plane / Web Mercator local meter projection:
  - `x = (lon - originLon) * cos(originLat) * 111320.0`
  - `z = (lat - originLat) * 111320.0`
- **Floating Origin Re-centering**: If the bus drives more than `2,000 m` from Unity's `(0, 0, 0)`, `WorldOriginShifter` shifts the bus, active map chunks, traffic, and particles back toward `(0, 0, 0)` and updates the floating origin offset, preventing single-precision float jitter even across hundreds of kilometers.
- **500 m Chunk Grid**: World space is partitioned into `500 m × 500 m` tiles `(tileX, tileZ)`. A `3 × 3` (or `5 × 5` on High preset) ring loads around the bus and unloads tiles beyond the keep radius.

## 4. Key Architectural Patterns
- **Interface-Driven Backend Swap**:
  - `IAuthService` (`Assets/_Project/Scripts/Auth/IAuthService.cs`) decouples UI and session flow from Firebase/Supabase/Mock auth.
  - `IDataService` (`Assets/_Project/Scripts/Data/IDataService.cs`) decouples profile and GPS position persistence from local JSON vs. cloud DB.
- **Disk Caching**: Downloaded Overpass and Elevation JSON payloads are cached under `Application.persistentDataPath/MapCache/` keyed by quantized tile coordinates, avoiding redundant HTTP calls and API rate limits.
- **Object Pooling & LOD**: Traffic vehicles, pedestrians, and map tiles use pooling and LODs to keep frame times within Android thermal budgets (30 FPS mid-range / 60 FPS high-end).
