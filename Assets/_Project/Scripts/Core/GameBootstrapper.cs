using System.Threading.Tasks;
using BusGame.Auth;
using BusGame.Data;
using BusGame.Driver;
using BusGame.Map;
using BusGame.Traffic;
using BusGame.UI;
using BusGame.Utils;
using BusGame.Vehicle;
using UnityEngine;

namespace BusGame.Core
{
    /// <summary>
    /// Root scene coordinator: registers services (IAuthService, IDataService),
    /// spawns the single CityBus + BusDriver, initializes map streaming, traffic,
    /// pedestrians, weather/day-night cycle, UI, and periodic GPS position saves.
    /// </summary>
    public class GameBootstrapper : MonoBehaviour
    {
        private GameStateManager _stateManager;
        private WorldOriginShifter _originShifter;
        private MapChunkManager _mapManager;
        private TrafficManager _trafficManager;
        private PedestrianManager _pedestrianManager;
        private EnvironmentManager _environmentManager;
        private RuntimeUiBuilder _uiBuilder;
        private NativeLocationSelectUI _nativeLocationUi;
        private NativeLoadingScreenUI _loadingScreenUi;
        private NativeHudControlsUI _nativeHudUi;
        private GameObject _safetyFloor;
        private bool _waitingForFirstTile;
        private int _worldLoadSessionId;
        private double _pendingLat;
        private double _pendingLon;
        private double _pendingHeadingY;

        private BuiltBusRig _busRig;
        private BusCameraController _cameraController;
        private float _savePositionTimer;
        private string _startupError;
        [SerializeField] private bool bypassLoginScreen = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoCreateIfMissing()
        {
            if (UnityCompat.FindFirstObject<GameBootstrapper>() == null)
            {
                GameObject go = new GameObject("GameBootstrapper");
                go.AddComponent<GameBootstrapper>();
            }
        }

        private async void Start()
        {
            try
            {
                Screen.sleepTimeout = SleepTimeout.NeverSleep;
                GameSettings.Load();

                // 1. Register swappable Auth and Data services
                IAuthService authService = new MockEmailAuthService();
                IDataService dataService = new LocalJsonDataService();
                ServiceLocator.Clear();
                ServiceLocator.Register(authService);
                ServiceLocator.Register(dataService);

                // 2. Core managers
                _stateManager = gameObject.AddComponent<GameStateManager>();
                _originShifter = gameObject.AddComponent<WorldOriginShifter>();
                _mapManager = CreateChildManager<MapChunkManager>("MapChunkManager");
                _trafficManager = CreateChildManager<TrafficManager>("TrafficManager");
                _pedestrianManager = CreateChildManager<PedestrianManager>("PedestrianManager");
                _environmentManager = CreateChildManager<EnvironmentManager>("EnvironmentManager");

                // 3. Spawn temporary safety ground + single CityBus + single animated BusDriver
                CreateSafetyFloor();
                _busRig = BusVisualBuilder.CreateCityBus(new Vector3(0f, 0.8f, 0f), Quaternion.identity);
                _busRig.Controller.SetFrozen(true);
                _originShifter.SetTrackedTarget(_busRig.Root.transform);
                _originShifter.RegisterRoot(_busRig.Root.transform);
                ProceduralDriverRigBuilder.SpawnDriverInBus(_busRig);

                // 4. Camera setup
                Camera cam = Camera.main;
                if (cam == null)
                {
                    GameObject camGo = new GameObject("Main Camera");
                    camGo.tag = "MainCamera";
                    cam = camGo.AddComponent<Camera>();
                    camGo.AddComponent<AudioListener>();
                }
                _cameraController = cam.gameObject.GetComponent<BusCameraController>() ?? cam.gameObject.AddComponent<BusCameraController>();
                _cameraController.Bind(_busRig.Root.transform, _busRig.CabinCameraAnchor, _busRig.Controller, _busRig.Input);

                // 5. Environment & Quality
                _environmentManager.Initialize(_mapManager, _busRig.Root.transform);
                _trafficManager.Initialize(_mapManager, _busRig.Root.transform, _originShifter);
                _pedestrianManager.Initialize(_trafficManager, _busRig.Root.transform, _originShifter);
                QualityPresetManager.ApplyPreset(GameSettings.Current.qualityPreset, _mapManager, _trafficManager, _pedestrianManager);

                // 6. UI
                _uiBuilder = CreateChildManager<RuntimeUiBuilder>("RuntimeUiBuilder");
                _uiBuilder.BuildAll(_stateManager, _busRig.Controller, _busRig.Input, _busRig.LightsAndDoors, _mapManager, _originShifter);
                _nativeLocationUi = CreateChildManager<NativeLocationSelectUI>("NativeLocationSelectUI");
                _nativeLocationUi.Initialize(_stateManager);
                _loadingScreenUi = CreateChildManager<NativeLoadingScreenUI>("NativeLoadingScreenUI");
                _loadingScreenUi.Initialize(_stateManager);
                _nativeHudUi = CreateChildManager<NativeHudControlsUI>("NativeHudControlsUI");
                _nativeHudUi.Initialize(_stateManager, _busRig.Controller, _busRig.Input, _busRig.LightsAndDoors, _cameraController, _mapManager);
                _mapManager.OnTileLoaded += HandleFirstTileLoaded;
                _mapManager.OnTileLoadStatusChanged += HandleTileLoadStatusChanged;
                HookUiCallbacks();

                // 7. Restore saved email session (or skip straight to LocationSelect while focusing on gameplay)
                AuthSession restored = await authService.RestoreSessionAsync();
                if (restored != null && restored.IsValid())
                {
                    await SaveLoginProfileAsync(restored);
                    var lastPos = await dataService.LoadLastPosition();
                    bool hasPos = lastPos != null;
                    _uiBuilder.SetResumeLastPositionAvailable(hasPos);
                    _nativeLocationUi.SetResumeAvailable(hasPos);
                    _stateManager.SetState(GameState.LocationSelect);
                }
                else if (bypassLoginScreen)
                {
                    var lastPos = await dataService.LoadLastPosition();
                    bool hasPos = lastPos != null;
                    _uiBuilder.SetResumeLastPositionAvailable(hasPos);
                    _nativeLocationUi.SetResumeAvailable(hasPos);
                    _stateManager.SetState(GameState.LocationSelect);
                }
                else
                {
                    _stateManager.SetState(GameState.Login);
                }

                authService.OnAuthStateChanged += async session =>
                {
                    if (session != null && session.IsValid())
                    {
                        await SaveLoginProfileAsync(session);
                        var lp = await dataService.LoadLastPosition();
                        _uiBuilder.SetResumeLastPositionAvailable(lp != null);
                    }
                };
            }
            catch (System.Exception ex)
            {
                _startupError = ex.ToString();
                Debug.LogException(ex);
            }
        }

