# Project Log — BusGame

## Task Log
| Date | Version | Module | Change made | Files touched | Status | Next step |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| 2026-12-17 | 0.1.0 | Core / Setup | Initialized Unity URP project structure, Package manifest, ProjectSettings, and documentation (`ARCHITECTURE.md`, `API_NOTES.md`, `README.md`, `PROJECT_LOG.md`). | `Packages/manifest.json`, `ProjectSettings/*`, `Docs/*`, `Assets/_Project/Scripts/Core/*`, `Assets/_Project/Scripts/Utils/*` | Done | Implement email-only Auth module (`IAuthService` + `MockEmailAuthService`) |
| 2026-12-17 | 0.2.0 | Auth | Implemented passwordless email OTP & magic-link auth (`IAuthService` + `MockEmailAuthService`) with persistent session JSON storage. | `Assets/_Project/Scripts/Auth/IAuthService.cs`, `Assets/_Project/Scripts/Auth/MockEmailAuthService.cs` | Done | Implement OpenStreetMap 500m chunk streaming, elevation, caching, and mesh generation |
| 2026-12-17 | 0.3.0 | Map | Built OSM Overpass client, Open-Elevation/Open-Meteo SRTM service, OSRM route client, Android GPS location provider, disk JSON cache, and 500m tile mesh streaming (`TileMeshBuilder`, `MapChunkManager`). | `Assets/_Project/Scripts/Utils/SimpleJson.cs`, `Assets/_Project/Scripts/Map/*.cs` | Done | Implement realistic 12-ton bus WheelCollider physics, gearbox, audio, camera, and detailed bus model |
| 2026-12-17 | 0.4.0 | Vehicle | Implemented 12,000kg bus physics (`BusController`, `AntiRollBar`), 6-speed auto gearbox, speed-sensitive Ackermann steering, `BusLightsAndDoors`, procedural/clip `BusAudioController`, 3-mode `BusCameraController`, and `BusVisualBuilder` interior/exterior model. | `Assets/_Project/Scripts/Vehicle/*.cs` | Done | Implement rigged humanoid driver with steering IK, head look, blinking, and breathing |
| 2026-12-17 | 0.5.0 | Driver | Implemented articulated humanoid `BusDriver` (`ProceduralDriverRigBuilder` + `DriverController`) with 2-bone/Humanoid steering wheel IK, cornering/reverse head look, chest breathing, and natural eye blinking. | `Assets/_Project/Scripts/Driver/*.cs` | Done | Implement OSM RoadGraph, Traffic AI (cars/trucks/bikes), traffic signals, and sidewalk pedestrians |
| 2026-12-17 | 0.6.0 | Traffic | Built dynamic `RoadGraph`, `TrafficSignalController`, IDM-inspired `TrafficVehicleAI` (cars/trucks/bikes obeying maxspeed, curves, signals, and safe gaps), `TrafficManager`, and `PedestrianManager` with LODs. | `Assets/_Project/Scripts/Traffic/*.cs` | Done | Implement URP day/night cycle, dynamic weather (clear/rain/fog), post-processing, and quality presets |
| 2026-12-17 | 0.7.0 | Graphics | Implemented `EnvironmentManager` (24h day/night cycle, procedural skybox, rain/fog weather, wet asphalt reflections, URP Bloom/ColorGrading) and `QualityPresetManager` (Low/Medium/High 30/60 FPS presets). | `Assets/_Project/Scripts/Core/EnvironmentManager.cs`, `Assets/_Project/Scripts/Core/QualityPresetManager.cs` | Done | Build minimal HUD (speedometer, OSM minimap, gear, fuel, indicators), touch controls, and Login/Settings/Pause menus |
| 2026-12-17 | 0.8.0 | UI | Built live `MinimapRenderer`, rotatable `TouchSteeringWheel`, `HUDController`, and `RuntimeUiBuilder` (Login, Location Picker, HUD, Settings, Pause). | `Assets/_Project/Scripts/UI/*.cs` | Done | Implement `IDataService` and `LocalJsonDataService` + wire `GameBootstrapper` |
| 2026-12-17 | 0.9.0 | Data / Core | Implemented database-ready `IDataService` (`SaveUserProfile`, `SavePosition`, `LoadLastPosition`) + `LocalJsonDataService` and wired `GameBootstrapper`. | `Assets/_Project/Scripts/Data/*.cs`, `Assets/_Project/Scripts/Core/GameBootstrapper.cs` | Done | Create `BuildScript.cs`, `SceneSetupTool.cs`, and `build_apk.sh` |
| 2026-12-17 | 1.0.0 | Build | Created `SceneSetupTool.cs` (URP + `Main.unity` auto-setup), `BuildScript.BuildAndroid()` (signed ARM64 IL2CPP ASTC APK), and `build_apk.sh` (batch build + copy to Downloads). | `Assets/_Project/Editor/SceneSetupTool.cs`, `Assets/_Project/Editor/BuildScript.cs`, `build_apk.sh` | Done | Open project in Unity Editor and run `BusGame > Build Android APK (Signed)` or `./build_apk.sh` |
| 2026-12-17 | 1.0.1 | CI / GitHub | Added `.gitignore`, GitHub Actions workflows (`get-unity-license.yml`, `build-android.yml`) for zero-local-install cloud APK builds, and cleaned batch-mode exit in `BuildScript.cs`. | `.gitignore`, `.github/workflows/get-unity-license.yml`, `.github/workflows/build-android.yml`, `Assets/_Project/Editor/BuildScript.cs` | Done | Push repo to GitHub, add Unity secrets, and run workflow to download `BusGame.apk` |
| 2026-12-17 | 1.0.2 | CI / GitHub | Fixed action name to `game-ci/unity-request-activation-file@v2` in `get-unity-license.yml` and added Unity OpenJDK `keytool` path resolution in `BuildScript.cs`. | `.github/workflows/get-unity-license.yml`, `Assets/_Project/Editor/BuildScript.cs` | Done | Push fix (`git push`) and re-run `1. Get Unity License Activation File` |
| 2026-12-17 | 1.0.3 | CI / GitHub | Removed deprecated `get-unity-license.yml` (`unity-request-activation-file` discontinued by GameCI); personal license `.ulf` is generated via Unity Hub (`Unity_lic.ulf`) without installing Unity Editor. | `.github/workflows/get-unity-license.yml`, `Docs/PROJECT_LOG.md` | Done | Generate `Unity_lic.ulf` via Unity Hub, add GitHub secrets, and run `2. Build Android APK` |
| 2026-12-17 | 1.0.4 | CI / GitHub | Simplified `build-android.yml` to require only `UNITY_LICENSE` for Personal license builds (no `UNITY_EMAIL`/`UNITY_PASSWORD` needed). | `.github/workflows/build-android.yml`, `Docs/PROJECT_LOG.md` | Done | Push (`git push`), add `UNITY_LICENSE` secret, and run `2. Build Android APK` |
| 2026-12-18 | 1.0.5 | CI / GitHub | Restored `UNITY_EMAIL` and `UNITY_PASSWORD` alongside `UNITY_LICENSE` in `build-android.yml` as required by `game-ci/unity-builder@v4`. | `.github/workflows/build-android.yml`, `Docs/PROJECT_LOG.md` | Done | Set Unity password at `id.unity.com`, add all 3 GitHub secrets, `git push`, and run workflow |

