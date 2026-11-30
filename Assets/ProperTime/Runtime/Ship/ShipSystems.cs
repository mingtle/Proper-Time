using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace ProperTime.Ship
{
    public enum Resource
    {
        Oxygen, Water, Food, Hydrogen, Antimatter, Metal,
        // 재료 (kg)
        Plastic, Copper, Silicon, Titanium, Glass, Electronics,
        // 연구용
        DataCore,
        // 부품 (개수)
        Plate, Wire, Pipe, Circuit, SolarCell,
        // 도구 (개수)
        TitaniumHook, StunBaton,
    }

    public enum ModuleType
    {
        DeckPlate, Solar, Battery, Recycler, Electrolyzer, Hydroponics, Tank, Reactor, AntimatterTrap,
        // 작업대
        CraftingBench, ResearchTable,
        // 생활·장식
        Crate, Bed, Lamp, Table, Chair, PlantPot, Wall,
    }

    /// <summary>건설 가능한 모듈 정의. 수치는 실제 우주 장비를 참고했다.</summary>
    public sealed class ModuleSpec
    {
        public ModuleType Type;
        public string Name;
        public string Description;
        public double MetalCost;      // [kg] 금속 환산 값 (예전 방식 Build·시험용)
        public (Resource res, double amount)[] Costs;   // 직접 놓는 건설 비용
        public bool Decor;            // 생활·장식 (기능이 거의 없다)
        public bool Walkable;         // 걸어서 지나갈 수 있다 (낮거나 가는 것)
        public double Mass;           // [kg]
        public double PowerDraw;      // 가동 시 소비 전력 [W]

        public static readonly Dictionary<ModuleType, ModuleSpec> All = new Dictionary<ModuleType, ModuleSpec>
        {
            [ModuleType.DeckPlate] = new ModuleSpec { Type = ModuleType.DeckPlate, Costs = new[] { (Resource.Plate, 4.0) }, Name = "Deck plate", MetalCost = 150, Mass = 400,
                Description = "2.4 m deck section. More room for modules." },
            [ModuleType.Solar] = new ModuleSpec { Type = ModuleType.Solar, Costs = new[] { (Resource.Plate, 2.0), (Resource.SolarCell, 4.0), (Resource.Wire, 2.0) }, Name = "Solar array", MetalCost = 120, Mass = 300,
                Description = "40 m² GaAs cells, 30% efficient: 16 kW at 1 AU (falls as 1/d²)." },
            [ModuleType.Battery] = new ModuleSpec { Type = ModuleType.Battery, Costs = new[] { (Resource.Plate, 2.0), (Resource.Circuit, 2.0), (Resource.Wire, 4.0) }, Name = "Battery", MetalCost = 100, Mass = 1200,
                Description = "200 kWh Li-ion (170 Wh/kg). Rides through night and shadow." },
            [ModuleType.Recycler] = new ModuleSpec { Type = ModuleType.Recycler, Costs = new[] { (Resource.Plate, 3.0), (Resource.Pipe, 3.0), (Resource.Circuit, 1.0) }, Name = "Water recycler", MetalCost = 150, Mass = 800, PowerDraw = 1000,
                Description = "Recovers 90% of used water (ISS WRS-class)." },
            [ModuleType.Electrolyzer] = new ModuleSpec { Type = ModuleType.Electrolyzer, Costs = new[] { (Resource.Plate, 3.0), (Resource.Pipe, 2.0), (Resource.Circuit, 2.0), (Resource.Wire, 2.0) }, Name = "Electrolyzer", MetalCost = 150, Mass = 600, PowerDraw = 550000,
                Description = "Water → O2 + H2 fuel, 5.5 kWh per kg. Up to 100 kg/h with 550 kW — runs on spare power only." },
            [ModuleType.Hydroponics] = new ModuleSpec { Type = ModuleType.Hydroponics, Costs = new[] { (Resource.Plate, 3.0), (Resource.Glass, 4.0), (Resource.Pipe, 2.0) }, Name = "Hydroponics bay", MetalCost = 200, Mass = 1500, PowerDraw = 6000,
                Description = "Grows 1.2 kg food/day, also makes 0.6 kg O₂/day." },
            [ModuleType.Tank] = new ModuleSpec { Type = ModuleType.Tank, Costs = new[] { (Resource.Plate, 6.0), (Resource.Pipe, 2.0), (Resource.Titanium, 4.0) }, Name = "LH₂ tank", MetalCost = 250, Mass = 2000,
                Description = "+20 t liquid hydrogen capacity." },
            [ModuleType.Reactor] = new ModuleSpec { Type = ModuleType.Reactor, Costs = new[] { (Resource.Plate, 20.0), (Resource.Circuit, 6.0), (Resource.Titanium, 30.0) }, Name = "Fission reactor", MetalCost = 600, Mass = 6000,
                Description = "500 kWe reactor (Prometheus-class). Works anywhere." },
            [ModuleType.AntimatterTrap] = new ModuleSpec { Type = ModuleType.AntimatterTrap, Costs = new[] { (Resource.Plate, 10.0), (Resource.Circuit, 8.0), (Resource.Titanium, 10.0), (Resource.Wire, 10.0) }, Name = "Antimatter trap", MetalCost = 400, Mass = 2500, PowerDraw = 5000,
                Description = "Magnetic scoop + Penning trap. Harvests antiprotons inside gas-giant magnetospheres." },
            [ModuleType.CraftingBench] = new ModuleSpec { Type = ModuleType.CraftingBench, Name = "Crafting bench", MetalCost = 40, Mass = 150,
                Costs = new[] { (Resource.Plate, 4.0) }, Description = "Makes circuit boards, glass, solar cells and tools." },
            [ModuleType.ResearchTable] = new ModuleSpec { Type = ModuleType.ResearchTable, Name = "Research table", MetalCost = 40, Mass = 150,
                Costs = new[] { (Resource.Plate, 3.0), (Resource.Wire, 2.0) }, Description = "Study samples to unlock new recipes and modules." },
            [ModuleType.Crate] = new ModuleSpec { Type = ModuleType.Crate, Name = "Storage crate", MetalCost = 30, Mass = 100,
                Costs = new[] { (Resource.Plate, 3.0) }, Description = "+2 t material storage. Storage can be used next to it." },
            [ModuleType.Bed] = new ModuleSpec { Type = ModuleType.Bed, Name = "Bed", MetalCost = 20, Mass = 60, Decor = true,
                Costs = new[] { (Resource.Plate, 2.0), (Resource.Plastic, 6.0) }, Description = "You wake up here after passing out." },
            [ModuleType.Lamp] = new ModuleSpec { Type = ModuleType.Lamp, Name = "Lamp", MetalCost = 10, Mass = 10, Decor = true, Walkable = true, PowerDraw = 60,
                Costs = new[] { (Resource.Plate, 1.0), (Resource.Wire, 2.0), (Resource.Glass, 1.0) }, Description = "Lights up the deck." },
            [ModuleType.Table] = new ModuleSpec { Type = ModuleType.Table, Name = "Table", MetalCost = 20, Mass = 40, Decor = true,
                Costs = new[] { (Resource.Plate, 2.0) }, Description = "A table for the crew." },
            [ModuleType.Chair] = new ModuleSpec { Type = ModuleType.Chair, Name = "Chair", MetalCost = 10, Mass = 15, Decor = true, Walkable = true,
                Costs = new[] { (Resource.Plate, 1.0), (Resource.Plastic, 2.0) }, Description = "Somewhere to sit." },
            [ModuleType.PlantPot] = new ModuleSpec { Type = ModuleType.PlantPot, Name = "Plant pot", MetalCost = 5, Mass = 20, Decor = true, Walkable = true,
                Costs = new[] { (Resource.Plastic, 3.0), (Resource.Water, 2.0) }, Description = "A little green on the raft." },
            [ModuleType.Wall] = new ModuleSpec { Type = ModuleType.Wall, Name = "Wall panel", MetalCost = 30, Mass = 120, Decor = true,
                Costs = new[] { (Resource.Plate, 3.0) }, Description = "A wall with a window. Blocks the way." },
        };
    }

    /// <summary>현재 환경 (생명 유지·전력 계산용)</summary>
    public struct ShipEnvironment
    {
        public double StarFlux;            // 별빛 세기 [W/m²] (그림자·밤이면 0)
        public bool Landed;
        public bool Cryosleep;             // 항성 간 항해 중 동면
        public bool InMagnetosphere;       // 가스 행성 자기권 안 (반물질 수집 가능)
        public double MagnetosphereStrength; // 목성 = 1
        public double MiningWaterRate;     // 착륙 지점에서 얻을 수 있는 물 [kg/s] (드릴 가동 시)
        public double MiningMetalRate;     // [kg/s]
        public (Resource res, double rate)[] MiningExtra; // 그 천체에서만 나는 광물 [kg/s]
        public bool Drilling;
    }

    /// <summary>
    /// 우주선의 자원·모듈·질량·전력·생명 유지.
    /// 승무원 1명 기준 NASA 생명 유지 자료(BVAD): 산소 0.84 kg/일, 물 2.5 kg/일, 식량(포장 포함) 1.0 kg/일.
    /// </summary>
    public sealed class ShipSystems
    {
        // ---- 상수 ----
        public const double G0 = 9.80665;
        public const double MainEngineIsp = 900;            // 핵열 로켓 (NERVA급) [s]
        public const double MainEngineThrust = 1.0e6;       // [N]
        public const double HullMass = 30000;               // 거주 모듈·엔진·다리·기본 갑판 16장 [kg]
        public const double BimodalReactorPower = 10000;    // 핵열 엔진 원자로의 상시 발전 (bimodal NTR) [W]
        public const double BaseSolarArea = 30;             // 기본 태양전지판 [m²]
        public const double SolarEfficiency = 0.30;
        public const double BaseLoad = 2000;                // 거주 구역 기본 전력 [W]
        public const double DrillPower = 5000;              // [W]
        public const double Day = 86400;
        public const double O2PerDay = 0.84, WaterPerDay = 2.5, FoodPerDay = 1.0;
        public const double RecyclerRecovery = 0.90;
        public const double ElectrolysisRate = 100.0 / 3600; // [kg 물/s] (전력이 충분할 때)
        public const double ElectrolysisEnergy = 5.5 * 3.6e6; // [J/kg 물]
        public const double HydroponicsFood = 1.2 / Day, HydroponicsO2 = 0.6 / Day, HydroponicsWater = 0.5 / Day;
        public const double AntimatterHarvestPerTrap = 40.0 / Day; // 게임용으로 크게 키운 값 (실제 추정치는 μg/년 수준)
        public const double CryosleepFactor = 0.02;
        public const double SpeedOfLight = 299_792_458.0;
        // RCS: 갑판 모서리의 작은 추진기 4기 × 4 kN, 수소 가스 분사 (비추력 250 s)
        public const double RcsThrust = 16000;
        public const double RcsIsp = 250;

        // ---- 상태 ----
        public readonly Dictionary<Resource, double> Amount = new Dictionary<Resource, double>();
        public readonly List<(int2 cell, ModuleType type)> Modules = new List<(int2, ModuleType)>();
        public readonly HashSet<int2> DeckCells = new HashSet<int2>();
        /// <summary>미소 운석에 맞아 고장 난 모듈의 칸 (작동하지 않는다, 망치로 고친다)</summary>
        public readonly HashSet<int2> Broken = new HashSet<int2>();
        public bool CabinAirOut;             // 거주 모듈 산소가 바닥남 (안에 있는 승무원이 질식)
        public double BatteryEnergy;         // [J]
        public double PowerGeneration, PowerDemand; // 최근 값 [W]
        public bool PowerShortage;
        public string LastWarning = "";
        public int Crew = 1;                 // 승무원 수 (멀티플레이 인원). 남은 일수 표시에 쓴다
        public int CabinCrew = 1;            // 거주 모듈·조종석 공기로 숨 쉬는 인원 (갑판의 우주복 착용자는 제외)
        public int Version;                  // 모듈 구성이 바뀌면 증가 (모델 재생성용)

        public static readonly int2[] CoreCells = { new int2(-1, -1), new int2(0, -1), new int2(-1, 0), new int2(0, 0) };

        public ShipSystems()
        {
            for (int x = -2; x <= 1; x++)
            for (int z = -2; z <= 1; z++)
                DeckCells.Add(new int2(x, z));
            // 출발 보급: 산소 7일, 물 4일, 식량 10일분, 수소 8 t, 반물질 연료 1.5 t, 금속 100 kg
            foreach (Resource r in Enum.GetValues(typeof(Resource))) Amount[r] = 0;
            Amount[Resource.Plastic] = 10;
            Amount[Resource.Copper] = 6;
            Amount[Resource.Oxygen] = 0.84 * 7;
            Amount[Resource.Water] = 10;
            Amount[Resource.Food] = 10;
            Amount[Resource.Hydrogen] = 8000;
            Amount[Resource.Antimatter] = 1500;
            Amount[Resource.Metal] = 100;
            BatteryEnergy = 0.5 * BatteryCapacity;
        }

        /// <summary>작동 중인 모듈 수 (고장 난 것은 빼고)</summary>
        public int Count(ModuleType t) { int n = 0; foreach (var m in Modules) if (m.type == t && !Broken.Contains(m.cell)) n++; return n; }
        public int CountBuilt(ModuleType t) { int n = 0; foreach (var m in Modules) if (m.type == t) n++; return n; }

        // ---- 용량 ----
        public double Capacity(Resource r)
        {
            switch (r)
            {
                case Resource.Oxygen: return 200;
                case Resource.Water: return 3000;
                case Resource.Food: return 400;
                case Resource.Hydrogen: return 20000 + 20000 * Count(ModuleType.Tank);
                case Resource.Antimatter: return 2000 + 30000 * Count(ModuleType.AntimatterTrap);
                case Resource.Metal: return 5000 + 2000 * Count(ModuleType.Crate);
                default:
                    var cat = ItemInfo.Of(r).Category;
                    if (cat == ItemCategory.Material) return 2000 + 2000 * Count(ModuleType.Crate);
                    if (cat == ItemCategory.Part) return 300 + 300 * Count(ModuleType.Crate);
                    return 50;
            }
        }

        public double BatteryCapacity => (20 + 200 * Count(ModuleType.Battery)) * 3.6e6; // 기본 20 kWh

        public double Add(Resource r, double kg)
        {
            double before = Amount[r];
            Amount[r] = math.clamp(before + kg, 0, Capacity(r));
            return Amount[r] - before;
        }

        // ---- 질량 ----
        public double DryMass
        {
            get
            {
                double m = HullMass;
                foreach (var cell in DeckCells) if (!IsBaseCell(cell)) m += ModuleSpec.All[ModuleType.DeckPlate].Mass;
                foreach (var mod in Modules) m += ModuleSpec.All[mod.type].Mass;
                return m;
            }
        }

        public double TotalMass
        {
            get
            {
                double m = DryMass;
                foreach (var kv in Amount) m += kv.Value;
                return m;
            }
        }



        // ---- 로켓 방정식 ----

        /// <summary>주 엔진이 남은 수소로 낼 수 있는 Δv (치올코프스키: Δv = Isp·g0·ln(m0/m1))</summary>
        public double MainEngineDeltaV => MainEngineIsp * G0 * Math.Log(TotalMass / (TotalMass - Amount[Resource.Hydrogen]));

        /// <summary>추진제 질량 유량 ṁ = F / (Isp·g0) [kg/s]</summary>
        public static double MainEngineMassFlow => MainEngineThrust / (MainEngineIsp * G0);

        /// <summary>
        /// 반물질 광자 로켓 (분사 속도 = c). 비상대론 영역: 연료 = m·(1 − e^(−Δv/c)).
        /// 상대론 영역은 신속도(rapidity) η로: 질량비 m0/m1 = e^η.
        /// </summary>
        public double AntimatterForRapidity(double rapidity) => TotalMass * (1 - Math.Exp(-rapidity));
        public double AntimatterForDeltaV(double deltaV) => AntimatterForRapidity(deltaV / SpeedOfLight);

        /// <summary>남은 반물질로 가능한 총 신속도 η = ln(m0/m1)</summary>
        public double AvailableRapidity => Math.Log(TotalMass / (TotalMass - Amount[Resource.Antimatter]));

        /// <summary>주 엔진 연소: 실제로 낸 추력 비율 (연료 부족이면 0)</summary>
        /// <summary>RCS 연소: 입력 크기(0~1)만큼. 실제로 낸 비율을 돌려준다</summary>
        public double BurnRcs(double magnitude, double dt)
        {
            if (magnitude <= 0) return 0;
            double need = RcsThrust / (RcsIsp * G0) * magnitude * dt;
            double have = Amount[Resource.Hydrogen];
            if (have <= 0) return 0;
            double frac = Math.Min(1, have / need);
            Amount[Resource.Hydrogen] = have - need * frac;
            return magnitude * frac;
        }

        /// <summary>갑판·모듈 구성의 해시 (불러오기·동기화로 구성이 바뀌면 모델을 다시 만든다)</summary>
        public int ContentHash
        {
            get
            {
                unchecked
                {
                    int h = 17;
                    var cells = new List<int2>(DeckCells);
                    cells.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
                    foreach (var c in cells) h = h * 31 + c.x * 1009 + c.y;
                    foreach (var (c, t) in Modules) h = h * 31 + (c.x * 1009 + c.y) * 17 + (int)t + (Broken.Contains(c) ? 7919 : 0);
                    return h;
                }
            }
        }

        public double BurnMainEngine(double throttle, double dt)
        {
            if (throttle <= 0) return 0;
            double need = MainEngineMassFlow * throttle * dt;
            double have = Amount[Resource.Hydrogen];
            if (have <= 0) { LastWarning = "Out of hydrogen propellant!"; return 0; }
            double frac = Math.Min(1, have / need);
            Amount[Resource.Hydrogen] = have - need * frac;
            return throttle * frac;
        }

        // ---- 전력·생명 유지 ----

        public double SolarPower(double flux) =>
            flux * SolarEfficiency * (BaseSolarArea + 40 * Count(ModuleType.Solar));

        /// <summary>
        /// 시간 dt [s] 진행. 순서: 발전 → 모듈 가동(전력 우선순위) → 승무원 소비 → 건강.
        /// 고배속을 위해 큰 dt도 다룰 수 있도록 선형 비율로 계산한다.
        /// </summary>
        public void Tick(double dt, in ShipEnvironment env)
        {
            if (dt <= 0) return;
            LastWarning = "";
            double factor = (env.Cryosleep ? CryosleepFactor : 1.0) * Math.Max(0, CabinCrew);

            // 1. 전력: 발전량과 우선순위별 부하
            double gen = BimodalReactorPower + SolarPower(env.StarFlux) + 500000 * Count(ModuleType.Reactor);
            var loads = new List<(string name, double watts)>
            {
                ("life support", BaseLoad * (env.Cryosleep ? 0.25 : 1)),
                ("recycler", Count(ModuleType.Recycler) * ModuleSpec.All[ModuleType.Recycler].PowerDraw),
                ("hydroponics", Count(ModuleType.Hydroponics) * ModuleSpec.All[ModuleType.Hydroponics].PowerDraw),
                ("drill", env.Drilling && env.Landed ? DrillPower : 0),
                ("traps", env.InMagnetosphere ? Count(ModuleType.AntimatterTrap) * ModuleSpec.All[ModuleType.AntimatterTrap].PowerDraw : 0),
                ("electrolyzer", Count(ModuleType.Electrolyzer) * ModuleSpec.All[ModuleType.Electrolyzer].PowerDraw),
            };
            double available = gen + BatteryEnergy / dt; // 이번 스텝에 쓸 수 있는 최대 전력
            var running = new Dictionary<string, double>();
            double used = 0;
            foreach (var (name, w) in loads)
            {
                // 전기분해는 남는 발전량으로만 돌린다 (배터리를 비워 생명 유지가 멈추지 않도록)
                double budget = name == "electrolyzer" ? gen : available;
                double share = w <= 0 ? 0 : math.saturate((budget - used) / w);
                running[name] = share;
                used += w * share;
            }
            BatteryEnergy = math.clamp(BatteryEnergy + (gen - used) * dt, 0, BatteryCapacity);
            PowerGeneration = gen;
            PowerDemand = 0; foreach (var l in loads) PowerDemand += l.watts;
            PowerShortage = PowerDemand > gen + 1 && BatteryEnergy <= 1;

            // 2. 채굴
            if (env.Drilling && env.Landed)
            {
                Add(Resource.Water, env.MiningWaterRate * running["drill"] * dt);
                Add(Resource.Metal, env.MiningMetalRate * running["drill"] * dt);
                if (env.MiningExtra != null)
                    foreach (var (res, rate) in env.MiningExtra) Add(res, rate * running["drill"] * dt);
            }

            // 3. 반물질 수집
            if (env.InMagnetosphere)
                Add(Resource.Antimatter, AntimatterHarvestPerTrap * Count(ModuleType.AntimatterTrap) * env.MagnetosphereStrength * running["traps"] * dt);

            // 4. 수경 재배
            int hydro = Count(ModuleType.Hydroponics);
            if (hydro > 0)
            {
                double h = hydro * running["hydroponics"] * dt;
                double waterNeed = HydroponicsWater * h;
                double ok = Amount[Resource.Water] >= waterNeed ? 1 : Amount[Resource.Water] / Math.Max(waterNeed, 1e-9);
                Amount[Resource.Water] -= waterNeed * ok;
                Add(Resource.Food, HydroponicsFood * h * ok);
                Add(Resource.Oxygen, HydroponicsO2 * h * ok);
            }

            // 5. 전기분해: 물 1 kg → 산소 0.889 kg + 수소 0.111 kg (질량비 16:2)
            int elec = Count(ModuleType.Electrolyzer);
            if (elec > 0)
            {
                // 제어 규칙: 수소 탱크에 자리가 있을 때만 (산소는 부산물), 마실 물 60일분은 남긴다
                double reserve = Math.Max(WaterPerDay * 60, 100);
                double h2Room = Math.Max(0, Capacity(Resource.Hydrogen) - Amount[Resource.Hydrogen]) / 0.111;
                double water = Math.Min(Math.Min(Math.Max(Amount[Resource.Water] - reserve, 0), h2Room),
                                        ElectrolysisRate * elec * running["electrolyzer"] * dt);
                Amount[Resource.Water] -= water;
                Add(Resource.Oxygen, water * 0.889);
                Add(Resource.Hydrogen, water * 0.111);
            }

            // 6. 거주 모듈 공기: 안에 있는 승무원이 숨 쉰 산소 (식량·물은 각자 먹고 마신다 — PlayerState)
            double o2Short = Consume(Resource.Oxygen, O2PerDay / Day * factor * dt);
            CabinAirOut = o2Short > 0 || (Amount[Resource.Oxygen] <= 0 && CabinCrew > 0);
            if (CabinAirOut) LastWarning = "Habitat out of oxygen!";
            if (PowerShortage && LastWarning.Length == 0) LastWarning = "Power shortage — modules throttled";
        }

        /// <summary>소비하고 부족분 비율(0~1)을 돌려준다</summary>
        private double Consume(Resource r, double kg)
        {
            if (kg <= 0) return 0;
            double have = Amount[r];
            if (have >= kg) { Amount[r] = have - kg; return 0; }
            Amount[r] = 0;
            return (kg - have) / kg;
        }

        /// <summary>남은 일수 (현재 소비율, 재활용 반영)</summary>
        public double DaysLeft(Resource r)
        {
            switch (r)
            {
                case Resource.Oxygen:
                    double o2Net = O2PerDay * Crew - HydroponicsO2 * Day * Count(ModuleType.Hydroponics);
                    return o2Net <= 0 ? double.PositiveInfinity : Amount[r] / o2Net;
                case Resource.Water:
                    double rec = Count(ModuleType.Recycler) > 0 ? RecyclerRecovery : 0;
                    return Amount[r] / (WaterPerDay * Crew * (1 - rec));
                case Resource.Food:
                    double fNet = FoodPerDay * Crew - HydroponicsFood * Day * Count(ModuleType.Hydroponics);
                    return fNet <= 0 ? double.PositiveInfinity : Amount[r] / fNet;
                default: return double.PositiveInfinity;
            }
        }

        // ---- 건설 ----

        public bool CanBuild(ModuleType t, out string reason)
        {
            var spec = ModuleSpec.All[t];
            if (Amount[Resource.Metal] < spec.MetalCost) { reason = ProperTime.Game.Loc.F("needs {0} kg metal", spec.MetalCost.ToString("N0")); return false; }
            if (t != ModuleType.DeckPlate && FreeCell() == null) { reason = ProperTime.Game.Loc.T("no free deck plate — expand the deck"); return false; }
            reason = "";
            return true;
        }

        public static bool IsBaseCell(int2 c) => c.x >= -2 && c.x <= 1 && c.y >= -2 && c.y <= 1;

        /// <summary>정해진 칸에 지을 수 있는가 (직접 놓는 건설). 갑판 판은 기존 갑판에 맞닿은 빈 칸에.</summary>
        public bool CanPlace(ModuleType t, int2 cell, out string reason)
        {
            reason = "";
            if (t == ModuleType.DeckPlate)
            {
                if (DeckCells.Contains(cell)) { reason = ProperTime.Game.Loc.T("already a deck plate here"); return false; }
                bool touching = DeckCells.Contains(cell + new int2(1, 0)) || DeckCells.Contains(cell + new int2(-1, 0)) ||
                                DeckCells.Contains(cell + new int2(0, 1)) || DeckCells.Contains(cell + new int2(0, -1));
                if (!touching) { reason = ProperTime.Game.Loc.T("must touch the deck"); return false; }
                if (math.abs(cell.x) > 12 || math.abs(cell.y) > 12) { reason = ProperTime.Game.Loc.T("too far from the core"); return false; }
                return true;
            }
            if (!DeckCells.Contains(cell)) { reason = ProperTime.Game.Loc.T("needs a deck plate"); return false; }
            if (Array.IndexOf(CoreCells, cell) >= 0) { reason = ProperTime.Game.Loc.T("habitat is here"); return false; }
            foreach (var m in Modules) if (m.cell.Equals(cell)) { reason = ProperTime.Game.Loc.T("slot occupied"); return false; }
            return true;
        }

        /// <summary>정해진 칸에 짓기. 금속은 호출하는 쪽이 낸다 (개인 인벤토리 → 배 저장고 순)</summary>
        public bool PlaceAt(ModuleType t, int2 cell)
        {
            if (!CanPlace(t, cell, out _)) return false;
            if (t == ModuleType.DeckPlate) DeckCells.Add(cell);
            else Modules.Add((cell, t));
            Version++;
            return true;
        }

        /// <summary>
        /// 철거: 칸에 모듈이 있으면 모듈을, 없으면 (기본 갑판이 아닌) 갑판 판을 뜯는다.
        /// 갑판 판은 떼어내도 나머지 갑판이 서로 이어져 있을 때만. 금속의 절반을 돌려받는다 (돌려받을 양 반환, 실패 시 −1).
        /// </summary>
        public (Resource res, double amount)[] Demolish(int2 cell, out string what)
        {
            what = "";
            for (int i = 0; i < Modules.Count; i++)
                if (Modules[i].cell.Equals(cell))
                {
                    var t = Modules[i].type;
                    Modules.RemoveAt(i);
                    Broken.Remove(cell);
                    Version++;
                    what = ModuleSpec.All[t].Name;
                    return Refund(t);
                }
            if (!DeckCells.Contains(cell) || IsBaseCell(cell)) return null;
            DeckCells.Remove(cell);
            if (!DeckConnected()) { DeckCells.Add(cell); return null; }
            Version++;
            what = ModuleSpec.All[ModuleType.DeckPlate].Name;
            return Refund(ModuleType.DeckPlate);
        }

        /// <summary>철거하면 비용의 절반을 돌려받는다 (부품은 내림)</summary>
        public static (Resource res, double amount)[] Refund(ModuleType t)
        {
            var list = new List<(Resource, double)>();
            foreach (var (res, amount) in ModuleSpec.All[t].Costs)
            {
                double back = ItemInfo.Of(res).Unit ? Math.Floor(amount * 0.5) : amount * 0.5;
                if (back > 0) list.Add((res, back));
            }
            return list.ToArray();
        }

        private bool DeckConnected()
        {
            var seen = new HashSet<int2>();
            var queue = new Queue<int2>();
            queue.Enqueue(new int2(0, 0));
            seen.Add(new int2(0, 0));
            var dirs = new[] { new int2(1, 0), new int2(-1, 0), new int2(0, 1), new int2(0, -1) };
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                foreach (var d in dirs)
                {
                    var n = c + d;
                    if (DeckCells.Contains(n) && seen.Add(n)) queue.Enqueue(n);
                }
            }
            return seen.Count == DeckCells.Count;
        }

        public bool Build(ModuleType t)
        {
            if (!CanBuild(t, out _)) return false;
            Amount[Resource.Metal] -= ModuleSpec.All[t].MetalCost;
            if (t == ModuleType.DeckPlate) DeckCells.Add(NextDeckCell());
            else Modules.Add((FreeCell().Value, t));
            Version++;
            return true;
        }

        /// <summary>모듈이 없는 갑판 칸 (중앙 거주 구역 제외). 안쪽부터 채운다.</summary>
        public int2? FreeCell()
        {
            int2? best = null;
            float bestD = float.MaxValue;
            foreach (var c in DeckCells)
            {
                if (Array.IndexOf(CoreCells, c) >= 0) continue;
                bool used = false;
                foreach (var m in Modules) if (m.cell.Equals(c)) { used = true; break; }
                if (used) continue;
                float d = math.lengthsq(new float2(c.x + 0.5f, c.y + 0.5f)) + c.x * 0.001f + c.y * 0.0001f;
                if (d < bestD) { bestD = d; best = c; }
            }
            return best;
        }

        /// <summary>새 갑판 판을 붙일 자리: 기존 갑판에 맞닿은 칸 중 중심에서 가장 가까운 곳 (래프트처럼 바깥으로 자란다)</summary>
        public int2 NextDeckCell()
        {
            int2 best = default;
            float bestD = float.MaxValue;
            var dirs = new[] { new int2(1, 0), new int2(-1, 0), new int2(0, 1), new int2(0, -1) };
            foreach (var c in DeckCells)
            foreach (var d in dirs)
            {
                var n = c + d;
                if (DeckCells.Contains(n)) continue;
                float dist = math.lengthsq(new float2(n.x + 0.5f, n.y + 0.5f)) + n.x * 0.001f + n.y * 0.0001f;
                if (dist < bestD) { bestD = dist; best = n; }
            }
            return best;
        }
    }
}