        private void OnGUI()
        {
            if (string.IsNullOrEmpty(_startupError)) return;
            GUIStyle style = new GUIStyle(GUI.skin.box)
            {
                fontSize = 18,
                alignment = TextAnchor.UpperLeft,
                wordWrap = true
            };
            style.normal.textColor = Color.white;
            GUI.Box(new Rect(20, 20, Screen.width - 40, Screen.height - 40),
                "BusGame Startup Error:\n\n" + _startupError, style);
        }

        private void HookUiCallbacks()
        {
            _uiBuilder.OnStartDriveRequested = (lat, lon) => StartWorldAt(lat, lon, 0f);
            _nativeLocationUi.OnStartDriveRequested = (lat, lon) => StartWorldAt(lat, lon, 0f);
            System.Action resumeAction = async () =>
            {
                if (ServiceLocator.TryGet<IDataService>(out var data))
                {
                    SavedPosition saved = await data.LoadLastPosition();
                    if (saved != null)
                    {
                        StartWorldAt(saved.latitude, saved.longitude, saved.rotationY);
                        return;
                    }
                }
                StartWorldAt(GameSettings.Current.defaultLat, GameSettings.Current.defaultLon, 0f);
            };
            _uiBuilder.OnResumeLastPositionRequested = resumeAction;
            _nativeLocationUi.OnResumeLastPositionRequested = resumeAction;
            _uiBuilder.OnResetBusToRoadRequested = SnapBusToNearestRoad;
            _nativeHudUi.OnResetBusToRoadRequested = SnapBusToNearestRoad;
            _uiBuilder.OnRefillFuelRequested = () => _busRig.Controller.RefillFuel();
            _nativeHudUi.OnRefillFuelRequested = () => _busRig.Controller.RefillFuel();
            _uiBuilder.OnQualityPresetChanged = preset =>
                QualityPresetManager.ApplyPreset(preset, _mapManager, _trafficManager, _pedestrianManager);
            _nativeHudUi.OnQualityPresetChanged = preset =>
                QualityPresetManager.ApplyPreset(preset, _mapManager, _trafficManager, _pedestrianManager);
            _uiBuilder.OnCycleWeatherRequested = () => _environmentManager.CycleWeather();
            _nativeHudUi.OnCycleWeatherRequested = () => _environmentManager.CycleWeather();
            _nativeHudUi.BindTimePreset(() => _environmentManager.CycleTimePreset(), () => _environmentManager.TimePresetLabel);
            _uiBuilder.OnSignOutRequested = async () =>
            {
                await PersistCurrentPositionAsync();
                if (ServiceLocator.TryGet<IAuthService>(out var auth))
                    await auth.SignOutAsync();
                _trafficManager.ClearAllTraffic();
                _pedestrianManager.ClearAll();
                _mapManager.ClearAllTiles();
                _stateManager.SetState(GameState.Login);
            };
        }

