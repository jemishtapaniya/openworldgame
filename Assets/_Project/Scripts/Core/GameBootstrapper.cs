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

                // 3. Spawn single CityBus + single animated BusDriver
                _busRig = BusVisualBuilder.CreateCityBus(new Vector3(0f, 1.0f, 0f), Quaternion.identity);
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
            _uiBuilder.OnRefillFuelRequested = () => _busRig.Controller.RefillFuel();
            _uiBuilder.OnQualityPresetChanged = preset =>
                QualityPresetManager.ApplyPreset(preset, _mapManager, _trafficManager, _pedestrianManager);
            _uiBuilder.OnCycleWeatherRequested = () => _environmentManager.CycleWeather();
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

        private async void StartWorldAt(double lat, double lon, float headingY)
        {
            try
            {
                _trafficManager.ClearAllTraffic();
                _pedestrianManager.ClearAll();
                _originShifter.ResetOrigin();

                _busRig.Controller.ResetPhysicsAt(new Vector3(0f, 1.2f, 0f), Quaternion.Euler(0f, headingY, 0f));
                _mapManager.Initialize(lat, lon, _busRig.Root.transform, _originShifter);
                _stateManager.SetState(GameState.Playing);

                // Brief wait for initial center tile roads to spawn, then place bus cleanly on road
                await Task.Delay(1200);
                if (this != null && _mapManager.LoadedTiles.Count > 0 && Mathf.Approximately(headingY, 0f))
                {
                    SnapBusToNearestRoad();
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
            Vector3 originPos = _busRig.Root.transform.position + _originShifter.AccumulatedOffset;
            if (_mapManager.TryGetNearestRoadSpawn(originPos, out Vector3 roadWorldPos, out Quaternion roadRot))
            {
                Vector3 shiftedPos = roadWorldPos - _originShifter.AccumulatedOffset;
                _busRig.Controller.ResetPhysicsAt(shiftedPos, roadRot);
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
