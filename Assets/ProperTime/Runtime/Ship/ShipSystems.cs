using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace ProperTime.Ship
{
    public enum Resource { Oxygen, Water, Food, Hydrogen, Antimatter, Metal }

    public enum ModuleType { DeckPlate, Solar, Battery, Recycler, Electrolyzer, Hydroponics, Tank, Reactor, AntimatterTrap }

    /// <summary>건설 가능한 모듈 정의. 수치는 실제 우주 장비를 참고했다.</summary>
    public sealed class ModuleSpec
    {
        public ModuleType Type;
        public string Name;
        public string Description;
        public double MetalCost;      // [kg]
        public double Mass;           // [kg]
        public double PowerDraw;      // 가동 시 소비 전력 [W]

        public static readonly Dictionary<ModuleType, ModuleSpec> All = new Dictionary<ModuleType, ModuleSpec>
        {
            [ModuleType.DeckPlate] = new ModuleSpec { Type = ModuleType.DeckPlate, Name = "Deck plate", MetalCost = 150, Mass = 400,
                Description = "2.4 m deck section. More room for modules." },
            [ModuleType.Solar] = new ModuleSpec { Type = ModuleType.Solar, Name = "Solar array", MetalCost = 120, Mass = 300,
                Description = "40 m² GaAs cells, 30% efficient: 16 kW at 1 AU (falls as 1/d²)." },
            [ModuleType.Battery] = new ModuleSpec { Type = ModuleType.Battery, Name = "Battery", MetalCost = 100, Mass = 1200,
                Description = "200 kWh Li-ion (170 Wh/kg). Rides through night and shadow." },
            [ModuleType.Recycler] = new ModuleSpec { Type = ModuleType.Recycler, Name = "Water recycler", MetalCost = 150, Mass = 800, PowerDraw = 1000,
                Description = "Recovers 90% of used water (ISS WRS-class)." },
            [ModuleType.Electrolyzer] = new ModuleSpec { Type = ModuleType.Electrolyzer, Name = "Electrolyzer", MetalCost = 150, Mass = 600, PowerDraw = 550000,
                Description = "Water → O2 + H2 fuel, 5.5 kWh per kg. Up to 100 kg/h with 550 kW — runs on spare power only." },
            [ModuleType.Hydroponics] = new ModuleSpec { Type = ModuleType.Hydroponics, Name = "Hydroponics bay", MetalCost = 200, Mass = 1500, PowerDraw = 6000,
                Description = "Grows 1.2 kg food/day, also makes 0.6 kg O₂/day." },
            [ModuleType.Tank] = new ModuleSpec { Type = ModuleType.Tank, Name = "LH₂ tank", MetalCost = 250, Mass = 2000,
                Description = "+20 t liquid hydrogen capacity." },
            [ModuleType.Reactor] = new ModuleSpec { Type = ModuleType.Reactor, Name = "Fission reactor", MetalCost = 600, Mass = 6000,
                Description = "500 kWe reactor (Prometheus-class). Works anywhere." },
            [ModuleType.AntimatterTrap] = new ModuleSpec { Type = ModuleType.AntimatterTrap, Name = "Antimatter trap", MetalCost = 400, Mass = 2500, PowerDraw = 5000,
                Description = "Magnetic scoop + Penning trap. Harvests antiprotons inside gas-giant magnetospheres." },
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

        // ---- 상태 ----
        public readonly Dictionary<Resource, double> Amount = new Dictionary<Resource, double>();
        public readonly List<(int2 cell, ModuleType type)> Modules = new List<(int2, ModuleType)>();
        public readonly HashSet<int2> DeckCells = new HashSet<int2>();
        public double Health = 1.0;          // 0이면 사망
        public double BatteryEnergy;         // [J]
        public double PowerGeneration, PowerDemand; // 최근 값 [W]
        public bool PowerShortage;
        public string LastWarning = "";
        public int Version;                  // 모듈 구성이 바뀌면 증가 (모델 재생성용)

        public static readonly int2[] CoreCells = { new int2(-1, -1), new int2(0, -1), new int2(-1, 0), new int2(0, 0) };

        public ShipSystems()
        {
            for (int x = -2; x <= 1; x++)
            for (int z = -2; z <= 1; z++)
                DeckCells.Add(new int2(x, z));
            // 출발 보급: 산소 7일, 물 4일, 식량 10일분, 수소 8 t, 반물질 연료 1.5 t, 금속 100 kg
            Amount[Resource.Oxygen] = 0.84 * 7;
            Amount[Resource.Water] = 10;
            Amount[Resource.Food] = 10;
            Amount[Resource.Hydrogen] = 8000;
            Amount[Resource.Antimatter] = 1500;
            Amount[Resource.Metal] = 100;
            BatteryEnergy = 0.5 * BatteryCapacity;
        }

        public int Count(ModuleType t) { int n = 0; foreach (var m in Modules) if (m.type == t) n++; return n; }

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
                case Resource.Metal: return 5000;
                default: return 0;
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

        private static bool IsBaseCell(int2 c) => c.x >= -2 && c.x <= 1 && c.y >= -2 && c.y <= 1;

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
            if (dt <= 0 || Health <= 0) return; // 사망 후에는 아무것도 하지 않는다
            LastWarning = "";
            double factor = env.Cryosleep ? CryosleepFactor : 1.0;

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

            // 6. 승무원 소비
            double o2 = O2PerDay / Day * factor * dt;
            double waterUse = WaterPerDay / Day * factor * dt;
            double food = FoodPerDay / Day * factor * dt;
            double recovered = Count(ModuleType.Recycler) > 0 ? RecyclerRecovery * running["recycler"] : 0;
            double netWater = waterUse * (1 - recovered);

            double o2Short = Consume(Resource.Oxygen, o2);
            double waterShort = Consume(Resource.Water, netWater);
            double foodShort = Consume(Resource.Food, food);

            // 7. 건강: 산소 없음 → 몇 분, 물 없음 → 약 3일, 식량 없음 → 약 3주 (인간 생존 한계)
            double damagePerSecond = 0;
            if (o2Short > 0) { damagePerSecond += 1.0 / 240; LastWarning = "NO OXYGEN — suffocating!"; }
            if (waterShort > 0) { damagePerSecond += 1.0 / (3 * Day); LastWarning = LastWarning.Length > 0 ? LastWarning : "Out of water — dehydrating!"; }
            if (foodShort > 0) { damagePerSecond += 1.0 / (21 * Day); LastWarning = LastWarning.Length > 0 ? LastWarning : "Out of food — starving!"; }
            if (damagePerSecond > 0) Health -= damagePerSecond * dt * (env.Cryosleep ? CryosleepFactor : 1);
            else Health = Math.Min(1, Health + dt / (2 * Day));
            Health = Math.Max(0, Health);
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
                    double o2Net = O2PerDay - HydroponicsO2 * Day * Count(ModuleType.Hydroponics);
                    return o2Net <= 0 ? double.PositiveInfinity : Amount[r] / o2Net;
                case Resource.Water:
                    double rec = Count(ModuleType.Recycler) > 0 ? RecyclerRecovery : 0;
                    return Amount[r] / (WaterPerDay * (1 - rec));
                case Resource.Food:
                    double fNet = FoodPerDay - HydroponicsFood * Day * Count(ModuleType.Hydroponics);
                    return fNet <= 0 ? double.PositiveInfinity : Amount[r] / fNet;
                default: return double.PositiveInfinity;
            }
        }

        // ---- 건설 ----

        public bool CanBuild(ModuleType t, out string reason)
        {
            var spec = ModuleSpec.All[t];
            if (Amount[Resource.Metal] < spec.MetalCost) { reason = $"needs {spec.MetalCost:N0} kg metal"; return false; }
            if (t != ModuleType.DeckPlate && FreeCell() == null) { reason = "no free deck plate — expand the deck"; return false; }
            reason = "";
            return true;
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