        private void CreateSafetyFloor()
        {
            if (_safetyFloor != null) return;
            _safetyFloor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _safetyFloor.name = "SafetyGroundFloor";
            _safetyFloor.transform.position = new Vector3(0f, -0.85f, 0f);
            _safetyFloor.transform.localScale = new Vector3(2400f, 0.5f, 2400f);
            Renderer r = _safetyFloor.GetComponent<Renderer>();
            if (r != null) r.enabled = false; // Collision only; streamed terrain/roads render above it
        }

        private void HandleTileLoadStatusChanged(TileCoord coord, bool isRetrying, string statusMessage)
        {
            bool isCenterTile = coord.x == 0 && coord.z == 0;
            if (_waitingForFirstTile && isCenterTile)
            {
                _loadingScreenUi?.SetProgress(isRetrying ? 0.35f : 0.45f, statusMessage);
            }
            if (!_waitingForFirstTile)
            {
                _nativeHudUi?.SetWorldLoading(true, statusMessage);
            }
        }

        private async void HandleFirstTileLoaded(LoadedMapTile tile)
        {
            if (tile == null || tile.Data == null) return;
            bool isCenterTile = tile.Coord.x == 0 && tile.Coord.z == 0;

            int rCount = tile.Data.Roads.Count;
            int bCount = tile.Data.Buildings.Count;
            string status = $"OSM Live ({rCount}R/{bCount}B)";

            if (!_waitingForFirstTile)
            {
                if (isCenterTile || !_mapManager.HasPendingRetries)
                    _nativeHudUi?.SetWorldLoading(false, status);
                return;
            }

            // Strictly wait for the player's CENTER tile (0,0) before revealing the bus or entering Playing!
            if (!isCenterTile)
            {
                _loadingScreenUi?.SetProgress(0.68f, "Waiting for starting area map...");
                return;
            }

            int session = _worldLoadSessionId;
            _waitingForFirstTile = false;
            _nativeHudUi?.SetWorldLoading(false, status);

            _loadingScreenUi?.SetProgress(0.92f, "Placing bus on nearest road...");
            if (_safetyFloor != null)
            {
                _safetyFloor.SetActive(false);
            }

            // Sync newly created MeshColliders so downward raycast hits the exact road surface on this frame!
            Physics.SyncTransforms();
            SnapBusToNearestRoad((float)_pendingHeadingY);
            _busRig.Controller.SetFrozen(false);
            _cameraController.SnapBehindTarget();
            foreach (var mm in UnityCompat.FindAllObjects<MinimapRenderer>())
                mm.ForceRefresh();

            _loadingScreenUi?.SetProgress(1f, "Ready!");
            await Task.Delay(350);
            if (this != null && session == _worldLoadSessionId && _stateManager.CurrentState == GameState.Loading)
            {
                _stateManager.SetState(GameState.Playing);
            }
        }

