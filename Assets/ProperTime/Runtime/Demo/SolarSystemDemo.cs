using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProperTime.Audio;
using ProperTime.Core;
using ProperTime.Game;
using ProperTime.Net;
using ProperTime.Physics;
using ProperTime.Ship;
using ProperTime.Universe;
using ProperTime.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ProperTime.Demo
{
    /// <summary>
    /// 데모: 스페이스 래프트를 타고 실제 태양계에서 출발해 은하 지도로 다른 별·행성으로 날아간다.
    ///
    /// 조작:
    ///   W/S 앞뒤 기울기, A/D 좌우 기울기, Q/E 회전 (추력축 = 우주선 위쪽)
    ///   Shift/Ctrl 스로틀 증감, Z 최대, X 끔
    ///   T SAS 켜기/끄기, 1 안정 2 진행 3 역진행 4 위(방사 바깥) 5 아래 6 법선 7 반법선 8 착륙 보조(지면 역진행)
    ///   [ / ] 목표 천체 선택, G 목표로 자동 조종 (1 g)
    ///   마우스 오른쪽 드래그 카메라 회전, 휠 줌, . / , 시간 가속, M 은하 지도
    ///
    /// 실행 인자 (테스트용): -altitude km, -landed, -hover km, -yaw, -pitch, -zoom, -map,
    ///   -visit, -cruise 0~1, -landon 이름, -autopilot 이름, -progress 0~1, -throttle 0~1
    /// </summary>
    public partial class SolarSystemDemo : MonoBehaviour
    {
        [Header("Ship")]
        // 질량·추력·연료는 ShipSystems (모듈 구성과 남은 자원으로 질량이 계속 바뀐다)
        public float reactionWheelTorque = 3.0e5f;    // [N·m]
        [Tooltip("탄도 계수 m/(Cd·A) [kg/m²]")]
        public double ballisticCoefficient = 350.0;
        public double startAltitudeKm = 400;

        [Header("Materials (비어 있으면 셰이더를 이름으로 찾는다 — 에디터 전용)")]
        public Material shipMaterial;       // URP Lit
        public Material starMaterial;       // URP Unlit
        public Material planetMaterial;     // ProperTime/PlanetSurface
        public Material atmosphereMaterial; // ProperTime/Atmosphere
        public Material starfieldMaterial;  // ProperTime/Starfield
        public Material mapPointMaterial;   // ProperTime/MapPoint
        public Material plumeMaterial;      // ProperTime/Additive
        public Material cloudMaterial;      // ProperTime/Clouds

        [Header("Sky")]
        public ulong galaxySeed = 20261130;
        public double starfieldRadiusParsec = 300;
        public double starfieldMagnitudeLimit = 6.5;
        public float milkyWayExposure = 0.25f;

        private static readonly double[] WarpLevels = { 1, 5, 10, 50, 100, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8 };
        private const int MaxSystemWarpIndex = 8;
        private const int MaxSubstepsPerFrame = 2000;
        private const float StarfieldDistance = 1.0e6f;
        private const double HideSystemDistance = 2000 * Constants.AU;
        private const double TorchAcceleration = 9.80665; // 자동 조종·항성 간 추진 (1 g)
        private static readonly int SkyVisibilityId = Shader.PropertyToID("_SkyVisibility");
        private static readonly int ShipBetaId = Shader.PropertyToID("_ShipBeta");
        private static readonly int CullId = Shader.PropertyToID("_Cull");

        // ---- 우주 ----
        private GalaxyModel _galaxy;
        private StarRef _currentStar;
        private PlanetarySystem _system;
        private readonly Dictionary<CelestialBody, Transform> _visuals = new Dictionary<CelestialBody, Transform>();
        private readonly Dictionary<CelestialBody, PlanetTerrainRenderer> _terrains = new Dictionary<CelestialBody, PlanetTerrainRenderer>();
        private readonly List<(CelestialBody body, Transform t, double radius)> _atmospheres = new List<(CelestialBody, Transform, double)>();
        private Mesh _sphereMesh;
        private readonly List<(CelestialBody body, Transform t, double radius)> _cloudShells = new List<(CelestialBody, Transform, double)>();
        private bool _systemHidden;

        // ---- 하늘 ----
        private Transform _sky;
        private MeshFilter _starfieldFilter;
        private Task<StarfieldBuilder.SkyData> _skyTask;
        private double3 _skyObserverPc;

        // ---- 시간 ----
        private double _time, _properTime;
        private int _warpIndex;
        private bool _warpLimited;

        // ---- 우주선 ----
        private double3 _shipPos, _shipVel;
        private ShipAttitude _attitude;
        private ShipModel _model;
        private float _throttle;
        private double3 _thrust;            // 현재 추력 가속도 (물리 좌표)
        private double _deltaVUsed;
        private CelestialBody _landedOn;
        private double3 _landedOffset;
        private double _touchdownSpeed, _touchdownTilt;
        private double _airDensity, _dynamicPressure, _maxDynamicPressure;
        private int _targetIndex = 3;       // 목표 천체 (태양계: 지구)

        // ---- 자동 조종 / 항성 간 항해 ----
        private TransferPlan _autopilot;
        private RelativisticCruise _cruise;
        private StarRef _cruiseTarget;
        private int _cruiseBodyIndex;
        private double _cruiseProperStart, _cruiseArrivalRadius;
        private double3 _cruiseTargetStarLocal;
        private double _beta, _gamma = 1;
        private double _gravityCompensation;
        private double _cruiseMass0, _cruiseAntimatter0;

        // ---- 화면 ----
        private Camera _cam;
        private Light _sunLight;
        private GalaxyMap _map;
        private float _yaw = 30f, _pitch = 18f, _camDistance = 26f;
        private float _fps = 60f;
        private string _message = "";
        private float _messageTime;

        // ---- 테스트용 인자 ----
        private bool _startLanded, _startMap, _startVisit;
        private double _startHoverKm = -1, _startCruise = -1, _startProgress = -1, _startThrottle = -1;
        private string _startLandOn, _startAutopilot;
        private bool _startRich;
        private int _startMapMode, _startMapSelect = -1;

        // ================= 초기화 =================

        private void Awake()
        {
            _galaxy = new GalaxyModel(galaxySeed);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            _cam = camGo.AddComponent<Camera>();
            _cam.nearClipPlane = 0.3f;
            _cam.farClipPlane = 2e6f;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = Color.black;
            _cam.cullingMask &= ~(1 << GalaxyMap.Layer);
            camGo.AddComponent<AudioListener>();
            var camData = _cam.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = true;
            camData.requiresDepthTexture = true;

            var lightGo = new GameObject("Star Light");
            _sunLight = lightGo.AddComponent<Light>();
            _sunLight.type = LightType.Directional;
            _sunLight.intensity = 1.25f;
            _sunLight.shadows = LightShadows.Soft;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.03f, 0.03f, 0.035f);

            LoadSettings();
            CreatePostProcessing();

            if (shipMaterial == null) shipMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            if (starMaterial == null) starMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            if (planetMaterial == null) planetMaterial = new Material(Shader.Find("ProperTime/PlanetSurface"));
            if (atmosphereMaterial == null) atmosphereMaterial = new Material(Shader.Find("ProperTime/Atmosphere"));
            if (starfieldMaterial == null) starfieldMaterial = new Material(Shader.Find("ProperTime/Starfield"));
            if (mapPointMaterial == null) mapPointMaterial = new Material(Shader.Find("ProperTime/MapPoint"));
            if (plumeMaterial == null) plumeMaterial = new Material(Shader.Find("ProperTime/Additive"));

            _sphereMesh = CubeSphereMesh.Create(128);
            _map = new GalaxyMap(_galaxy, mapPointMaterial) { TravelRequested = OnMapTravel, Quote = CruiseQuote };
            _res = new ShipSystems();
            _debris = new DebrisField(shipMaterial);
            _model = ShipModel.Build(shipMaterial, plumeMaterial);
            _model.Sync(_res);
            _attitude = new ShipAttitude((float)_res.TotalMass, ShipModel.BoundingSize, reactionWheelTorque);

            ReadCommandLine();
            LoadSystem(StarCatalog.Sun);
            CreateSky();
            PlaceShipAtStart();

            if (_startRich || _startCruise >= 0)
            {
                // 테스트용: 반물질 트랩·원자로·전기분해 장치와 넉넉한 자원
                _res.Amount[Resource.Metal] = 5000;
                foreach (var t in new[] { ModuleType.AntimatterTrap, ModuleType.Reactor, ModuleType.Electrolyzer, ModuleType.Recycler, ModuleType.Hydroponics })
                { _res.Amount[Resource.Metal] += ModuleSpec.All[t].MetalCost; _res.Build(t); }
                _res.Amount[Resource.Antimatter] = _res.Capacity(Resource.Antimatter);
                _res.Amount[Resource.Water] = 2000; _res.Amount[Resource.Food] = 300; _res.Amount[Resource.Oxygen] = 150;
                _res.Amount[Resource.Hydrogen] = 20000;
                _cruiseAccel = 0.01 * TorchAcceleration;
            }
            if (_startVisit || _startCruise >= 0)
            {
                var target = NearestStarWithPlanets();
                if (_startVisit) ArriveAt(target, new double3(1, 0, 0), 0);
                else
                {
                    StartCruise(target, 0);
                    _time = _cruise.StartTime + _cruise.TotalCoordinateTime * _startCruise;
                    _warpIndex = 9;
                }
            }
            if (_startLandOn != null) LandOn(FindBody(_startLandOn));
            if (_startAutopilot != null)
            {
                StartAutopilot(FindBody(_startAutopilot));
                if (_autopilot != null && _startProgress >= 0) _time = _autopilot.StartTime + _autopilot.Duration * _startProgress;
            }
            if (_startThrottle >= 0) _throttle = (float)_startThrottle;
            ApplySettings();
            CreateAudio();
            StartSession();
            if (_startMap)
            {
                ToggleMap();
                if (_startMapMode > 0) _map.SwitchMode((MapMode)_startMapMode);
                if (_startMapSelect >= 0) _map.SelectNearest(_startMapSelect);
            }
        }

        private CelestialBody FindBody(string name)
        {
            if (name == "first")
            {
                foreach (var b in _system.Bodies) if (!b.IsStar && b.Terrain != null) return b;
                return _system.Bodies[Math.Min(1, _system.Bodies.Count - 1)];
            }
            foreach (var b in _system.Bodies)
                if (b.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return b;
            return _system.Bodies[0];
        }

        // ================= 항성계 =================

        private void LoadSystem(in StarRef star)
        {
            foreach (var t in _terrains.Values) t.Dispose();
            foreach (var v in _visuals.Values) Destroy(v.gameObject);
            foreach (var a in _atmospheres) Destroy(a.t.gameObject);
            foreach (var c in _cloudShells) Destroy(c.t.gameObject);
            _terrains.Clear(); _visuals.Clear(); _atmospheres.Clear(); _cloudShells.Clear();
            _landedOn = null;
            _autopilot = null;

            _currentStar = star;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _system = StarSystemFactory.Build(star);
            _targetIndex = star.IsSun ? 3 : Math.Min(1, _system.Bodies.Count - 1);
            foreach (var body in _system.Bodies)
            {
                Material mat;
                if (body.IsStar)
                {
                    bool blackHole = body.Metadata is StarData sd && sd.Stage == StellarStage.BlackHole;
                    Color c = blackHole ? Color.black : StarfieldBuilder.TemperatureToColor(body.Temperature) * 40f;
                    mat = new Material(starMaterial) { color = c };
                    Color lc = StarfieldBuilder.TemperatureToColor(Math.Max(body.Temperature, 2000));
                    _sunLight.color = lc / Mathf.Max(lc.r, Mathf.Max(lc.g, lc.b));
                }
                else
                {
                    var look = PlanetAppearance.ForBody(body);
                    // 구름은 지표에 칠하지 않고 높이가 있는 별도 층으로 그린다
                    float coverage = look.CloudCoverage;
                    look.CloudCoverage = 0;
                    mat = new Material(planetMaterial);
                    look.ApplyTo(mat);
                    if (coverage > 0.01f)
                    {
                        if (cloudMaterial == null) cloudMaterial = new Material(Shader.Find("ProperTime/Clouds"));
                        var cm = new Material(cloudMaterial);
                        cm.SetFloat("_Coverage", Mathf.Min(coverage, 0.97f));
                        cm.SetFloat("_Seed", look.Seed);
                        cm.SetColor("_Color", look.CloudColor);
                        // 구름 높이: 대기 스케일 높이 정도 (지구 약 8 km, 금성은 두꺼운 구름층이 약 50 km)
                        double alt = body.Name == "Venus" ? 50e3 : Math.Max(body.AtmosphereScaleHeight * 1.1, 4e3);
                        var shell = CreateSphereObject(body.Name + " Clouds", _sphereMesh, cm);
                        _cloudShells.Add((body, shell, body.Radius + alt));
                    }
                    if (look.Atmosphere != null)
                    {
                        var atmMat = new Material(atmosphereMaterial);
                        look.Atmosphere.ApplyTo(atmMat, body.Radius);
                        var atm = CreateSphereObject(body.Name + " Atmosphere", _sphereMesh, atmMat);
                        _atmospheres.Add((body, atm, look.Atmosphere.OuterRadius(body.Radius)));
                    }
                    if (body.Terrain != null)
                    {
                        var terrainMat = new Material(mat);
                        terrainMat.SetFloat("_UseTerrainData", 1f);
                        terrainMat.SetFloat("_PlanetRadiusMeters", (float)body.Radius);
                        _terrains[body] = new PlanetTerrainRenderer(body, terrainMat, ScatterFor(body, look));
                    }
                }
                var visual = CreateSphereObject(body.Name, _sphereMesh, mat);
                visual.GetComponent<MeshRenderer>().enabled = body.Terrain == null;
                _visuals[body] = visual;
            }
            _systemHidden = false;
            Debug.Log($"[ProperTime] Loaded system {star.Name}: {_system.Bodies.Count - 1} bodies ({sw.ElapsedMilliseconds} ms)");
        }

        private void SetSystemHidden(bool hidden)
        {
            if (hidden == _systemHidden) return;
            _systemHidden = hidden;
            foreach (var v in _visuals.Values) v.gameObject.SetActive(!hidden);
            foreach (var a in _atmospheres) a.t.gameObject.SetActive(!hidden);
            foreach (var c in _cloudShells) c.t.gameObject.SetActive(!hidden);
        }

        private void PlaceShipAtStart()
        {
            var earth = _system.Bodies.Find(b => b.Name == "Earth");
            earth.GetState(_time, out double3 ep, out double3 ev);
            double3 towardSun = math.normalize(-ep);
            if (_startLanded || _startHoverKm >= 0)
            {
                double3 local = FindLand(earth, earth.ToBodyFixed(towardSun, _time));
                if (_startLanded) { LandAt(earth, local); return; }
                double r = earth.SurfaceRadius(local) + ShipModel.LegHeight + _startHoverKm * 1000.0;
                double3 rel = earth.FromBodyFixed(local * r, _time);
                _shipPos = ep + rel;
                _shipVel = ev + earth.RotationalVelocity(rel);
                AlignUpright(rel);
                return;
            }
            double r0 = earth.Radius + startAltitudeKm * 1000.0;
            double3 prograde = math.normalize(math.cross(new double3(0, 0, 1), towardSun));
            _shipPos = ep + towardSun * r0;
            _shipVel = ev + prograde * Kepler.CircularSpeed(earth.GM, r0);
            AlignUpright(towardSun);
        }

        private void AlignUpright(double3 up)
        {
            Vector3 u = WorldSpace.ToUnity(math.normalize(up));
            _attitude.Rotation = Quaternion.FromToRotation(_attitude.ThrustAxis, u) * _attitude.Rotation;
            _attitude.AngularVelocity = Vector3.zero;
        }

        /// <summary>천체 표면(천체 고정 좌표의 방향 local)에 착륙 상태로 놓는다</summary>
        private void LandAt(CelestialBody body, double3 localDir)
        {
            double r = body.SurfaceRadius(localDir) + ShipModel.LegHeight;
            body.GetState(_time, out double3 bp, out double3 bv);
            _landedOn = body;
            _landedOffset = localDir * r;
            double3 rel = body.FromBodyFixed(_landedOffset, _time);
            _shipPos = bp + rel;
            _shipVel = bv + body.RotationalVelocity(rel);
            _touchdownSpeed = 0; _touchdownTilt = 0;
            _throttle = 0;
            AlignUpright(rel);
        }

        /// <summary>테스트용(-landon): 별빛을 받는 쪽, 바다가 아닌 땅에 착륙</summary>
        private void LandOn(CelestialBody body)
        {
            if (body.IsStar) return;
            body.GetState(_time, out double3 bp, out _);
            double3 starDir = math.normalize(_system.Bodies[0].GetPosition(_time) - bp);
            double3 local = body.ToBodyFixed(starDir, _time);
            if (body.Terrain != null && body.Terrain.HasOcean) local = FindLand(body, local);
            LandAt(body, math.normalize(local));
        }

        private static double3 FindLand(CelestialBody body, double3 start)
        {
            var rng = new DeterministicRandom(42);
            for (int i = 0; i < 4000; i++)
            {
                double spread = 0.02 + i * 0.0005;
                double3 d = math.normalize(start + new double3(rng.Gaussian(), rng.Gaussian(), rng.Gaussian()) * spread);
                if (body.Terrain.Height(d) > 300) return d;
            }
            return start;
        }

        private StarRef NearestStarWithPlanets()
        {
            var stars = StarCatalog.Query(_galaxy, _currentStar.PositionParsec, 6, includeSun: false);
            stars.Sort((a, b) => math.distancesq(a.PositionParsec, _currentStar.PositionParsec)
                                  .CompareTo(math.distancesq(b.PositionParsec, _currentStar.PositionParsec)));
            foreach (var s in stars)
                if (s.Star.Stage == StellarStage.MainSequence && PlanetGenerator.Generate(s.Star).Length >= 2) return s;
            return stars[0];
        }

        private static Transform CreateSphereObject(string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go.transform;
        }

        private void CreatePostProcessing()
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = profile.Add<Bloom>(true);
            _bloom = bloom;
            bloom.threshold.Override(1.6f);
            bloom.intensity.Override(0.8f);
            bloom.scatter.Override(0.75f);
            var tonemap = profile.Add<Tonemapping>(true);
            tonemap.mode.Override(TonemappingMode.Neutral);
            // 프로젝트 기본 볼륨의 화면 공간 렌즈 플레어가 엔진 화염에 고리 모양을 만든다 → 끈다
            profile.Add<ScreenSpaceLensFlare>(true).intensity.Override(0f);
            var volume = new GameObject("Post Processing").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10;
            volume.sharedProfile = profile;
        }

        // ================= 하늘 =================

        private float PixelAngle => _cam.fieldOfView * Mathf.Deg2Rad / Mathf.Max(Screen.height, 600);
        private double3 ObserverParsec => _currentStar.PositionParsec + StarCatalog.LocalMetersToModelDelta(_shipPos);

        private void CreateSky()
        {
            _sky = new GameObject("Sky").transform;
            var go = new GameObject("Starfield");
            go.transform.SetParent(_sky, false);
            _starfieldFilter = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = starfieldMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;

            _skyObserverPc = ObserverParsec;
            var data = StarfieldBuilder.Compute(_galaxy, _skyObserverPc, starfieldRadiusParsec, starfieldMagnitudeLimit,
                                                StarfieldDistance, PixelAngle, includeSun: !_currentStar.IsSun);
            _starfieldFilter.sharedMesh = StarfieldBuilder.ToMesh(data);
            Debug.Log($"[ProperTime] Starfield: {data.Stats.Visible:N0} visible ({data.Stats.VisibleGiants:N0} giants) of " +
                      $"{data.Stats.Scanned:N0} stars within {starfieldRadiusParsec} pc ({data.Stats.Milliseconds:N0} ms)");

            var mw = new GameObject("Milky Way");
            mw.transform.SetParent(_sky, false);
            mw.AddComponent<MeshFilter>().sharedMesh = StarfieldBuilder.BuildMilkyWay(StarfieldDistance * 1.2f, milkyWayExposure);
            var mwr = mw.AddComponent<MeshRenderer>();
            mwr.sharedMaterial = starfieldMaterial;
            mwr.shadowCastingMode = ShadowCastingMode.Off;
        }

        private void UpdateSky(bool force = false)
        {
            if (_skyTask != null)
            {
                if (!_skyTask.IsCompleted) return;
                if (_skyTask.Status == TaskStatus.RanToCompletion)
                {
                    var old = _starfieldFilter.sharedMesh;
                    _starfieldFilter.sharedMesh = StarfieldBuilder.ToMesh(_skyTask.Result);
                    if (old != null) Destroy(old);
                }
                _skyTask = null;
            }
            double3 observer = ObserverParsec;
            if (!force && math.distance(observer, _skyObserverPc) < 0.05) return;
            _skyObserverPc = observer;
            bool includeSun = math.distance(observer, GalaxyModel.SunPositionParsec) > 0.01;
            float pixelAngle = PixelAngle;
            var galaxy = _galaxy;
            double radius = starfieldRadiusParsec, limit = starfieldMagnitudeLimit;
            _skyTask = Task.Run(() => StarfieldBuilder.Compute(galaxy, observer, radius, limit, StarfieldDistance, pixelAngle, includeSun));
        }

        // ================= 여행 =================

        /// <summary>여행 실행 (호스트). 지도 닫기는 요청한 사람의 PC에서 한다.</summary>
        private void DoTravel(StarRef star, int bodyIndex, double accel)
        {
            _cruiseAccel = accel;
            if (star.SameAs(_currentStar))
            {
                if (bodyIndex <= 0 || bodyIndex >= _system.Bodies.Count) return;
                _targetIndex = bodyIndex;
                StartAutopilot(_system.Bodies[bodyIndex]);
            }
            else StartCruise(star, bodyIndex);
        }

        private void StartAutopilot(CelestialBody target)
        {
            if (_landedOn != null) { ShowMessage("Take off first (Z = full throttle)."); return; }
            if (_cruise != null || target == null) return;
            var plan = TransferPlan.Solve(target, _time, _shipPos, _shipVel, TorchAcceleration);
            // 반물질 광자 로켓: 연료 = m·(1 − e^(−Δv/c))
            double dv = PlanDeltaV(plan);
            double fuel = _res.AntimatterForDeltaV(dv);
            if (fuel > _res.Amount[Resource.Antimatter])
            {
                ShowMessage($"Not enough antimatter for {target.Name}: needs {fuel:N0} kg (dv {dv / 1000:N0} km/s), have {_res.Amount[Resource.Antimatter]:N0} kg");
                return;
            }
            _autopilot = plan;
            _warpIndex = 0;
            _drilling = false;
            ShowMessage($"Autopilot → {target.Name}: {FormatDuration(_autopilot.Duration)}, dv {dv / 1000:N0} km/s, antimatter {fuel:N0} kg");
        }

        private void StartCruise(StarRef target, int bodyIndex)
        {
            if (target.SameAs(_currentStar)) return;
            double distance = math.length(StarCatalog.ModelDeltaToLocalMeters(target.PositionParsec - _currentStar.PositionParsec));
            CruiseQuote(distance, _cruiseAccel, out bool feasible);
            if (!feasible)
            {
                ShowMessage("Not enough antimatter for that trip. Choose a lower acceleration or harvest more at a gas giant.");
                return;
            }
            _cruiseMass0 = _res.TotalMass;
            _cruiseAntimatter0 = _res.Amount[Resource.Antimatter];
            _drilling = false;
            _debris.Clear();
            _landedOn = null;
            _autopilot = null;
            _throttle = 0;

            _cruiseTargetStarLocal = StarCatalog.ModelDeltaToLocalMeters(target.PositionParsec - _currentStar.PositionParsec);
            double3 dir = math.normalize(_cruiseTargetStarLocal - _shipPos);
            var s = target.Star;
            _cruiseArrivalRadius = Math.Max(Math.Max(Math.Sqrt(Math.Max(s.Luminosity, 1e-4)) * 1.2 * Constants.AU,
                                                     s.RadiusMeters * 30), 0.05 * Constants.AU);
            double3 end = _cruiseTargetStarLocal - dir * _cruiseArrivalRadius;
            _cruiseTarget = target;
            _cruiseBodyIndex = bodyIndex;
            _cruiseProperStart = _properTime;
            _cruise = new RelativisticCruise(_shipPos, end, _cruiseAccel, _time);
            AlignUpright(dir);
            Debug.Log($"[ProperTime] Cruise to {target.Name} (body {bodyIndex}): {_cruise.Distance / Constants.LightYear:N2} ly, " +
                      $"ship {_cruise.TotalProperTime / Constants.JulianYear:N2} yr, galaxy {_cruise.TotalCoordinateTime / Constants.JulianYear:N2} yr");
        }

        private void CruiseStep(double simDt)
        {
            _time += simDt;
            _cruise.Evaluate(_time, out _shipPos, out _shipVel, out double proper, out _beta, out _gamma);
            _properTime = _cruiseProperStart + proper;
            // 신속도는 고유가속도로 일정하게 쌓인다: η = a·τ/c (가속·감속 모두). 연료 = m0·(1 − e^−η)
            double eta = _cruise.Acceleration * proper / Constants.SpeedOfLight;
            _res.Amount[Resource.Antimatter] = Math.Max(0, _cruiseAntimatter0 - _cruiseMass0 * (1 - Math.Exp(-eta)));

            // 항해 중 중력: 경로는 그대로 두고, 엔진이 출발 항성계와 목적지 별의 중력을 상쇄할 추력을 더 낸다
            double3 g = _systemHidden && math.length(_shipPos) > 1e5 * Constants.AU
                ? double3.zero : GravityIntegrator.Acceleration(_shipPos, _time, _system.Bodies);
            double3 toTarget = _cruiseTargetStarLocal - _shipPos;
            double dt2 = math.lengthsq(toTarget);
            g += toTarget * (_cruiseTarget.Star.GM / (dt2 * Math.Sqrt(dt2)));
            _gravityCompensation = math.length(g);

            bool decelerating = _time - _cruise.StartTime > _cruise.HalfCoordinateTime;
            AlignUpright(decelerating ? -_cruise.Direction : _cruise.Direction);
            _thrustTotal = (decelerating ? -_cruise.Direction : _cruise.Direction) * _cruise.Acceleration;
            _throttle = 1;
            // 도착 처리(항성계 전환)는 호스트만. 참가자는 호스트 스냅샷을 기다린다
            if (_time >= _cruise.EndTime && !IsClient) ArriveAt(_cruiseTarget, _cruise.Direction, _cruiseBodyIndex);
        }

        private void ArriveAt(StarRef target, double3 approachDir, int bodyIndex)
        {
            double arrivalRadius = _cruise != null ? _cruiseArrivalRadius
                : Math.Max(Math.Sqrt(Math.Max(target.Star.Luminosity, 1e-4)) * 1.2 * Constants.AU, 0.05 * Constants.AU);
            _cruise = null;
            _beta = 0; _gamma = 1;
            _throttle = 0;
            LoadSystem(target);
            var star = _system.Bodies[0];
            _shipPos = -approachDir * arrivalRadius;
            double3 rhat = math.normalize(_shipPos);
            double3 tangent = math.normalizesafe(math.cross(new double3(0, 0, 1), rhat), new double3(0, 1, 0));
            _shipVel = tangent * Kepler.CircularSpeed(star.GM, arrivalRadius);
            _warpIndex = 0;
            UpdateSky(force: true);
            // 행성을 목적지로 골랐으면 이어서 항성계 안 자동 조종
            if (bodyIndex > 0 && bodyIndex < _system.Bodies.Count)
            {
                _targetIndex = bodyIndex;
                StartAutopilot(_system.Bodies[bodyIndex]);
            }
        }

        private void AutopilotStep(double simDt)
        {
            _time += simDt;
            _autopilot.Evaluate(_time, out _shipPos, out _shipVel, out double3 aPath);
            // 엔진 추력 = 경로 가속도 − 중력
            double3 g = GravityIntegrator.Acceleration(_shipPos, _time, _system.Bodies);
            double3 thrust = aPath - g;
            _thrustTotal = thrust;
            _gravityCompensation = math.length(g);
            double thrustMag = math.length(thrust);
            _throttle = (float)math.saturate(thrustMag / TorchAcceleration);
            if (thrustMag > 1e-6) AlignUpright(thrust);
            _deltaVUsed += thrustMag * simDt;
            _res.Add(Resource.Antimatter, -_res.TotalMass * (1 - Math.Exp(-thrustMag * simDt / Constants.SpeedOfLight)));
            if (_time >= _autopilot.EndTime && !IsClient)
            {
                _autopilot.Evaluate(_autopilot.EndTime, out _shipPos, out _shipVel, out _);
                ShowMessage($"Arrived: {_autopilot.Target.Name} orbit at {FormatDistance(_autopilot.OrbitRadius - _autopilot.Target.Radius)} altitude");
                _autopilot = null;
                _throttle = 0;
                _attitude.Mode = SasMode.Prograde;
                _warpIndex = 0;
            }
        }

        private void ToggleMap()
        {
            if (_map.IsOpen) { _map.Close(); _cam.enabled = true; }
            else { _map.Open(_currentStar, ObserverParsec, _system); _cam.enabled = false; }
        }

        // ================= 매 프레임 =================

        private void ReadCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-landed": _startLanded = true; continue;
                    case "-map": _startMap = true; continue;
                    case "-visit": _startVisit = true; continue;
                    case "-rich": _startRich = true; continue;
                    case "-build": _buildMenu = true; continue;
                    case "-drill": _drilling = true; continue;
                }
                if (i + 1 >= args.Length) break;
                if (args[i] == "-landon") { _startLandOn = args[i + 1]; continue; }
                if (args[i] == "-autopilot") { _startAutopilot = args[i + 1]; continue; }
                if (!double.TryParse(args[i + 1], System.Globalization.NumberStyles.Float,
                                     System.Globalization.CultureInfo.InvariantCulture, out double v)) continue;
                switch (args[i])
                {
                    case "-altitude": startAltitudeKm = v; break;
                    case "-hover": _startHoverKm = v; break;
                    case "-cruise": _startCruise = v; break;
                    case "-progress": _startProgress = v; break;
                    case "-throttle": _startThrottle = v; break;
                    case "-mapmode": _startMapMode = (int)v; break;
                    case "-mapselect": _startMapSelect = (int)v; break;
                    case "-yaw": _yaw = (float)v; break;
                    case "-pitch": _pitch = (float)v; break;
                    case "-zoom": _camDistance = (float)v; break;
                }
            }
        }

        private void Update()
        {
            NetReceive();
            if (MenuBlocksWorld) { UpdateAudio(); return; } // 메인 메뉴·접속 중: 세계 정지

            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (_map.IsOpen) ToggleMap();
                else if (_buildMenu) _buildMenu = false;
                else if (_storageOpen) _storageOpen = false;
                else _menu = _menu == Menu.Pause ? Menu.None : Menu.Pause;
            }
            if (kb != null && kb.mKey.wasPressedThisFrame && _menu == Menu.None) ToggleMap();

            Vector3 pilot = Vector3.zero;
            _rcsInput = Vector3.zero;
            if (_map.IsOpen) _map.Update();
            else if (_menu == Menu.None && !_gameOver && !_won && !Me.Down)
            {
                HudKeys(kb);
                HandleGameInput(kb);   // 선원 일 (갈고리·드릴): 걷는 중이든 조종 중이든
                if (!_seated) HotbarInput(kb, Mouse.current);
                PingInput(Mouse.current);
                if (_seated)
                {
                    if (kb != null && kb.vKey.wasPressedThisFrame) StandUp();
                    else pilot = HandleInput();
                }
                else UpdateWalker(kb, Mouse.current);
            }
            _pilotAttitude = pilot;
            CheckRevive();
            SendAvatar();

            // 호스트: 조종사가 다른 사람이면 그 사람이 보낸 입력을 쓴다 (1초 넘게 끊기면 자세·RCS는 0)
            if (!IsClient)
            {
                if (IsLocalPilot) _rcsActive = _rcsInput;
                else
                {
                    bool fresh = Time.unscaledTime - _remoteInputTime < 1f;
                    pilot = fresh ? _remoteAttitude : Vector3.zero;
                    _rcsActive = fresh ? _remoteRcs : Vector3.zero;
                    _throttle = _remoteThrottle;
                }
            }
            else if (IsLocalPilot)
            {
                if (_cmdTest) _rcsInput = new Vector3(0, 0, 1); // 테스트: 조종을 넘겨받으면 RCS 전진
                _rcsActive = _rcsInput;
            }

            // 혼자 하는 중에 일시정지 메뉴를 열면 세계도 멈춘다 (다른 사람이 있으면 계속 흐른다)
            bool solo = _net == null || _players.Count <= 1;
            bool frozen = _gameOver || _won || (_menu == Menu.Pause && solo && !IsClient);
            double dt = frozen ? 0 : Time.deltaTime * WarpLevels[_warpIndex];
            _gravityCompensation = 0;
            _attitude.SetMass((float)_res.TotalMass, ShipModel.BoundingSize);
            if (_cruise != null) CruiseStep(dt);
            else if (_autopilot != null)
            {
                double before = _time;
                AutopilotStep(dt);
                _properTime += _time - before; // 항성계 안 속도(<0.01c)의 시간 지연은 10⁻⁴ 이하라 무시
            }
            else
            {
                UpdateAttitude(pilot, dt);
                double before = _time;
                Simulate(dt);
                _properTime += _time - before;
            }
            // 자원·잔해·목표는 호스트만 계산 (참가자는 스냅샷으로 받는다)
            if (!IsClient) { GameStep(dt); HazardStep(frozen ? 0 : Time.unscaledDeltaTime, dt); DroneStep(frozen ? 0 : Time.unscaledDeltaTime); CoopStep(); }
            else
            {
                // 참가자: 화면 표시용 환경(햇빛·착륙지 정보)과 목표 목록만 직접 계산
                _debris.Extrapolate(Time.deltaTime);
                _env = BuildEnvironment();
                UpdateObjectives(_system.FindDominantBody(_shipPos, _time));
            }
            NetSendAndAutosave();
            TutorialUpdate();
            UpdateAudio();
            UpdateSky();
        }

        /// <summary>SAS가 추력축을 맞출 방향 (유니티 월드)</summary>
        private Vector3? SasTarget()
        {
            var reference = _system.FindDominantBody(_shipPos, _time);
            reference.GetState(_time, out double3 rp, out double3 rv);
            double3 rel = _shipPos - rp, relV = _shipVel - rv;
            double3 dir;
            switch (_attitude.Mode)
            {
                case SasMode.Prograde: dir = relV; break;
                case SasMode.Retrograde: dir = -relV; break;
                case SasMode.RadialOut: dir = rel; break;
                case SasMode.RadialIn: dir = -rel; break;
                case SasMode.Normal: dir = math.cross(rel, relV); break;
                case SasMode.AntiNormal: dir = -math.cross(rel, relV); break;
                case SasMode.SurfaceRetrograde:
                    double3 ground = relV - reference.RotationalVelocity(rel);
                    // 거의 멈췄으면 똑바로 서서(위로) 착지
                    dir = math.length(ground) > 2 ? -ground : rel;
                    break;
                default: return null;
            }
            return math.lengthsq(dir) > 1e-12 ? WorldSpace.ToUnity(math.normalize(dir)) : (Vector3?)null;
        }

        private void UpdateAttitude(Vector3 pilot, double simDt)
        {
            if (_landedOn != null) return; // 착륙 중에는 지면에 고정 (Simulate에서 정렬)
            if (WarpLevels[_warpIndex] > 10)
            {
                _attitude.SnapForWarp(SasTarget());
                return;
            }
            var target = SasTarget();
            double remaining = simDt;
            while (remaining > 1e-6)
            {
                float step = (float)Math.Min(remaining, 0.02);
                _attitude.Step(step, pilot, target);
                remaining -= step;
            }
        }

        private void LateUpdate()
        {
            SelfTestLateUpdate();
            double3 focus = _shipPos;
            WorldSpace.Origin = focus;

            SetSystemHidden(math.length(_shipPos) > HideSystemDistance);
            if (!_systemHidden)
            {
                foreach (var kv in _visuals)
                {
                    WorldSpace.Place(kv.Value, kv.Key.GetPosition(_time), kv.Key.Radius);
                    kv.Value.rotation = BodyRotation(kv.Key);
                }
                foreach (var (body, t, radius) in _cloudShells)
                {
                    WorldSpace.Place(t, body.GetPosition(_time), body.Radius, radius);
                    t.rotation = BodyRotation(body);
                }
                foreach (var (body, t, radius) in _atmospheres)
                {
                    double3 bp = body.GetPosition(_time);
                    WorldSpace.Place(t, bp, body.Radius, radius);
                    bool inside = math.distance(focus, bp) < radius * 1.001;
                    t.GetComponent<MeshRenderer>().sharedMaterial.SetFloat(CullId, (float)(inside ? CullMode.Front : CullMode.Back));
                }
            }

            // 우주선 모델 (원점 = 우주선)
            _model.Root.SetPositionAndRotation(Vector3.zero, _attitude.Rotation);
            _model.SetThrottle(_res.Amount[Resource.Hydrogen] > 0 || _cruise != null || _autopilot != null ? _throttle : 0, Time.time);
            _model.Sync(_res);
            _model.SetRcs(_rcsActive);
            UpdateCrewModels();
            UpdateCursor();
            DrawGhost();
            _debris.Render(focus, Time.deltaTime);
            RenderHook(focus);
            RenderLifelines();
            RenderDrone();

            // 카메라: 기준 천체 반대쪽이 "위"인 국소 수평 좌표계에서 우주선 주위를 돈다
            var reference = _system.FindDominantBody(_shipPos, _time);
            reference.GetState(_time, out double3 refPos, out double3 refVel);
            double3 refRel = _shipPos - refPos;
            Vector3 up = WorldSpace.ToUnity(math.normalize(refRel));
            double3 groundVel = _shipVel - refVel - reference.RotationalVelocity(refRel);
            Vector3 fwd = Vector3.ProjectOnPlane(WorldSpace.ToUnity(math.normalizesafe(groundVel)), up);
            if (fwd.sqrMagnitude < 1e-6f || _landedOn != null)
                fwd = Vector3.ProjectOnPlane(_attitude.Rotation * Vector3.forward, up);
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.ProjectOnPlane(Vector3.forward, up);
            var localFrame = Quaternion.LookRotation(fwd.normalized, up);
            var rot = localFrame * Quaternion.Euler(_pitch, _yaw, 0);
            Vector3 camPos = rot * new Vector3(0, 0, -_camDistance);
            camPos = KeepCameraAboveGround(reference, refPos, camPos);
            if (PlaceFirstPersonCamera()) camPos = _cam.transform.position;
            else
            {
                _cam.transform.SetPositionAndRotation(camPos, rot);
                _sky.position = camPos;
            }

            Vector3 beta = _cruise != null && _beta > 1e-6 ? WorldSpace.ToUnity(math.normalize(_shipVel)) * (float)_beta : Vector3.zero;
            Shader.SetGlobalVector(ShipBetaId, beta);

            double3 starPos = _system.Bodies[0].GetPosition(_time);
            double3 sunDir = math.normalize(starPos - focus);
            _sunLight.transform.rotation = Quaternion.LookRotation(WorldSpace.ToUnity(-sunDir));

            double sunElevation = math.dot(sunDir, math.normalize(refRel));
            double airAbove = reference.AtmosphereDensity > 0
                ? reference.AtmosphereDensityAt(math.length(refRel) - reference.Radius) / reference.AtmosphereDensity : 0;
            double daylight = math.saturate((sunElevation + 0.1) / 0.2) * math.saturate(airAbove * 50);
            Shader.SetGlobalFloat(SkyVisibilityId, (float)(1.0 - daylight * 0.97));

            if (_systemHidden) return;
            double3 camWorld = focus + WorldSpace.FromUnity(camPos);
            foreach (var kv in _terrains)
            {
                var body = kv.Key;
                body.GetState(_time, out double3 bp, out _);
                body.GetAxes(_time, out double3 ax, out double3 ay, out double3 az);
                double s = WorldSpace.ScaleFactor(bp, body.Radius);
                double3 camLocal = body.ToBodyFixed(camWorld - bp, _time);
                kv.Value.Update(camLocal,
                    local => WorldSpace.ToUnity((bp + local.x * ax + local.y * ay + local.z * az - WorldSpace.Origin) * s),
                    WorldSpace.ToUnityRotation(ay, az), (float)s);
            }
        }

        private Vector3 KeepCameraAboveGround(CelestialBody body, double3 bodyPos, Vector3 camPos)
        {
            if (body.Terrain == null) return camPos;
            double3 world = _shipPos + WorldSpace.FromUnity(camPos);
            double3 local = body.ToBodyFixed(world - bodyPos, _time);
            double r = math.length(local);
            double minR = body.SurfaceRadius(local / r) + 3.0;
            if (r >= minR) return camPos;
            double3 fixedWorld = bodyPos + body.FromBodyFixed(local / r * minR, _time);
            return WorldSpace.ToUnity(fixedWorld - _shipPos);
        }

        private Quaternion BodyRotation(CelestialBody body)
        {
            body.GetAxes(_time, out _, out double3 y, out double3 z);
            return WorldSpace.ToUnityRotation(y, z);
        }

        /// <summary>입력 처리. 반환값 = 자세 조종 입력 (x 피치, y 요, z 롤)</summary>
        private Vector3 HandleInput()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null) return Vector3.zero;

            int maxWarp = _cruise != null ? WarpLevels.Length - 1 : MaxSystemWarpIndex;
            bool helm = IsLocalPilot && _seated;
            void NeedHelm() => LocalMessage(Loc.F("{0} has the helm. Sit in the cockpit (E) to take it.", NameOf(_helmId)));
            if (kb.periodKey.wasPressedThisFrame) { if (helm) Issue(new Command { Type = Cmd.SetWarp, I0 = Math.Min(_warpIndex + 1, maxWarp) }); else NeedHelm(); }
            if (kb.commaKey.wasPressedThisFrame) { if (helm) Issue(new Command { Type = Cmd.SetWarp, I0 = Math.Max(_warpIndex - 1, 0) }); else NeedHelm(); }

            if (mouse != null)
            {
                if (mouse.rightButton.isPressed)
                {
                    Vector2 d = mouse.delta.ReadValue();
                    _yaw += d.x * 0.2f;
                    _pitch = Mathf.Clamp(_pitch - d.y * 0.2f, -89f, 89f);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f) _camDistance = Mathf.Clamp(_camDistance * (scroll > 0 ? 0.85f : 1.15f), 12f, 20000f);
            }

            // 목표 천체 선택 / 자동 조종
            if (kb.leftBracketKey.wasPressedThisFrame) { if (helm) Issue(new Command { Type = Cmd.SetTarget, I0 = _targetIndex - 1 }); else NeedHelm(); }
            if (kb.rightBracketKey.wasPressedThisFrame) { if (helm) Issue(new Command { Type = Cmd.SetTarget, I0 = _targetIndex + 1 }); else NeedHelm(); }
            if (kb.gKey.wasPressedThisFrame) { if (helm) Issue(new Command { Type = Cmd.ToggleAutopilot, I0 = _targetIndex }); else NeedHelm(); }
            if (_cruise != null || _autopilot != null || !helm) return Vector3.zero;

            // SAS
            if (kb.tKey.wasPressedThisFrame) Issue(new Command { Type = Cmd.SetSas, I0 = (int)(_attitude.Mode == SasMode.Off ? SasMode.Stability : SasMode.Off) });
            var modes = new[] { (kb.digit1Key, SasMode.Stability), (kb.digit2Key, SasMode.Prograde), (kb.digit3Key, SasMode.Retrograde),
                                (kb.digit4Key, SasMode.RadialOut), (kb.digit5Key, SasMode.RadialIn), (kb.digit6Key, SasMode.Normal),
                                (kb.digit7Key, SasMode.AntiNormal), (kb.digit8Key, SasMode.SurfaceRetrograde) };
            foreach (var (key, mode) in modes) if (key.wasPressedThisFrame) Issue(new Command { Type = Cmd.SetSas, I0 = (int)mode });

            // RCS 이동 (우주선 좌표): I/K 앞뒤, J/L 좌우, U/O 위아래. 고배속에서는 꺼진다
            if (WarpLevels[_warpIndex] <= 10)
            {
                if (kb.iKey.isPressed) _rcsInput.z += 1;
                if (kb.kKey.isPressed) _rcsInput.z -= 1;
                if (kb.lKey.isPressed) _rcsInput.x += 1;
                if (kb.jKey.isPressed) _rcsInput.x -= 1;
                if (kb.uKey.isPressed) _rcsInput.y += 1;
                if (kb.oKey.isPressed) _rcsInput.y -= 1;
                _rcsInput = Vector3.ClampMagnitude(_rcsInput, 1f);
            }

            // 스로틀 (고배속에서는 엔진 정지)
            if (WarpLevels[_warpIndex] > 10) _throttle = 0;
            else
            {
                float rate = 0.6f * Time.unscaledDeltaTime;
                if (kb.leftShiftKey.isPressed) _throttle = Mathf.Clamp01(_throttle + rate);
                if (kb.leftCtrlKey.isPressed) _throttle = Mathf.Clamp01(_throttle - rate);
                if (kb.zKey.wasPressedThisFrame) _throttle = 1;
                if (kb.xKey.wasPressedThisFrame) _throttle = 0;
            }

            // 자세: W/S 앞뒤로 기울기(피치), A/D 좌우 기울기(롤), Q/E 회전(요)
            Vector3 pilot = Vector3.zero;
            if (kb.wKey.isPressed) pilot.x += 1;
            if (kb.sKey.isPressed) pilot.x -= 1;
            if (kb.aKey.isPressed) pilot.z += 1;
            if (kb.dKey.isPressed) pilot.z -= 1;
            if (kb.qKey.isPressed) pilot.y -= 1;
            if (kb.eKey.isPressed) pilot.y += 1;
            return pilot;
        }

        private double3 ExtraAcceleration(double3 r, double3 v, double t)
        {
            double3 a = _thrust;
            foreach (var b in _system.Bodies)
                if (b.AtmosphereDensity > 0)
                    a += GravityIntegrator.Drag(r, v, t, b, ballisticCoefficient, out _, out _);
            return a;
        }

        private double ChooseTimeStep()
        {
            double dt = GravityIntegrator.SuggestTimeStep(_shipPos, _time, _system.Bodies);
            if (math.lengthsq(_thrust) > 0) dt = Math.Min(dt, 0.1);
            foreach (var b in _system.Bodies)
            {
                b.GetState(_time, out double3 bp, out double3 bv);
                double3 rel = _shipPos - bp;
                double dist = math.length(rel);
                double altitude = dist - b.Radius;
                if (b.AtmosphereDensity > 0)
                {
                    GravityIntegrator.Drag(_shipPos, _shipVel, _time, b, ballisticCoefficient, out double rho, out double3 vAir);
                    if (rho > 0) dt = Math.Min(dt, 0.2 * ballisticCoefficient / (rho * Math.Max(math.length(vAir), 1.0)));
                }
                if (altitude < 100e3)
                {
                    double3 vGround = _shipVel - bv - b.RotationalVelocity(rel);
                    double agl = Math.Max(dist - ShipModel.LegHeight - b.SurfaceRadius(b.ToBodyFixed(rel, _time) / dist), 1.0);
                    dt = Math.Min(dt, Math.Max(0.002, 0.1 * agl / Math.Max(math.length(vGround), 1e-3)));
                }
            }
            return dt;
        }

        private void Simulate(double simDt)
        {
            _warpLimited = false;
            double remaining = simDt;
            int steps = 0;
            GravityIntegrator.ExtraAcceleration extra = ExtraAcceleration;
            // 추력 가속도 = F/m (연료를 쓸수록 가벼워져 가속도가 커진다). 연료가 없으면 0
            double thrustAccel = _res.Amount[Resource.Hydrogen] > 0 ? ShipSystems.MainEngineThrust / _res.TotalMass * _throttle : 0;
            _thrust = WorldSpace.FromUnity(_attitude.ThrustAxis) * thrustAccel;

            while (remaining > 0)
            {
                if (_landedOn != null)
                {
                    double tNext = _time + remaining;
                    _landedOn.GetState(tNext, out double3 bp, out double3 bv);
                    double3 rel = _landedOn.FromBodyFixed(_landedOffset, tNext);
                    double3 n = math.normalize(rel);
                    _shipVel = bv + _landedOn.RotationalVelocity(rel);
                    AlignUpright(rel);
                    _thrust = WorldSpace.FromUnity(_attitude.ThrustAxis) * thrustAccel;
                    if (math.dot(_thrust, n) > _landedOn.SurfaceGravity * 1.02)
                    {
                        _landedOn = null;
                        _shipPos = bp + rel + n * 0.3;
                        ShowMessage("Liftoff");
                    }
                    else
                    {
                        _shipPos = bp + rel;
                        _time = tNext;
                        _airDensity = _landedOn.AtmosphereDensityAt(0);
                        _dynamicPressure = 0;
                        return;
                    }
                }

                if (steps++ >= MaxSubstepsPerFrame) { _warpLimited = true; return; }

                double dt = Math.Min(remaining, ChooseTimeStep());
                double burn = _res.BurnMainEngine(_throttle, dt);
                thrustAccel = ShipSystems.MainEngineThrust / _res.TotalMass * burn;
                _thrust = WorldSpace.FromUnity(_attitude.ThrustAxis) * thrustAccel;
                if (_rcsActive.sqrMagnitude > 1e-4f && WarpLevels[_warpIndex] <= 10)
                {
                    double rcs = _res.BurnRcs(_rcsActive.magnitude, dt);
                    double3 dir = WorldSpace.FromUnity((_attitude.Rotation * _rcsActive).normalized);
                    _thrust += dir * (ShipSystems.RcsThrust / _res.TotalMass * rcs);
                }
                _thrustTotal = _thrust;
                GravityIntegrator.Step(ref _shipPos, ref _shipVel, _time, dt, _system.Bodies, extra);
                _time += dt;
                remaining -= dt;
                _deltaVUsed += thrustAccel * dt;

                // 착지 판정: 착륙 다리 바닥이 지형에 닿으면
                foreach (var b in _system.Bodies)
                {
                    b.GetState(_time, out double3 bp, out double3 bv);
                    double3 off = _shipPos - bp;
                    double maxR = b.Radius + (b.Terrain?.MaxHeight ?? 0) + ShipModel.LegHeight;
                    if (math.lengthsq(off) > maxR * maxR) continue;
                    double3 local = b.ToBodyFixed(off, _time);
                    double3 dir = math.normalize(local);
                    double contactR = b.SurfaceRadius(dir) + ShipModel.LegHeight;
                    if (math.length(local) < contactR)
                    {
                        double3 surfaceVel = bv + b.RotationalVelocity(off);
                        _touchdownSpeed = math.length(_shipVel - surfaceVel);
                        _touchdownTilt = Vector3.Angle(_attitude.ThrustAxis, WorldSpace.ToUnity(math.normalize(off)));
                        _landedOn = b;
                        _landedOffset = dir * contactR;
                        _shipPos = bp + b.FromBodyFixed(_landedOffset, _time);
                        _shipVel = surfaceVel;
                        _attitude.AngularVelocity = Vector3.zero;
                        bool crashed = _touchdownSpeed > 12 || _touchdownTilt > 30;
                        ShowMessage(crashed ? $"CRASH on {b.Name}: {_touchdownSpeed:N1} m/s, tilt {_touchdownTilt:N0}°"
                                            : $"Touchdown on {b.Name}: {_touchdownSpeed:N1} m/s, tilt {_touchdownTilt:N0}°");
                        if (crashed) Sfx(SoundId.Crash);
                        if (crashed && !IsClient)
                        {
                            // 충격: 12 m/s 초과분에 비례 (약 50 m/s면 치명적). 넘어지면(기울기) 추가 피해. 60 m/s를 넘으면 뗏목이 부서진다
                            double damage = Math.Max(0, _touchdownSpeed - 12) / 40 + (_touchdownTilt > 30 ? 0.3 : 0);
                            CrashDamage(damage, b.Name, _touchdownSpeed);
                        }
                        break;
                    }
                }
            }

            _airDensity = 0;
            _dynamicPressure = 0;
            foreach (var b in _system.Bodies)
            {
                if (b.AtmosphereDensity <= 0) continue;
                GravityIntegrator.Drag(_shipPos, _shipVel, _time, b, ballisticCoefficient, out double rho, out double3 vAir);
                if (rho <= _airDensity) continue;
                _airDensity = rho;
                _dynamicPressure = 0.5 * rho * math.lengthsq(vAir);
            }
            _maxDynamicPressure = Math.Max(_maxDynamicPressure, _dynamicPressure);
        }

        // ================= HUD =================

        private void OnGUI()
        {
            EnsureUiFont();
            var baseStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = false };
            baseStyle.normal.textColor = Color.white;
            if (MenuBlocksWorld) { DrawMenus(baseStyle); return; }
            if (_map.IsOpen) { _map.OnGUI(); return; }

            _fps = Mathf.Lerp(_fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);
            if (_menu == Menu.Pause || _menu == Menu.Settings) { DrawMenus(baseStyle); return; } // 메뉴가 열리면 HUD는 숨긴다
            DrawHud(baseStyle);
            DrawBuildMenu(baseStyle);
            DrawInventory(baseStyle);
            DrawTutorial(baseStyle);
            DrawDownScreen(baseStyle);
            DrawEndScreen(baseStyle);
            DrawCrewLabels(baseStyle);
            DrawMenus(baseStyle);
        }

        private string CruiseText()
        {
            double remainingM = _cruise.Distance - math.distance(_cruise.Start, _shipPos);
            double remainingCoord = _cruise.EndTime - _time;
            double remainingProper = _cruise.TotalProperTime - (_properTime - _cruiseProperStart);
            bool decelerating = _time - _cruise.StartTime > _cruise.HalfCoordinateTime;
            string dest = _cruiseBodyIndex > 0 ? Loc.F("{0} (then planet {1})", _cruiseTarget.Name, (char)('a' + _cruiseBodyIndex)) : _cruiseTarget.Name;
            return
                Loc.F("INTERSTELLAR CRUISE → {0}", dest) + "\n" +
                $"{Loc.Label("Drive")}{_cruise.Acceleration / TorchAcceleration:0.###} g {Loc.T(decelerating ? "decelerating (flipped)" : "accelerating")}" +
                "   " + Loc.F("+ gravity comp. {0} m/s²", _gravityCompensation.ToString("G2")) + "\n" +
                $"{Loc.Label("Speed")}{_beta:N6} c   ({_beta * Constants.SpeedOfLight / 1000:N0} km/s)\n" +
                $"{Loc.Label("Lorentz γ")}{_gamma:N4}   " + Loc.F("(ship clock runs {0} of galaxy rate)", (1 / _gamma).ToString("P1")) + "\n" +
                $"{Loc.Label("Distance")}" + Loc.F("{0} ly to go   (of {1} ly)", (remainingM / Constants.LightYear).ToString("N4"), (_cruise.Distance / Constants.LightYear).ToString("N3")) + "\n" +
                $"{Loc.Label("ETA")}" + Loc.F("ship {0} yr  /  galaxy {1} yr", (remainingProper / Constants.JulianYear).ToString("N3"), (remainingCoord / Constants.JulianYear).ToString("N3")) + "\n" +
                Loc.T("Ahead: blue-shifted & crowded (aberration). Behind: red & faint.") + "\n";
        }

        private string FlightText()
        {
            var reference = _system.FindDominantBody(_shipPos, _time);
            reference.GetState(_time, out double3 rp, out double3 rv);
            double3 rel = _shipPos - rp;
            double3 relV = _shipVel - rv;
            double altitude = math.length(rel) - reference.Radius;
            var orbit = Kepler.FromStateVectors(rel, relV, reference.GM, _time);
            double3 gVec = GravityIntegrator.Acceleration(_shipPos, _time, _system.Bodies);
            double g = math.length(gVec);

            double3 local = reference.ToBodyFixed(rel, _time);
            double lat = math.degrees(math.asin(local.z / math.length(local)));
            double lon = math.degrees(math.atan2(local.y, local.x));
            double agl = math.length(local) - ShipModel.LegHeight - reference.SurfaceRadius(math.normalize(local));
            double3 groundV = relV - reference.RotationalVelocity(rel);
            double vertical = math.dot(groundV, math.normalize(rel));
            double terrainHeight = reference.Terrain?.Height(math.normalize(local)) ?? 0;
            double twr = g > 1e-6 ? ShipSystems.MainEngineThrust / _res.TotalMass / g : 0;

            string status = _landedOn == null ? ""
                : (_touchdownSpeed > 12 || _touchdownTilt > 30) ? "  " + Loc.F("[CRASHED {0} m/s]", _touchdownSpeed.ToString("N0")) : "  " + Loc.T("[LANDED]");
            var target = _system.Bodies[_targetIndex];
            double targetDist = math.distance(target.GetPosition(_time), _shipPos) - target.Radius;

            string s = $"{Loc.Label("Reference")}{reference.Name}{status}\n";
            if (!reference.IsStar)
            {
                s += $"{Loc.Label("Body")}g {reference.SurfaceGravity:N2} m/s²   T {reference.Temperature:N0} K" +
                     (reference.AtmosphereDensity > 0 ? "   " + Loc.F("air {0} kg/m³", reference.AtmosphereDensity.ToString("G3")) + "\n" : "   " + Loc.T("no atmosphere") + "\n");
                s += $"{Loc.Label("Position")}{Math.Abs(lat):N2}°{(lat >= 0 ? "N" : "S")} {Math.Abs(lon):N2}°{(lon >= 0 ? "E" : "W")}" +
                     "   " + (terrainHeight >= 0 || reference.Terrain?.HasOcean != true ? Loc.F("ground {0} m", terrainHeight.ToString("N0")) : Loc.F("sea (depth {0} m)", (-terrainHeight).ToString("N0"))) + "\n";
                s += $"{Loc.Label("Altitude")}{FormatDistance(altitude)}   " + Loc.F("(above ground {0})", FormatDistance(agl)) + "\n";
                s += $"{Loc.Label("Speed")}{math.length(relV):N1} m/s   " + Loc.F("ground {0} m/s   vertical {1} m/s", math.length(groundV).ToString("N1"), vertical.ToString("+0.0;-0.0")) + "\n";
            }
            else
            {
                s += $"{Loc.Label("Distance")}" + Loc.F("{0} from star", FormatDistance(math.length(rel))) + $"\n{Loc.Label("Speed")}{math.length(relV):N1} m/s\n";
            }
            s += $"{Loc.Label("Gravity")}{g:N3} m/s²" + (_airDensity > 1e-9 ? "   " + Loc.F("air {0} kg/m³", _airDensity.ToString("G3")) + $"  q {_dynamicPressure / 1000:N2} kPa\n" : "\n");
            s += $"{Loc.Label("Orbit")}Pe {FormatDistance(orbit.Periapsis - reference.Radius)}  Ap {(orbit.IsBound ? FormatDistance(orbit.Apoapsis - reference.Radius) : Loc.T("escape"))}" +
                 $"  T {(orbit.IsBound ? FormatDuration(orbit.Period) : "-")}\n\n";

            if (_autopilot != null)
            {
                double left = _autopilot.EndTime - _time;
                s += Loc.F("AUTOPILOT → {0}   {1} left", _autopilot.Target.Name, FormatDuration(left)) + "\n" +
                     Loc.F("Torch drive  {0}% of 1 g   (gravity comp. {1} m/s²)", (_throttle * 100).ToString("N0"), _gravityCompensation.ToString("N3")) + "\n";
            }
            else
            {
                s += $"{Loc.Label("Throttle")}{_throttle * 100:N0}%   ({ShipSystems.MainEngineThrust / _res.TotalMass * _throttle:N1} m/s², TWR {twr * _throttle:N2} / max {twr:N2})\n" +
                     $"{Loc.Label("SAS")}{Loc.T(_attitude.Mode.ToString())}   " + Loc.F("tilt {0}° from vertical", Vector3.Angle(_attitude.ThrustAxis, WorldSpace.ToUnity(math.normalize(rel))).ToString("N0")) + "\n";
            }
            s += $"{Loc.Label("Δv used")}{_deltaVUsed:N0} m/s\n";
            s += $"{Loc.Label("Target")}{target.Name}  {(target == reference ? Loc.T("(here)") : FormatDistance(targetDist))}   " + Loc.T("[G] fly there") + "\n";
            if (_terrains.TryGetValue(reference, out var tr))
                s += $"{Loc.Label("Terrain LOD")}" + Loc.F("{0} chunks, depth {1}, building {2}", tr.DrawnChunks, tr.MaxDrawnDepth, tr.PendingBuilds) + "\n";
            return s;
        }

        private static string FormatDistance(double m)
        {
            double a = Math.Abs(m);
            if (a < 1e4) return $"{m:N0} m";
            if (a < 1e9) return $"{m / 1e3:N1} km";
            return $"{m / Constants.AU:N4} AU";
        }

        private static string FormatDuration(double s)
        {
            if (s < 3600 * 48) return TimeSpan.FromSeconds(Math.Max(s, 0)).ToString(@"hh\:mm\:ss");
            if (s < Constants.JulianYear * 2) return $"{s / Constants.Day:N2} days";
            return $"{s / Constants.JulianYear:N2} years";
        }

        private void OnDestroy()
        {
            OnDestroyNet();
            foreach (var t in _terrains.Values) t.Dispose();
        }
    }
}
