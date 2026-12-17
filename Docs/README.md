# BusGame — Android Open-World Bus Driving Simulator

Free-roam real-world bus simulator built with Unity URP for Android (API 24+, ARM64). Drive a realistic 12-ton city bus through real-world streets generated live from OpenStreetMap.

## Quick Start
1. Open this folder (`d:\android game`) in **Unity 2022.3 LTS** or **Unity 6 (6000.x)** with **Android Build Support (SDK, NDK, OpenJDK, IL2CPP)** installed.
2. In Unity menu, run **`BusGame > Setup Scene & Prefabs`** to generate/verify the URP pipeline settings, Bus prefab, Driver rig, and `Main.unity` scene.
3. Press **Play** in the Editor:
   - Enter any email in the Login screen (the mock OTP is displayed in the Console and on-screen dev banner).
   - Choose **Use GPS** (on Android) or a preset / custom `lat, lon`.
   - Drive using **WASD / Arrow keys** (`Space` = Handbrake, `G` = Cycle Gear R/N/D, `Q/E` = Left/Right Indicators, `L` = Headlights, `H` = Horn, `F` = Doors, `C` = Camera View) or the on-screen touch controls.

## Building the Android APK
- From Unity Menu: **`BusGame > Build Android APK (Signed)`**
- From CLI:
  ```bash
  ./build_apk.sh
  ```
  Outputs `Builds/BusGame.apk` and copies it to `~/Downloads/BusGame.apk`.

## Project Documentation
- [ARCHITECTURE.md](ARCHITECTURE.md) — Module layout, floating origin, streaming, and design patterns.
- [API_NOTES.md](API_NOTES.md) — Overpass, Elevation, and OSRM endpoints, caching, and rate-limiting.
- [PROJECT_LOG.md](PROJECT_LOG.md) — Mandatory task log, semantic changelog, and known issues.