        private async void StartWorldAt(double lat, double lon, float headingY)
        {
            try
            {
                int session = ++_worldLoadSessionId;
                _pendingLat = lat;
                _pendingLon = lon;
                _pendingHeadingY = headingY;

                // Show full-screen loading screen IMMEDIATELY before clearing old world or moving bus
                _loadingScreenUi?.BeginLoading(lat, lon);
                _stateManager.SetState(GameState.Loading);
                _waitingForFirstTile = true;

                // Clear old world completely first
                _trafficManager.ClearAllTraffic();
                _pedestrianManager.ClearAll();
                _mapManager.ClearAllTiles();
                _originShifter.ResetOrigin();

                foreach (var mm in UnityCompat.FindAllObjects<MinimapRenderer>())
                    mm.ClearAndRefresh();

                if (_safetyFloor != null) _safetyFloor.SetActive(true);

                // Keep bus frozen while map downloads so it never appears falling before the map loads
                _busRig.Controller.SetFrozen(true);
                _busRig.Controller.ResetPhysicsAt(new Vector3(0f, 0.8f, 0f), Quaternion.Euler(0f, headingY, 0f));
                _cameraController.SnapBehindTarget();

                _nativeHudUi?.SetWorldLoading(true, "Loading...");
                _mapManager.Initialize(lat, lon, _busRig.Root.transform, _originShifter);

                // Wait up to 35s for center tile (0,0). NEVER dump player into an empty world!
                await Task.Delay(35000);
                if (this != null && session == _worldLoadSessionId && _waitingForFirstTile)
                {
                    string reason = string.IsNullOrEmpty(_mapManager.LastOsmError)
                        ? "Map server did not respond in time."
                        : _mapManager.LastOsmError;
                    _loadingScreenUi?.ShowError(
                        $"Loading map around ({lat:F4}, {lon:F4}) failed.\n{reason}",
                        onRetry: () =>
                        {
                            _mapManager.RetryFailedTiles();
                            StartWorldAt(_pendingLat, _pendingLon, (float)_pendingHeadingY);
                        },
                        onBackToSelect: () =>
                        {
                            _worldLoadSessionId++;
                            _waitingForFirstTile = false;
                            _stateManager.SetState(GameState.LocationSelect);
                        });
                }
            }
            catch (System.Exception ex)
            {
                _startupError = ex.ToString();
                Debug.LogException(ex);
            }
        }

        private void SnapBusToNearestRoad()
        {
            SnapBusToNearestRoad(float.NaN);
        }

        private void SnapBusToNearestRoad(float overrideHeadingY)
        {
            Vector3 originPos = _busRig.Root.transform.position + _originShifter.AccumulatedOffset;
            if (_mapManager.TryGetNearestRoadSpawn(originPos, out Vector3 roadWorldPos, out Quaternion roadRot))
            {
                Vector3 shiftedPos = roadWorldPos - _originShifter.AccumulatedOffset;
                if (!float.IsNaN(overrideHeadingY) && Mathf.Abs(overrideHeadingY) > 0.01f)
                {
                    roadRot = Quaternion.Euler(0f, overrideHeadingY, 0f);
                }

                // Raycast downward to place bus wheels squarely on the road MeshCollider
                if (Physics.Raycast(shiftedPos + Vector3.up * 15f, Vector3.down, out RaycastHit hit, 40f))
                {
                    shiftedPos.y = hit.point.y + 0.65f;
                }
                else
                {
                    shiftedPos.y = Mathf.Max(0.65f, shiftedPos.y);
                }

                _busRig.Controller.ResetPhysicsAt(shiftedPos, roadRot);
                _cameraController.SnapBehindTarget();
            }
        }

        private void Update()
        {
            if (_stateManager == null || _stateManager.CurrentState != GameState.Playing) return;

            _savePositionTimer += Time.deltaTime;
            if (_savePositionTimer >= 10f)
            {
                _savePositionTimer = 0f;
                _ = PersistCurrentPositionAsync();
            }
        }

        private async void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus) await PersistCurrentPositionAsync();
        }

        private async void OnApplicationQuit()
        {
            await PersistCurrentPositionAsync();
        }

        private async Task PersistCurrentPositionAsync()
        {
            if (_busRig.Root == null || _mapManager == null || _stateManager.CurrentState == GameState.Login)
                return;

            if (ServiceLocator.TryGet<IDataService>(out var data))
            {
                Vector3 originPos = _busRig.Root.transform.position + _originShifter.AccumulatedOffset;
                var (lat, lon) = GeoUtils.WorldToLatLon(originPos, _mapManager.OriginLat, _mapManager.OriginLon);
                float heading = GeoUtils.NormalizeHeading(_busRig.Root.transform.eulerAngles.y);
                await data.SavePosition(lat, lon, heading);
            }
        }

        private static async Task SaveLoginProfileAsync(AuthSession session)
        {
            if (ServiceLocator.TryGet<IDataService>(out var data))
            {
                await data.SaveUserProfile(new UserProfile
                {
                    userId = session.userId,
                    email = session.email,
                    displayName = session.email.Split('@')[0],
                    lastLoginUnix = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                });
            }
        }

        private T CreateChildManager<T>(string objName) where T : Component
        {
            GameObject go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            return go.AddComponent<T>();
        }
    }
}