---

## CHANGELOG (Semantic Versioning)

### [1.0.0] - 2026-12-17
#### Added
- **Core & Utils**: `GameBootstrapper`, `GameStateManager`, `GameSettings`, `ServiceLocator`, `GeoUtils`, `WorldOriginShifter`, `SimpleJson`, `UnityCompat`.
- **Auth**: Passwordless email OTP & magic-link `IAuthService` + persistent `MockEmailAuthService`.
- **Map**: 500 m chunk streaming (`MapChunkManager`), Overpass API client (`OsmOverpassClient`), Open-Elevation / Open-Meteo SRTM (`ElevationService`), OSRM (`OsrmRouteService`), Android GPS (`LocationProvider`), disk JSON cache (`MapCacheStorage`), and procedural mesh builder (`TileMeshBuilder`, `MapMaterialLibrary`).
- **Vehicle**: 12,000 kg `BusController` with `WheelCollider`s, `AntiRollBar`s, 6-speed auto gearbox, torque curve, `BusLightsAndDoors`, procedural/clip `BusAudioController`, 3-mode `BusCameraController`, `BusInputProvider`, and `BusVisualBuilder`.
- **Driver**: `DriverController` and `ProceduralDriverRigBuilder` with steering wheel IK, head look, breathing, and blinking.
- **Traffic**: `RoadGraph`, `TrafficSignalController`, `TrafficVehicleAI` (Car/Truck/Bike), `TrafficManager`, and `PedestrianManager`.
- **Graphics & Weather**: `EnvironmentManager` (day/night cycle, rain, fog, reflections, URP Bloom/ColorGrading) and `QualityPresetManager` (Low/Medium/High).
- **UI**: `MinimapRenderer`, `TouchSteeringWheel`, `HUDController`, and `RuntimeUiBuilder` (Login, Location Picker, HUD, Settings, Pause).
- **Data**: `IDataService` (`SaveUserProfile`, `SavePosition`, `LoadLastPosition`) + `LocalJsonDataService`.
- **Build Automation**: `SceneSetupTool.cs`, `BuildScript.BuildAndroid()`, and `build_apk.sh`.

---

## KNOWN_ISSUES
- Unity Editor (`Unity.exe`) is not currently installed in `C:\Program Files\Unity\Hub\Editor\6000.1.5f1` on this machine (only hub metadata files were present), so `BuildScript.BuildAndroid()` and Play Mode compilation were not executed locally in this environment.
- Overpass API public servers impose rate limits on rapid back-to-back tile bursts; `OsmOverpassClient` throttles requests and uses disk caching + deterministic fallback tiles when rate-limited or offline.
- `MockEmailAuthService` logs/displays the 6-digit OTP locally for testing; swap with a Firebase or Supabase `IAuthService` implementation before production release.
