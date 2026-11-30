using System;
using System.Collections.Generic;
using System.Text;
using ProperTime.Core;
using ProperTime.Physics;
using ProperTime.Universe;
using ProperTime.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ProperTime.Demo
{
    public enum MapMode { Local, Region, Galaxy }

    /// <summary>
    /// 은하 지도. Tab으로 세 단계 전환:
    ///   Local  : 반경 15 pc (49 광년)의 모든 별
    ///   Region : 반경 150 pc (490 광년)의 밝은 별 (광도 3 L☉ 이상 + 거성)
    ///   Galaxy : 은하 전체 (밀도 모델에서 뽑은 점 구름) — 현재 위치 표시
    /// 좌표: 은하 좌표계 (은하면 = 수평, +x = 은하 중심 방향).
    /// 조작: 오른쪽 드래그 회전, 휠 줌, 왼쪽 클릭 선택, F 초점, Tab 단계, M/Esc 닫기.
    /// </summary>
    public sealed class GalaxyMap
    {
        public const int Layer = 31;
        public const double LocalRadius = 15, RegionRadius = 150;
        public const double CruiseAcceleration = 9.80665; // 1 g

        private readonly GalaxyModel _galaxy;
        private readonly Material _pointMaterial;
        private readonly Camera _cam;
        private readonly GameObject _root;
        private readonly MeshFilter _starsFilter, _overlayFilter;

        private List<StarRef> _stars = new List<StarRef>();
        private readonly Dictionary<int, PlanetData[]> _planetCache = new Dictionary<int, PlanetData[]>();
        private StarRef _current;
        private double3 _observerPc;
        private PlanetarySystem _currentSystem;
        private int _selected = -1, _hovered = -1;
        private float _yaw = 30, _pitch = 35, _distance = 30;
        private Vector3 _focus;
        private readonly List<int> _labelled = new List<int>();
        private readonly List<Rect> _placedLabels = new List<Rect>();
        private Vector2 _panelScroll;

        public MapMode Mode { get; private set; } = MapMode.Local;
        public bool IsOpen { get; private set; }
        /// <summary>(목적지 별, 천체 번호: 0 = 별 자체, 1.. = 행성) 여행 요청</summary>
        public Action<StarRef, int, double> TravelRequested;
        /// <summary>항성 간 항해 견적 (거리 m, 가속도 m/s²) → 설명 문자열, 연료 충분 여부</summary>
        public delegate string QuoteFunction(double distanceMeters, double acceleration, out bool feasible);
        public QuoteFunction Quote;
        private double _accelG = 0.1;

        private double Scale => Mode == MapMode.Galaxy ? 100.0 : 1.0; // 지도 1 유닛 = 몇 pc

        public GalaxyMap(GalaxyModel galaxy, Material pointMaterial)
        {
            _galaxy = galaxy;
            _pointMaterial = pointMaterial;

            var camGo = new GameObject("Galaxy Map Camera");
            _cam = camGo.AddComponent<Camera>();
            _cam.cullingMask = 1 << Layer;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.005f, 0.006f, 0.012f);
            _cam.fieldOfView = 50;
            _cam.nearClipPlane = 0.01f;
            _cam.farClipPlane = 5000;
            _cam.depth = 10;
            _cam.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            _cam.enabled = false;

            _root = new GameObject("Galaxy Map") { layer = Layer };
            _starsFilter = CreateLayerObject("Map Stars");
            _overlayFilter = CreateLayerObject("Map Overlay");
            _root.SetActive(false);
        }

        private MeshFilter CreateLayerObject(string name)
        {
            var go = new GameObject(name) { layer = Layer };
            go.transform.SetParent(_root.transform, false);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _pointMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            return mf;
        }

        /// <summary>은하 모델 좌표 → 지도 좌표 (은하면 수평)</summary>
        private Vector3 MapPosition(double3 parsec)
        {
            double3 d = (parsec - _observerPc) / Scale;
            // 태양 기준 은하 좌표: x = 은하 중심 방향, z = 은하 북극 → 유니티 (x, z, y)
            return new Vector3((float)-d.x, (float)d.z, (float)-d.y);
        }

        public void Open(in StarRef current, double3 observerParsec, PlanetarySystem currentSystem)
        {
            _current = current;
            _observerPc = observerParsec;
            _currentSystem = currentSystem;
            SetMode(MapMode.Local);
            _root.SetActive(true);
            _cam.enabled = true;
            IsOpen = true;
        }

        public void Close()
        {
            _root.SetActive(false);
            _cam.enabled = false;
            IsOpen = false;
        }

        public void SwitchMode(MapMode mode) { if (IsOpen) SetMode(mode); }

        /// <summary>테스트용: 현재 위치에서 n번째로 가까운 별(자기 자신 제외)을 선택</summary>
        public void SelectNearest(int n)
        {
            var order = new List<int>();
            for (int i = 0; i < _stars.Count; i++) if (!_stars[i].SameAs(_current)) order.Add(i);
            order.Sort((a, b) => math.distancesq(_stars[a].PositionParsec, _observerPc).CompareTo(math.distancesq(_stars[b].PositionParsec, _observerPc)));
            if (n < order.Count) { _selected = order[n]; BuildOverlay(); }
        }

        private void SetMode(MapMode mode)
        {
            Mode = mode;
            _planetCache.Clear();
            _focus = Vector3.zero;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            switch (mode)
            {
                case MapMode.Local:
                    _stars = StarCatalog.Query(_galaxy, _observerPc, LocalRadius);
                    _distance = 30;
                    break;
                case MapMode.Region:
                    _stars = StarCatalog.QueryParallel(_galaxy, _observerPc, RegionRadius,
                        s => (s.Luminosity >= 3 || s.IsGiant) && s.Stage != StellarStage.BlackHole);
                    _distance = 300;
                    break;
                default:
                    _stars = new List<StarRef>();
                    _distance = 450;
                    break;
            }
            var here = _current;
            _selected = _stars.FindIndex(s => s.SameAs(here));
            BuildStarMesh();
            BuildOverlay();
            Debug.Log($"[ProperTime] Map {mode}: {_stars.Count} stars ({sw.ElapsedMilliseconds} ms)");
        }

        private void BuildStarMesh()
        {
            var v = new List<Vector3>(); var c = new List<Color>(); var uv = new List<Vector2>(); var size = new List<Vector2>(); var idx = new List<int>();
            if (Mode == MapMode.Galaxy)
            {
                // 은하 밀도 모델에서 무작위로 점을 뽑는다 (기각 표집): 원반 + 팽대부의 실제 모양
                var rng = new DeterministicRandom(0x6A1A);
                int placed = 0;
                double maxDensity = GalaxyModel.StellarDensity(new double3(0, 0, 0));
                while (placed < 60000)
                {
                    var p = new double3(rng.Range(-25000, 25000), rng.Range(-25000, 25000), rng.Gaussian() * 500);
                    double dens = GalaxyModel.StellarDensity(p);
                    // 바깥 원반이 너무 비지 않게 밀도의 0.35제곱으로 표집 (보기 위한 강조)
                    if (rng.NextDouble() > Math.Pow(dens / maxDensity, 0.35)) continue;
                    double bulge = GalaxyModel.BulgeDensity(p) / dens;
                    var col = Color.Lerp(new Color(0.45f, 0.55f, 0.9f), new Color(1f, 0.8f, 0.5f), (float)bulge) * 0.35f;
                    AddPoint(v, c, uv, size, idx, MapPosition(p), 2f, col);
                    placed++;
                }
            }
            else
            {
                foreach (var s in _stars)
                {
                    var st = s.Star;
                    bool remnant = st.Stage == StellarStage.NeutronStar || st.Stage == StellarStage.BlackHole;
                    float px = remnant ? 3f : Mathf.Clamp(3.5f + 1.6f * Mathf.Log10((float)Math.Max(st.Luminosity, 1e-4)), 2f, 12f);
                    if (Mode == MapMode.Region) px *= 0.7f;
                    Color col = remnant
                        ? (st.Stage == StellarStage.BlackHole ? new Color(0.5f, 0.1f, 0.6f) : new Color(0.6f, 0.8f, 1f))
                        : StarfieldBuilder.TemperatureToColor(st.Temperature) * 1.6f;
                    AddPoint(v, c, uv, size, idx, MapPosition(s.PositionParsec), px, col);
                }
            }
            _starsFilter.sharedMesh = MakeMesh(v, c, uv, size, idx, "Map Stars");
        }

        private void BuildOverlay()
        {
            var v = new List<Vector3>(); var c = new List<Color>(); var uv = new List<Vector2>(); var size = new List<Vector2>(); var idx = new List<int>();
            var ringColor = new Color(0.12f, 0.16f, 0.22f);
            if (Mode == MapMode.Galaxy)
            {
                // 은하 중심 기준 5·10·15·20 kpc 고리 + 은하 중심 + 현재 위치
                Vector3 gc = MapPosition(double3.zero);
                foreach (float r in new[] { 50f, 100f, 150f, 200f })
                    for (int a = 0; a < 360; a += 1)
                        AddPoint(v, c, uv, size, idx, gc + new Vector3(Mathf.Cos(a * Mathf.Deg2Rad) * r, 0, Mathf.Sin(a * Mathf.Deg2Rad) * r), 2f, ringColor);
                AddPoint(v, c, uv, size, idx, gc, 10f, new Color(0.8f, 0.5f, 0.2f));
                AddPoint(v, c, uv, size, idx, Vector3.zero, 16f, new Color(0.1f, 0.9f, 0.3f));
                AddPoint(v, c, uv, size, idx, MapPosition(GalaxyModel.SunPositionParsec), 8f, new Color(1f, 0.9f, 0.4f));
            }
            else
            {
                float[] rings = Mode == MapMode.Local ? new[] { 5f, 10f, 15f } : new[] { 50f, 100f, 150f };
                foreach (float r in rings)
                    for (int a = 0; a < 360; a += 2)
                        AddPoint(v, c, uv, size, idx, new Vector3(Mathf.Cos(a * Mathf.Deg2Rad) * r, 0, Mathf.Sin(a * Mathf.Deg2Rad) * r), 2f, ringColor);
                for (float x = rings[0] * 0.2f; x <= rings[2] * 1.2f; x += rings[0] * 0.1f)
                    AddPoint(v, c, uv, size, idx, new Vector3(x, 0, 0), 2f, new Color(0.35f, 0.25f, 0.1f));
                AddPoint(v, c, uv, size, idx, Vector3.zero, 14f, new Color(0.1f, 0.6f, 0.2f));
                if (_selected >= 0)
                {
                    Vector3 target = MapPosition(_stars[_selected].PositionParsec);
                    for (int i = 1; i < 80; i++) AddPoint(v, c, uv, size, idx, Vector3.Lerp(Vector3.zero, target, i / 80f), 2.5f, new Color(0.1f, 0.5f, 0.6f));
                    AddPoint(v, c, uv, size, idx, target, 18f, new Color(0.15f, 0.5f, 0.6f));
                    for (int i = 0; i <= 20; i++) AddPoint(v, c, uv, size, idx, new Vector3(target.x, target.y * i / 20f, target.z), 1.5f, ringColor * 1.5f);
                }
            }
            _overlayFilter.sharedMesh = MakeMesh(v, c, uv, size, idx, "Map Overlay");
        }

        private static void AddPoint(List<Vector3> v, List<Color> c, List<Vector2> uv, List<Vector2> size, List<int> idx,
                                     Vector3 p, float px, Color color)
        {
            int b = v.Count;
            for (int k = 0; k < 4; k++) { v.Add(p); c.Add(color); size.Add(new Vector2(px, 0)); }
            uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
            idx.Add(b); idx.Add(b + 1); idx.Add(b + 2); idx.Add(b); idx.Add(b + 2); idx.Add(b + 3);
        }

        private static Mesh MakeMesh(List<Vector3> v, List<Color> c, List<Vector2> uv, List<Vector2> size, List<int> idx, string name)
        {
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetColors(c); m.SetUVs(0, uv); m.SetUVs(1, size); m.SetTriangles(idx, 0);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1000);
            return m;
        }

        public void Update()
        {
            if (!IsOpen) return;
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            if (kb != null && kb.tabKey.wasPressedThisFrame) SetMode((MapMode)(((int)Mode + 1) % 3));
            if (mouse != null)
            {
                Vector2 mp = mouse.position.ReadValue();
                bool overPanel = _selected >= 0 && mp.x > Screen.width - 460;
                if (mouse.rightButton.isPressed)
                {
                    Vector2 d = mouse.delta.ReadValue();
                    _yaw += d.x * 0.25f;
                    _pitch = Mathf.Clamp(_pitch - d.y * 0.25f, -89f, 89f);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f && !overPanel) _distance = Mathf.Clamp(_distance * (scroll > 0 ? 0.88f : 1.12f), 0.5f, 1500f);

                _hovered = -1;
                float best = 12f;
                for (int i = 0; i < _stars.Count; i++)
                {
                    Vector3 sp = _cam.WorldToScreenPoint(MapPosition(_stars[i].PositionParsec));
                    if (sp.z <= 0) continue;
                    float d = Vector2.Distance(mp, sp);
                    if (d < best) { best = d; _hovered = i; }
                }
                if (mouse.leftButton.wasPressedThisFrame && !overPanel && _hovered >= 0)
                {
                    _selected = _hovered;
                    _panelScroll = Vector2.zero;
                    BuildOverlay();
                }
            }
            if (kb != null && kb.fKey.wasPressedThisFrame && _selected >= 0) _focus = MapPosition(_stars[_selected].PositionParsec);

            var rot = Quaternion.Euler(_pitch, _yaw, 0);
            _cam.transform.SetPositionAndRotation(_focus + rot * new Vector3(0, 0, -_distance), rot);

            // 이름표 후보: 가까운 별(Local) / 밝은 별(Region) 20개 + 태양
            _labelled.Clear();
            var order = new List<int>();
            for (int i = 0; i < _stars.Count; i++) order.Add(i);
            if (Mode == MapMode.Local)
                order.Sort((a, b) => math.distancesq(_stars[a].PositionParsec, _observerPc)
                                      .CompareTo(math.distancesq(_stars[b].PositionParsec, _observerPc)));
            else
                order.Sort((a, b) => _stars[b].Star.Luminosity.CompareTo(_stars[a].Star.Luminosity));
            for (int i = 0; i < Math.Min(20, order.Count); i++) _labelled.Add(order[i]);
            int sun = _stars.FindIndex(s => s.IsSun);
            if (sun >= 0 && !_labelled.Contains(sun)) _labelled.Add(sun);
        }

        private PlanetData[] PlanetsOf(int i)
        {
            if (!_planetCache.TryGetValue(i, out var p))
            {
                p = _stars[i].IsSun ? Array.Empty<PlanetData>() : PlanetGenerator.Generate(_stars[i].Star);
                _planetCache[i] = p;
            }
            return p;
        }

        private bool HasHabitable(int i)
        {
            if (_stars[i].IsSun) return true;
            foreach (var p in PlanetsOf(i)) if (p.InHabitableZone && p.RetainsNitrogen && p.Type != PlanetType.GasGiant) return true;
            return false;
        }

        public void OnGUI()
        {
            if (!IsOpen) return;
            var label = new GUIStyle(GUI.skin.label) { fontSize = 12 };
            _placedLabels.Clear();
            if (Mode != MapMode.Galaxy)
            {
                if (_selected >= 0) DrawLabel(_selected, new GUIStyle(label) { fontStyle = FontStyle.Bold }, new Color(0.4f, 0.9f, 1f), true);
                if (_hovered >= 0 && _hovered != _selected) DrawLabel(_hovered, label, Color.white, true);
                foreach (int i in _labelled)
                    if (i != _selected && i != _hovered) DrawLabel(i, label, new Color(0.7f, 0.75f, 0.8f), false);
            }
            else
            {
                DrawWorldLabel(MapPosition(double3.zero), "Galactic center (Sgr A*)", new Color(1f, 0.7f, 0.4f));
                DrawWorldLabel(Vector3.zero, "You are here", new Color(0.4f, 1f, 0.5f));
            }

            var title = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
            title.normal.textColor = Color.white;
            string what = Mode == MapMode.Local ? $"LOCAL — {_stars.Count:N0} stars within {LocalRadius * 3.2616:N0} ly"
                        : Mode == MapMode.Region ? $"REGION — {_stars.Count:N0} bright stars within {RegionRadius * 3.2616:N0} ly"
                        : $"MILKY WAY — {GalaxyModel.EstimatedTotalStars():E1} stars (density model), rings every 5 kpc";
            GUI.Label(new Rect(16, 12, 1100, 26), $"GALAXY MAP  ·  {what}", title);
            var help = new GUIStyle(label) { fontSize = 12 };
            help.normal.textColor = new Color(0.6f, 0.65f, 0.7f);
            GUI.Label(new Rect(16, 36, 1100, 20), "Tab: Local / Region / Galaxy · LMB select · RMB drag rotate · wheel zoom · F focus · M close · orange line → galactic center · [HZ] habitable-zone world", help);

            if (_selected >= 0 && Mode != MapMode.Galaxy) DrawInfoPanel(_selected);
        }

        private void DrawWorldLabel(Vector3 world, string text, Color color)
        {
            Vector3 sp = _cam.WorldToScreenPoint(world);
            if (sp.z <= 0) return;
            var s = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold };
            s.normal.textColor = color;
            GUI.Label(new Rect(sp.x + 10, Screen.height - sp.y - 10, 300, 22), text, s);
        }

        private void DrawLabel(int i, GUIStyle style, Color color, bool always)
        {
            Vector3 sp = _cam.WorldToScreenPoint(MapPosition(_stars[i].PositionParsec));
            if (sp.z <= 0) return;
            var s = new GUIStyle(style);
            s.normal.textColor = color;
            string text = _stars[i].Name + (Mode == MapMode.Local && HasHabitable(i) && !_stars[i].IsSun ? " [HZ]" : "");
            var size = s.CalcSize(new GUIContent(text));
            var rect = new Rect(sp.x + 8, Screen.height - sp.y - 9, size.x + 12, size.y + 2);
            if (!always)
                foreach (var r in _placedLabels)
                    if (r.Overlaps(rect)) return;
            _placedLabels.Add(rect);
            GUI.Label(rect, text, s);
        }

        private void DrawInfoPanel(int i)
        {
            var star = _stars[i];
            var st = star.Star;
            bool isHere = star.SameAs(_current);
            double distPc = math.distance(star.PositionParsec, _observerPc);
            var sb = new StringBuilder();
            sb.AppendLine(star.Name);
            sb.AppendLine($"{StageName(st)}   class {st.Class}");
            sb.AppendLine($"Distance     {distPc * 3.26156:N2} ly  ({distPc:N2} pc)");
            sb.AppendLine($"Mass {st.Mass:N3} Msun   Lum {st.Luminosity:G3} Lsun   T {st.Temperature:N0} K");
            sb.AppendLine($"Radius {st.Radius:G3} Rsun   Age {st.Age / 1e9:N2} Gyr");
            if (st.Stage == StellarStage.MainSequence || st.IsGiant)
                sb.AppendLine($"Habitable zone  {st.HabitableZoneInnerAU:N2} – {st.HabitableZoneOuterAU:N2} AU");
            var box = new Rect(Screen.width - 455, 66, 440, Screen.height - 90);
            GUI.Box(box, GUIContent.none);
            GUI.Box(box, GUIContent.none);
            var style = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = false, wordWrap = false };
            style.normal.textColor = Color.white;
            float y = box.y + 8;
            var head = sb.ToString();
            float headH = style.CalcHeight(new GUIContent(head), box.width - 20);
            GUI.Label(new Rect(box.x + 10, y, box.width - 20, headH), head, style);
            y += headH + 6;

            if (!isHere)
            {
                // 가속도 선택: 낮을수록 반물질이 훨씬 적게 들지만(질량비 = e^신속도) 오래 걸린다
                GUI.Label(new Rect(box.x + 10, y, 120, 22), "Cruise accel:", style);
                double[] choices = { 0.01, 0.1, 1.0 };
                for (int c = 0; c < choices.Length; c++)
                {
                    bool on = Math.Abs(_accelG - choices[c]) < 1e-9;
                    if (GUI.Toggle(new Rect(box.x + 120 + c * 95, y, 90, 22), on, $" {choices[c]:0.##} g", GUI.skin.button) && !on)
                        _accelG = choices[c];
                }
                y += 26;
                string quote = Quote != null ? Quote(distPc * Constants.Parsec, _accelG * CruiseAcceleration, out _) : "";
                var wrap = new GUIStyle(style) { wordWrap = true, fontSize = 12 };
                GUI.Label(new Rect(box.x + 10, y, box.width - 20, 36), quote, wrap);
                y += 38;
            }

            // ---- 목적지 버튼: 별 / 각 행성 ----
            var bodies = new List<(string label, int index)>();
            if (star.IsSun && isHere && _currentSystem != null)
            {
                for (int b = 1; b < _currentSystem.Bodies.Count; b++)
                    bodies.Add(($"{_currentSystem.Bodies[b].Name}", b));
            }
            else if (star.IsSun)
            {
                string[] names = { "Mercury", "Venus", "Earth", "Mars", "Jupiter", "Saturn", "Moon" };
                for (int b = 0; b < names.Length; b++) bodies.Add((names[b] + " (real data)", b + 1));
            }
            else
            {
                var planets = isHere && _currentSystem != null ? null : PlanetsOf(i);
                if (planets != null)
                    for (int k = 0; k < planets.Length; k++)
                    {
                        var p = planets[k];
                        string atm = p.RetainsHydrogen ? "H2" : p.RetainsNitrogen ? "N2" : p.RetainsCarbonDioxide ? "CO2" : "no air";
                        bodies.Add(($"{(char)('b' + k)}  {p.Type} {p.MassEarth:G3} Me  {p.Orbit.SemiMajorAxis / Constants.AU:N2} AU  " +
                                    $"{p.EquilibriumTemperature:N0} K  {atm}{(p.InHabitableZone ? "  HZ" : "")}", k + 1));
                    }
                else
                    for (int b = 1; b < _currentSystem.Bodies.Count; b++) bodies.Add((_currentSystem.Bodies[b].Name, b));
            }

            GUI.Label(new Rect(box.x + 10, y, 400, 20), bodies.Count == 0 ? "No planets" : (isHere ? "Fly to (in-system autopilot, 1 g):" : $"Travel to planet ({_accelG:0.##} g, then 1 g autopilot):"), style);
            y += 22;
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 12, alignment = TextAnchor.MiddleLeft };
            var view = new Rect(box.x + 6, y, box.width - 12, box.yMax - y - 50);
            var content = new Rect(0, 0, view.width - 20, bodies.Count * 28);
            _panelScroll = GUI.BeginScrollView(view, _panelScroll, content);
            for (int k = 0; k < bodies.Count; k++)
                if (GUI.Button(new Rect(4, k * 28, content.width - 8, 25), bodies[k].label, btn))
                    TravelRequested?.Invoke(star, bodies[k].index, _accelG * CruiseAcceleration);
            GUI.EndScrollView();

            if (!isHere && GUI.Button(new Rect(box.x + 10, box.yMax - 42, box.width - 20, 32), $"Travel to {star.Name} (star orbit, {_accelG:0.##} g)"))
                TravelRequested?.Invoke(star, 0, _accelG * CruiseAcceleration);
            else if (isHere)
                GUI.Label(new Rect(box.x + 10, box.yMax - 36, 300, 24), "You are in this system.", style);
        }

        private static string StageName(in StarData s)
        {
            switch (s.Stage)
            {
                case StellarStage.Giant: return "Red giant";
                case StellarStage.Supergiant: return "Supergiant";
                case StellarStage.WhiteDwarf: return "White dwarf";
                case StellarStage.NeutronStar: return "Neutron star";
                case StellarStage.BlackHole: return "Black hole";
                default: return "Main-sequence star";
            }
        }
    }
}
