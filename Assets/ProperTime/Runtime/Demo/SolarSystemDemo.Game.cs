using System;
using System.Collections.Generic;
using ProperTime.Core;
using ProperTime.Audio;
using ProperTime.Game;
using ProperTime.Physics;
using ProperTime.Ship;
using ProperTime.Universe;
using ProperTime.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace ProperTime.Demo
{
    /// <summary>
    /// 게임 루프 (래프트식 생존):
    ///   궤도 잔해 갈고리 회수 → 금속으로 갑판·모듈 건설 → 달 극지방 얼음 채굴 → 물·산소·수소 생산
    ///   → 가스 행성 자기권에서 반물질 수집 → 다른 별로 항해 → 생명가능 행성에 착륙하면 승리.
    /// </summary>
    public partial class SolarSystemDemo
    {
        private ShipSystems _res;
        private DebrisField _debris;
        private bool _drilling, _buildMenu, _gameOver, _won;
        private int _debrisHooked;
        private string _deathCause = "";
        private double _cruiseAccel = 0.1 * TorchAcceleration;
        private ShipEnvironment _env;
        private string _siteInfo = "";
        private readonly List<(string text, bool done)> _objectives = new List<(string, bool)>();
        private Material _rockMatTemplate;

        // ================= 지표 소품 =================

        /// <summary>천체별 바위·나무 설정. 지구형(바다+대기) 행성에는 숲, 나머지는 바위 지대.</summary>
        private PlanetTerrainRenderer.ScatterSettings ScatterFor(CelestialBody body, PlanetAppearance look)
        {
            Material Inst(Color c)
            {
                var m = new Material(shipMaterial) { color = c, enableInstancing = true };
                m.SetFloat("_Smoothness", 0.12f);
                m.SetFloat("_Metallic", 0f);
                return m;
            }
            bool earthLike = look.Type == 0 && look.SeaLevel < 1.5f;
            var rockColor = earthLike ? new Color(0.42f, 0.4f, 0.37f) : Color.Lerp(look.LandHigh, look.LandLow, 0.3f) * 0.85f;
            var s = new PlanetTerrainRenderer.ScatterSettings
            {
                RockDensity = earthLike ? 1500 : 8000,
                RockMaterial = Inst(rockColor),
            };
            if (earthLike && body.AtmosphereDensity > 0.5)
            {
                s.TreeDensity = 3000; // 성긴 숲·초원 (약 330 m²당 한 그루)
                s.TrunkMaterial = Inst(new Color(0.3f, 0.2f, 0.12f));
                s.FoliageMaterial = Inst(Color.Lerp(new Color(0.08f, 0.22f, 0.07f), look.LandLow, 0.3f));
            }
            return s;
        }

        // ================= 환경 =================

        /// <summary>별빛 세기 [W/m²]: L / (4πd²). 행성 그림자 속이거나 착륙 지점이 밤이면 0, 대기가 있으면 일부 흡수.</summary>
        private double StarFluxAtShip(out bool inShadow)
        {
            inShadow = false;
            var star = _system.Bodies[0];
            double lum = star.Metadata is StarData sd ? sd.Luminosity : 1.0;
            double3 toStar = star.GetPosition(_time) - _shipPos;
            double d = math.length(toStar);
            double flux = lum * Constants.SunLuminosity / (4 * Math.PI * d * d);
            double3 dir = toStar / d;

            foreach (var b in _system.Bodies)
            {
                if (b.IsStar) continue;
                double3 rel = b.GetPosition(_time) - _shipPos;
                double along = math.dot(rel, dir);
                if (along <= 0 || along > d) continue;
                double perp2 = math.lengthsq(rel) - along * along;
                if (perp2 < b.Radius * b.Radius * 0.999) { inShadow = true; return 0; } // 행성 그림자(본영)
            }
            if (_landedOn != null)
            {
                double3 up = math.normalize(_shipPos - _landedOn.GetPosition(_time));
                double elevation = math.dot(up, dir);
                if (elevation <= 0) { inShadow = true; return 0; } // 밤
                // 대기 통과: 공기 질량 ≈ 1/sinh 로 근사한 흡수 (맑은 지구 대기 정오 약 75%)
                if (_landedOn.AtmosphereDensity > 0)
                    flux *= Math.Exp(-0.29 * (_landedOn.AtmosphereDensity / 1.225) / Math.Max(elevation, 0.05));
                flux *= elevation; // 땅에 고정된 판: 태양 고도만큼만
            }
            return flux;
        }

        private ShipEnvironment BuildEnvironment()
        {
            var env = new ShipEnvironment
            {
                StarFlux = StarFluxAtShip(out _),
                Landed = _landedOn != null,
                Cryosleep = _cruise != null,
                Drilling = _drilling && _landedOn != null,
            };

            // 가스 행성 자기권 (목성: 반지름의 20배까지, 토성 15배, 생성된 거대 행성 10배)
            foreach (var b in _system.Bodies)
            {
                bool giant = b.Name == "Jupiter" || b.Name == "Saturn" ||
                             (b.Metadata is PlanetData pd && (pd.Type == PlanetType.GasGiant || pd.Type == PlanetType.IceGiant));
                if (!giant) continue;
                double reach = b.Name == "Jupiter" ? 20 : b.Name == "Saturn" ? 15 : 10;
                double dist = math.distance(_shipPos, b.GetPosition(_time));
                if (dist < b.Radius * reach)
                {
                    env.InMagnetosphere = true;
                    env.MagnetosphereStrength = b.Name == "Jupiter" ? 1.0 : b.Name == "Saturn" ? 0.5 : 0.3 * b.GM / Constants.JupiterGM + 0.1;
                    // 안쪽일수록 강하다 (쌍극자 자기장 ∝ 1/r³, 완만하게)
                    env.MagnetosphereStrength *= Math.Min(3, Math.Pow(b.Radius * 5 / dist, 1.5));
                }
            }

            if (_landedOn != null)
            {
                SiteComposition(_landedOn, out env.MiningWaterRate, out env.MiningMetalRate, out _siteInfo);
                env.MiningExtra = SiteMinerals(_landedOn);
                if (env.MiningExtra.Length > 0)
                {
                    var names = new List<string>();
                    foreach (var (res, _) in env.MiningExtra) names.Add(Loc.T(ItemInfo.Of(res).Name));
                    _siteInfo += " · " + string.Join(", ", names);
                }
            }
            else _siteInfo = "";
            return env;
        }

        /// <summary>
        /// 착륙 지점의 자원:
        ///   얼음: 표면 온도가 낮은 곳. 위도에 따른 온도 T(φ) ≈ T_eq·(cos φ)^¼ (+ 영구 그늘진 극지 크레이터).
        ///         달·수성의 극지방, 화성 극관, 차가운 외곽 행성. (달 극지 레골리스 얼음 약 5%)
        ///   바다: 지구형 바다 위면 물을 퍼 올린다.
        ///   금속: 레골리스에서 철·알루미늄 추출 (어디서나, 느리게).
        /// </summary>
        public static void SiteComposition(CelestialBody body, double3 shipPos, double time,
                                           out double waterRate, out double metalRate, out string info)
        {
            waterRate = 0; metalRate = 0; info = "";
            double3 local = body.ToBodyFixed(shipPos - body.GetPosition(time), time);
            double lat = Math.Asin(math.clamp(local.z / math.length(local), -1, 1));
            double height = body.Terrain?.Height(math.normalize(local)) ?? 0;
            double teq = body.Temperature > 0 ? body.Temperature : 250;
            double localT = teq * Math.Pow(Math.Max(Math.Cos(lat), 0.02), 0.25);
            bool polarShadow = Math.Abs(lat) > 80 * Constants.Deg2Rad && body.AtmosphereDensity < 0.1;

            if (body.Terrain != null && body.Terrain.HasOcean && height <= 1)
            {
                waterRate = 400.0 / 3600;
                info = Loc.T("Ocean: pumping & filtering water");
                return;
            }
            double iceFraction = polarShadow ? 0.05 : localT < 120 ? 0.3 : localT < 160 ? 0.08 : localT < 200 ? 0.01 : 0;
            // 레골리스 처리량 2 t/h 가정
            waterRate = 2000.0 * iceFraction / 3600;
            metalRate = 50.0 / 3600;
            info = Loc.F("Surface ~{0} K, lat {1}°: ", localT.ToString("N0"), (Math.Abs(lat) * Constants.Rad2Deg).ToString("N1")) +
                   (iceFraction > 0 ? Loc.F("water ice {0}% in regolith", (iceFraction * 100).ToString("N0")) : Loc.T("dry regolith (no ice)")) + Loc.T(", metals");
        }

        /// <summary>
        /// 그 천체에서만 드릴로 얻는 광물 [kg/s] (실제 조성 기반):
        ///   달 — 레골리스 실리콘(약 20%), 일메나이트의 티타늄 (마리아 지역)
        ///   화성 — 실리콘, 구리 (현무암·황화물 광상)
        ///   수성 — 티타늄·금속 풍부한 지각
        ///   지구 — 모래(실리콘), 구리
        ///   다른 암석 행성 — 실리콘, 약간의 티타늄
        /// </summary>
        public static (Resource res, double rate)[] SiteMinerals(CelestialBody body)
        {
            const double H = 1.0 / 3600;
            switch (body.Name)
            {
                case "Moon": return new[] { (Resource.Silicon, 30 * H), (Resource.Titanium, 12 * H) };
                case "Mars": return new[] { (Resource.Silicon, 25 * H), (Resource.Copper, 6 * H) };
                case "Mercury": return new[] { (Resource.Titanium, 18 * H), (Resource.Copper, 4 * H) };
                case "Earth": return new[] { (Resource.Silicon, 40 * H), (Resource.Copper, 3 * H) };
                case "Phobos": case "Deimos": return new[] { (Resource.Silicon, 10 * H), (Resource.Titanium, 4 * H) };
            }
            if (body.Metadata is PlanetData p && (p.Type == PlanetType.Rocky || p.Type == PlanetType.SuperEarth))
                return new[] { (Resource.Silicon, 20 * H), (Resource.Titanium, 5 * H), (Resource.Copper, 2 * H) };
            return Array.Empty<(Resource, double)>();
        }

        private void SiteComposition(CelestialBody body, out double w, out double m, out string info) =>
            SiteComposition(body, _shipPos, _time, out w, out m, out info);

        // ================= 매 프레임 게임 처리 =================

        private void GameStep(double dt)
        {
            if (_gameOver || _won) return;
            _env = BuildEnvironment();
            CrewStep(dt);
            _res.Tick(dt, _env);

            // 잔해
            var reference = _system.FindDominantBody(_shipPos, _time);
            bool inOrbit = _landedOn == null && _autopilot == null && _cruise == null && !reference.IsStar;
            string got = _debris.Step(dt, _time, _shipPos, _shipVel, reference, _system.Bodies, inOrbit, _res,
                                      _currentStar.IsSun && reference.Name == "Earth", _looted);
            if (got != null)
            {
                DistributeHook();
                _debrisHooked++;
                if (_debris.LastHookedStation != null)
                {
                    _looted.Add(_debris.LastHookedStation);
                    ShowMessage("Derelict station at {0} salvaged — a data core for research!", _debris.LastHookedStation);
                }
            }
            CheckVictory();
            UpdateObjectives(reference);
        }

        private void CheckVictory()
        {
            if (_landedOn == null || _currentStar.IsSun || _won) return;
            if (_landedOn.Metadata is PlanetData p && p.InHabitableZone && p.RetainsNitrogen
                && _touchdownSpeed <= 12 && _touchdownTilt <= 30)
            {
                _won = true;
                _warpIndex = 0;
            }
        }

        private void UpdateObjectives(CelestialBody reference)
        {
            _objectives.Clear();
            bool moonPole = _landedOn != null && _landedOn.Name == "Moon" &&
                            Math.Abs(LatitudeOn(_landedOn)) > 75;
            _objectivesProgress[0] |= _debrisHooked >= 3;
            _objectivesProgress[1] |= _res.CountBuilt(ModuleType.CraftingBench) > 0 && _res.CountBuilt(ModuleType.ResearchTable) > 0;
            _objectivesProgress[2] |= _unlocked.Count > 0;
            _objectivesProgress[3] |= _res.CountBuilt(ModuleType.Recycler) > 0 && _res.CountBuilt(ModuleType.Electrolyzer) > 0;
            _objectivesProgress[4] |= moonPole;
            _objectivesProgress[5] |= _looted.Count > 0;
            _objectivesProgress[6] |= _res.Amount[Resource.Antimatter] >= 5000;
            _objectivesProgress[7] |= !_currentStar.IsSun;
            _objectives.Add((Loc.F("Hook 3 pieces of debris (hold F, release to throw) — {0}/3", Math.Min(_debrisHooked, 3)), _objectivesProgress[0]));
            _objectives.Add(("Build a Crafting bench and a Research table (hammer)", _objectivesProgress[1]));
            _objectives.Add(("Research something at the research table (Tab)", _objectivesProgress[2]));
            _objectives.Add(("Build a Water recycler and an Electrolyzer", _objectivesProgress[3]));
            _objectives.Add(("Fly to the Moon ([ ] + G), land near a pole and drill (H) for silicon and titanium", _objectivesProgress[4]));
            _objectives.Add(("Salvage a derelict station (Moon, Mars, Venus, Jupiter or Saturn orbit)", _objectivesProgress[5]));
            _objectives.Add(("Build an Antimatter trap; harvest 5 t near Jupiter or Saturn", _objectivesProgress[6]));
            _objectives.Add(("Open the galaxy map (M) and travel to another star", _objectivesProgress[7]));
            _objectives.Add(("Land on a habitable-zone world with nitrogen air", _won));
        }

        private readonly bool[] _objectivesProgress = new bool[9];

        private double LatitudeOn(CelestialBody b)
        {
            double3 local = b.ToBodyFixed(_shipPos - b.GetPosition(_time), _time);
            return math.degrees(math.asin(local.z / math.length(local)));
        }

        // ================= 입력 (게임) =================

        private void HandleGameInput(Keyboard kb)
        {
            // 선원 일: 누구나 (호스트에게 명령으로 보낸다)
            if (kb.hKey.wasPressedThisFrame) Issue(new Command { Type = Cmd.ToggleDrill });
            if (!_storageOpen) HookInput(kb);
            if (_landedOn == null && !IsClient) _drilling = false;
        }

        // ================= 연료 확인 =================

        /// <summary>자동 조종 경로의 총 Δv (∫|추력 가속도| dt, 중력 상쇄 포함)</summary>
        private double PlanDeltaV(TransferPlan plan)
        {
            double dv = 0;
            const int n = 200;
            double h = plan.Duration / n;
            for (int i = 0; i < n; i++)
            {
                double t = plan.StartTime + (i + 0.5) * h;
                plan.Evaluate(t, out double3 p, out _, out double3 a);
                dv += math.length(a - GravityIntegrator.Acceleration(p, t, _system.Bodies)) * h;
            }
            return dv;
        }

        /// <summary>항성 간 항해 견적: 신속도 η_total = 2·a·τ½/c, 반물질 = m·(1 − e^−η)</summary>
        public string CruiseQuote(double distanceMeters, double accel, out bool feasible)
        {
            var c = new RelativisticCruise(double3.zero, new double3(distanceMeters, 0, 0), accel, 0);
            double eta = 2 * accel * c.HalfProperTime / Constants.SpeedOfLight;
            double fuel = _res.AntimatterForRapidity(eta);
            feasible = fuel <= _res.Amount[Resource.Antimatter];
            return $"{accel / TorchAcceleration:0.###} g: ship {c.TotalProperTime / Constants.JulianYear:N1} yr, " +
                   $"galaxy {c.TotalCoordinateTime / Constants.JulianYear:N1} yr, top {c.PeakBeta:N3} c, " +
                   $"antimatter {fuel / 1000:N1} t {(feasible ? "" : "(NOT ENOUGH)")}";
        }

        // ================= HUD (생존) =================

        /// <summary>반투명 검은 배경 (흰 구름 위에서도 글씨가 보이도록)</summary>
        public static void Panel(Rect r, float alpha = 0.6f)
        {
            var prev = GUI.color;
            GUI.color = new Color(0, 0, 0, alpha);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = prev;
        }

        /// <summary>가장 가까운 잔해 위치를 화면에 표시 (작아서 눈으로 찾기 어렵다)</summary>
        private void DrawDebrisMarkers(GUIStyle baseStyle)
        {
            foreach (var it in _debris.Items)
            {
                Vector3 sp = _cam.WorldToScreenPoint(it.Visual.position);
                double d = math.distance(it.Pos, _shipPos);
                bool inRange = d <= DebrisField.HookRange;
                var s = new GUIStyle(baseStyle) { fontSize = 12, alignment = TextAnchor.MiddleCenter };
                s.normal.textColor = inRange ? new Color(0.4f, 1f, 0.5f) : new Color(1f, 0.85f, 0.4f);
                // 화면 밖(뒤 포함)이면 화면 가장자리에 방향 표시
                bool offscreen = sp.z <= 0 || sp.x < 0 || sp.x > Screen.width || sp.y < 0 || sp.y > Screen.height;
                if (offscreen)
                {
                    Vector2 c = new Vector2(Screen.width, Screen.height) * 0.5f;
                    Vector2 v = new Vector2(sp.x, sp.y) - c;
                    if (sp.z <= 0) v = -v;
                    if (v.sqrMagnitude < 1) v = Vector2.down;
                    float k = Mathf.Min((c.x - 60) / Mathf.Max(Mathf.Abs(v.x), 1e-3f), (c.y - 40) / Mathf.Max(Mathf.Abs(v.y), 1e-3f));
                    Vector2 e = c + v * k;
                    e.x = Mathf.Clamp(e.x, 120, Screen.width - 560); // 오른쪽 정보 패널과 겹치지 않게
                    GUI.Label(new Rect(e.x - 100, Screen.height - e.y - 10, 200, 20), $"<{it.Label} {d:N0} m>", s);
                    continue;
                }
                float x = sp.x, y = Screen.height - sp.y;
                GUI.Label(new Rect(x - 14, y - 14, 28, 28), "[  ]", new GUIStyle(s) { fontSize = 18 });
                GUI.Label(new Rect(x - 100, y + 12, 200, 18), $"{it.Label} {d:N0} m{(inRange ? "  [F]" : "")}", s);
            }
        }

        private void DrawSurvivalPanel(GUIStyle baseStyle)
        {
            var style = new GUIStyle(baseStyle) { fontSize = 13 };
            var box = new Rect(Screen.width - 440, 10, 430, 300);
            Panel(box);
            float y = box.y + 6;

            void Bar(string label, double value, double max, string text, Color color)
            {
                GUI.Label(new Rect(box.x + 10, y, 110, 20), label, style);
                var bg = new Rect(box.x + 115, y + 4, 140, 12);
                GUI.DrawTexture(bg, Texture2D.grayTexture);
                var prev = GUI.color;
                GUI.color = color;
                GUI.DrawTexture(new Rect(bg.x, bg.y, (float)(bg.width * math.saturate(value / Math.Max(max, 1e-9))), bg.height), Texture2D.whiteTexture);
                GUI.color = prev;
                GUI.Label(new Rect(box.x + 262, y, 170, 20), text, style);
                y += 20;
            }
            string Days(Resource r) { double d = _res.DaysLeft(r); return double.IsInfinity(d) ? Loc.T("sustained") : d > 999 ? ">999 d" : $"{d:N1} d"; }

            GUI.Label(new Rect(box.x + 10, y, 410, 20), Loc.T("SHIP STORAGE") + (_cruise != null ? "  " + Loc.T("(cryosleep)") : ""),
                      new GUIStyle(style) { fontStyle = FontStyle.Bold });
            y += 20;
            Bar(Loc.T("Oxygen"), _res.Amount[Resource.Oxygen], _res.Capacity(Resource.Oxygen), $"{_res.Amount[Resource.Oxygen]:N1} kg · {Days(Resource.Oxygen)}", new Color(0.5f, 0.8f, 1f));
            Bar(Loc.T("Water"), _res.Amount[Resource.Water], _res.Capacity(Resource.Water), $"{_res.Amount[Resource.Water]:N0} kg · {Days(Resource.Water)}", new Color(0.3f, 0.6f, 1f));
            Bar(Loc.T("Food"), _res.Amount[Resource.Food], _res.Capacity(Resource.Food), $"{_res.Amount[Resource.Food]:N1} kg · {Days(Resource.Food)}", new Color(0.9f, 0.7f, 0.3f));
            Bar(Loc.T("Battery"), _res.BatteryEnergy, _res.BatteryCapacity,
                Loc.F("{0} kW in / {1} kW load", (_res.PowerGeneration / 1000).ToString("N1"), (_res.PowerDemand / 1000).ToString("N1")), new Color(1f, 0.9f, 0.3f));
            Bar(Loc.T("Hydrogen"), _res.Amount[Resource.Hydrogen], _res.Capacity(Resource.Hydrogen),
                $"{_res.Amount[Resource.Hydrogen] / 1000:N2} t · Δv {_res.MainEngineDeltaV / 1000:N2} km/s", new Color(0.9f, 0.9f, 0.95f));
            Bar(Loc.T("Antimatter"), _res.Amount[Resource.Antimatter], _res.Capacity(Resource.Antimatter),
                $"{_res.Amount[Resource.Antimatter] / 1000:N2} t", new Color(0.8f, 0.4f, 1f));
            Bar(Loc.T("Metal"), _res.Amount[Resource.Metal], _res.Capacity(Resource.Metal), $"{_res.Amount[Resource.Metal]:N0} kg", new Color(0.7f, 0.7f, 0.7f));

            y += 4;
            GUI.Label(new Rect(box.x + 10, y, 420, 20),
                Loc.F("Mass {0} t (dry {1} t) · solar flux {2} W/m²", (_res.TotalMass / 1000).ToString("N1"), (_res.DryMass / 1000).ToString("N1"), _env.StarFlux.ToString("N0")), style); y += 18;
            string status = _env.InMagnetosphere ? Loc.F("In magnetosphere: harvesting antimatter ×{0}", _env.MagnetosphereStrength.ToString("N2")) :
                            _landedOn != null ? Loc.T(_drilling ? "DRILLING · " : "Landed · H to drill · ") + _siteInfo :
                            "";
            GUI.Label(new Rect(box.x + 10, y, 420, 36), status, new GUIStyle(style) { wordWrap = true }); y += 36;

            var near = _debris.Nearest(_shipPos, out double dd);
            if (near != null)
                GUI.Label(new Rect(box.x + 10, y, 420, 20),
                    _debris.Hooked != null ? Loc.F("Reeling in {0}...", Loc.T(_debris.Hooked.Label)) :
                    Loc.F("Debris: {0} {1} m", Loc.T(near.Label), dd.ToString("N0")) + (dd <= DebrisField.HookRange ? Loc.T(" — press F to hook!") : ""), style);

            if (_res.LastWarning.Length > 0)
            {
                var warn = new GUIStyle(style) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                warn.normal.textColor = new Color(1f, 0.35f, 0.25f);
                GUI.Label(new Rect(0, 100, Screen.width, 26), "!! " + _res.LastWarning, warn);
            }

            // 목표 (설정에서 숨길 수 있다)
            if (!_settings.ShowObjectives) return;
            var obj = new Rect(Screen.width - 440, box.yMax + 6, 430, 148);
            Panel(obj);
            float oy = obj.y + 4;
            GUI.Label(new Rect(obj.x + 10, oy, 400, 20), Loc.T("OBJECTIVES"), new GUIStyle(style) { fontStyle = FontStyle.Bold }); oy += 19;
            bool firstOpen = true;
            foreach (var (text, done) in _objectives)
            {
                var s = new GUIStyle(style) { fontSize = 12 };
                s.normal.textColor = done ? new Color(0.45f, 0.8f, 0.45f) : firstOpen ? new Color(1f, 0.9f, 0.5f) : new Color(0.65f, 0.65f, 0.7f);
                GUI.Label(new Rect(obj.x + 10, oy, 420, 18), (done ? "[x] " : firstOpen ? " >  " : "    ") + Loc.T(text), s);
                if (!done) firstOpen = false;
                oy += 17;
            }
        }

        private void DrawBuildMenu(GUIStyle baseStyle)
        {
            if (!_buildMenu) return;
            var box = new Rect(Screen.width * 0.5f - 300, Screen.height * 0.5f - 230, 600, 460);
            Panel(box, 0.85f);
            var title = new GUIStyle(baseStyle) { fontSize = 17, fontStyle = FontStyle.Bold };
            GUI.Label(new Rect(box.x + 14, box.y + 8, 560, 26), Loc.F("BUILD — metal {0} kg · free deck slots: {1}  (B to close)", _res.Amount[Resource.Metal].ToString("N0"), FreeSlots()), title);
            float y = box.y + 42;
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 13, alignment = TextAnchor.MiddleLeft, wordWrap = true };
            foreach (var spec in ModuleSpec.All.Values)
            {
                bool ok = _res.CanBuild(spec.Type, out string why);
                int have = spec.Type == ModuleType.DeckPlate ? _res.DeckCells.Count : _res.Count(spec.Type);
                string label = Loc.F("{0}  ({1})   {2} kg metal · +{3} t", Loc.T(spec.Name), have, spec.MetalCost.ToString("N0"), (spec.Mass / 1000).ToString("N1")) +
                               (spec.PowerDraw > 0 ? $" · {spec.PowerDraw / 1000:N0} kW" : "") + "\n" + Loc.T(spec.Description) + (ok ? "" : $"   [{Loc.T(why)}]");
                GUI.enabled = ok;
                if (GUI.Button(new Rect(box.x + 12, y, box.width - 24, 44), label, btn))
                {
                    Issue(new Command { Type = Cmd.Build, I0 = (int)spec.Type });
                }
                GUI.enabled = true;
                y += 46;
            }
        }

        private int FreeSlots()
        {
            int n = 0;
            foreach (var c in _res.DeckCells)
            {
                if (Array.IndexOf(ShipSystems.CoreCells, c) >= 0) continue;
                bool used = false;
                foreach (var m in _res.Modules) if (m.cell.Equals(c)) { used = true; break; }
                if (!used) n++;
            }
            return n;
        }

        private void DrawEndScreen(GUIStyle baseStyle)
        {
            if (!_gameOver && !_won) return;
            Panel(new Rect(0, 0, Screen.width, Screen.height), 0.75f);
            var big = new GUIStyle(baseStyle) { fontSize = 36, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            big.normal.textColor = _won ? new Color(0.5f, 1f, 0.6f) : new Color(1f, 0.4f, 0.3f);
            var mid = new GUIStyle(baseStyle) { fontSize = 17, alignment = TextAnchor.MiddleCenter };
            float cy = Screen.height * 0.5f;
            GUI.Label(new Rect(0, cy - 120, Screen.width, 50), Loc.T(_won ? "A NEW HOME" : "THE RAFT IS SILENT"), big);
            double lyFromSun = math.distance(ObserverParsec, GalaxyModel.SunPositionParsec) * 3.26156;
            string stats =
                (_won ? Loc.F("You landed on {0}, a habitable-zone world with nitrogen air.", _landedOn?.Name) : Loc.F("Cause: {0}", _deathCause)) + "\n" +
                Loc.F("Galaxy time elapsed: {0} years   ·   your own age gain: {1} years", (_time / Constants.JulianYear).ToString("N2"), (_properTime / Constants.JulianYear).ToString("N2")) + "\n" +
                Loc.F("Distance from the Sun: {0} light years   ·   raft: {1} deck plates, {2} modules", lyFromSun.ToString("N2"), _res.DeckCells.Count, _res.Modules.Count);
            GUI.Label(new Rect(0, cy - 50, Screen.width, 90), stats, mid);
            if (GUI.Button(new Rect(Screen.width * 0.5f - 120, cy + 60, 240, 40), Loc.T(IsClient ? "Back to the main menu" : "Start over")))
                LeaveToMenu("");
        }
    }
}
