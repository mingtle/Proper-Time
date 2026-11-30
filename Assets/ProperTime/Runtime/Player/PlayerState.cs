using System;
using System.IO;
using ProperTime.Ship;

namespace ProperTime.Player
{
    /// <summary>
    /// 인벤토리 칸 하나: 자원 종류와 양 [kg]. 0번 칸은 항상 망치(건설 도구).
    /// </summary>
    public struct Slot
    {
        public bool Used;
        public Resource Item;
        public double Kg;
    }

    /// <summary>
    /// 승무원 한 명의 생존 상태 (래프트처럼 사람마다 따로).
    ///
    /// 갑판은 진공이라 우주복을 입고 있다:
    ///   · 우주복 산소: NASA EMU 기준 약 8시간 (0.28 kg). 조종석(여압)에 앉거나 거주 모듈 문에서 채운다
    ///   · 포만감·수분: 하루에 0 → 1 (NASA: 식량 1 kg/일, 물 2.5 kg/일 — 0.25 kg 먹으면 +25%)
    ///   · 바닥나면 체력이 줄어든다: 산소 약 4분, 물 약 3일, 식량 약 3주 (인간 생존 한계)
    /// 체력이 0이 되면 쓰러지고, 거주 모듈의 공기가 남아 있으면 10초 뒤 거주 모듈에서 다시 일어난다 (소지품은 잃는다).
    /// </summary>
    public sealed class PlayerState
    {
        public const int HotbarCount = 8;   // 화면 아래 단축 칸 (1–8)
        public const int SlotCount = 20;    // 단축 칸 + 가방 12칸
        public const double SuitO2Capacity = 0.84 / 24 * 8;   // 8시간분 [kg]
        public const double RespawnSeconds = 10;
        public const double RespawnHealth = 0.5, ReviveHealth = 0.3; // 거주 모듈에서 깨어남 / 동료가 살려 줌 (체력으로 구분)
        public const double FoodPerKg = 1.0, WaterPerKg = 1.0 / 2.5; // 1 kg 먹으면 포만감 +100%, 물 1 kg = +40%

        public static double StackLimit(Resource r) => ItemInfo.Of(r).Stack;

        public string Name = "";
        public double Health = 1, Food = 1, Water = 1, SuitO2 = SuitO2Capacity;
        public double DownTimer;          // > 0이면 쓰러진 상태 (남은 초)
        public readonly Slot[] Slots = new Slot[SlotCount];
        public string LastWarning = "";

        /// <summary>쓰러짐 (체력 0). DownTimer가 0이 되고 거주 모듈에 공기가 있으면 다시 일어난다</summary>
        public bool Down => Health <= 0;

        // ---------------- 인벤토리 ----------------

        public double Count(Resource r)
        {
            double n = 0;
            for (int i = 1; i < SlotCount; i++) if (Slots[i].Used && Slots[i].Item == r) n += Slots[i].Kg;
            return n;
        }

        /// <summary>넣을 수 있는 만큼 넣고, 넣은 양을 돌려준다 (같은 종류 칸부터 채우고 빈 칸 사용)</summary>
        public double Add(Resource r, double kg)
        {
            double left = kg, limit = StackLimit(r);
            for (int pass = 0; pass < 2 && left > 1e-9; pass++)
                for (int i = 1; i < SlotCount && left > 1e-9; i++)
                {
                    ref var s = ref Slots[i];
                    if (pass == 0 && !(s.Used && s.Item == r)) continue;
                    if (pass == 1 && s.Used) continue;
                    if (!s.Used) { s.Used = true; s.Item = r; s.Kg = 0; }
                    double put = Math.Min(left, limit - s.Kg);
                    s.Kg += put;
                    left -= put;
                }
            return kg - left;
        }

        /// <summary>꺼낼 수 있는 만큼 꺼내고, 꺼낸 양을 돌려준다</summary>
        public double Remove(Resource r, double kg)
        {
            double left = kg;
            for (int i = SlotCount - 1; i >= 1 && left > 1e-9; i--)
            {
                ref var s = ref Slots[i];
                if (!s.Used || s.Item != r) continue;
                double take = Math.Min(left, s.Kg);
                s.Kg -= take;
                left -= take;
                if (s.Kg <= 1e-9) s = default;
            }
            return kg - left;
        }

        /// <summary>두 칸 바꾸기 (0번 망치 칸은 고정)</summary>
        public void Swap(int a, int b)
        {
            if (a <= 0 || b <= 0 || a >= SlotCount || b >= SlotCount || a == b) return;
            if (Slots[a].Used && Slots[b].Used && Slots[a].Item == Slots[b].Item)
            {
                double move = Math.Min(Slots[a].Kg, StackLimit(Slots[a].Item) - Slots[b].Kg); // 같은 물건이면 합친다
                Slots[b].Kg += move; Slots[a].Kg -= move;
                if (Slots[a].Kg <= 1e-9) Slots[a] = default;
                return;
            }
            (Slots[a], Slots[b]) = (Slots[b], Slots[a]);
        }

        public bool Has(Resource r) => Count(r) > 1e-9;

        public void Clear() { for (int i = 1; i < SlotCount; i++) Slots[i] = default; }

        /// <summary>
        /// 칸의 물건 사용: 식량 0.25 kg 먹기, 물 0.5 kg 마시기, 산소로 우주복 채우기. 쓴 양을 돌려준다.
        /// </summary>
        public double Use(int slot)
        {
            if (slot <= 0 || slot >= SlotCount || !Slots[slot].Used || Down) return 0;
            var s = Slots[slot];
            double used = 0;
            switch (s.Item)
            {
                case Resource.Food:
                    used = Math.Min(Math.Min(0.25, s.Kg), (1 - Food) / FoodPerKg);
                    Food = Math.Min(1, Food + used * FoodPerKg);
                    break;
                case Resource.Water:
                    used = Math.Min(Math.Min(0.5, s.Kg), (1 - Water) / WaterPerKg);
                    Water = Math.Min(1, Water + used * WaterPerKg);
                    break;
                case Resource.Oxygen:
                    used = Math.Min(s.Kg, SuitO2Capacity - SuitO2);
                    SuitO2 += used;
                    break;
            }
            if (used > 0) Remove(s.Item, used);
            return used;
        }

        // ---------------- 생존 ----------------

        public struct Conditions
        {
            public bool InsidePressurized;  // 조종석(여압) 안 — 숨은 거주 모듈 공기로 쉰다
            public bool CabinAirOut;        // 거주 모듈 산소가 바닥남
            public bool BreathableOutside;  // 숨 쉴 수 있는 대기 (지구형 행성 표면)
            public bool Cryosleep;          // 동면: 소모·피해 2%
            /// <summary>
            /// 생존 속도 배율 (설정). 1 = 실제 인체 수치. 24 = 몸의 하루가 1시간 (우주복 8시간 → 20분).
            /// 질식(약 4분)은 배율과 상관없이 실제 그대로다.
            /// </summary>
            public double Pace;
        }

        /// <summary>시간 dt [s] 진행. 체력이 0이 되면 쓰러진다 (true 반환)</summary>
        public bool Tick(double dt, in Conditions c)
        {
            if (dt <= 0) return false;
            if (Down)
            {
                DownTimer = Math.Max(0, DownTimer - dt);
                return false;
            }
            LastWarning = "";
            double slow = c.Cryosleep ? ShipSystems.CryosleepFactor : 1;
            double pace = c.Pace > 0 ? c.Pace : 1;
            double days = dt / ShipSystems.Day * slow * pace;
            Food = Math.Max(0, Food - days);
            Water = Math.Max(0, Water - days);

            bool suffocating;
            if (c.InsidePressurized || c.Cryosleep) suffocating = c.CabinAirOut;
            else if (c.BreathableOutside) suffocating = false;
            else
            {
                SuitO2 = Math.Max(0, SuitO2 - ShipSystems.O2PerDay * days);
                suffocating = SuitO2 <= 0;
            }

            double dmg = 0;
            if (suffocating) { dmg += 1.0 / 240; LastWarning = c.InsidePressurized ? "NO OXYGEN — suffocating!" : "Suit oxygen empty — suffocating!"; }
            if (Water <= 0) { dmg += pace / (3 * ShipSystems.Day); if (LastWarning.Length == 0) LastWarning = "Out of water — dehydrating!"; }
            if (Food <= 0) { dmg += pace / (21 * ShipSystems.Day); if (LastWarning.Length == 0) LastWarning = "Out of food — starving!"; }
            if (!c.InsidePressurized && !c.BreathableOutside && !c.Cryosleep && SuitO2 < SuitO2Capacity * 0.15 && LastWarning.Length == 0)
                LastWarning = "Suit oxygen low — refill at the habitat door or the cockpit";

            if (dmg > 0) Health -= dmg * dt * slow;
            else if (Food > 0.2 && Water > 0.2) Health = Math.Min(1, Health + dt / (6 * 3600.0)); // 6시간에 완전 회복
            if (Health > 0) return false;
            Health = 0;
            DownTimer = RespawnSeconds;
            return true;
        }

        /// <summary>쓰러졌다 거주 모듈에서 깨어남: 소지품은 잃고 체력 절반, 우주복 가득</summary>
        public void Respawn()
        {
            DownTimer = 0;
            Health = RespawnHealth;
            Food = Math.Max(Food, 0.5);
            Water = Math.Max(Water, 0.5);
            SuitO2 = SuitO2Capacity;
            Clear();
        }

        /// <summary>동면·고배속 중: 승무원은 거주 모듈 안에서 쉰다 — 배의 저장고에서 먹고 마신다</summary>
        public void EatFromStores(ShipSystems ship)
        {
            if (Food < 0.6) Food += ship.Add(Resource.Food, -(1 - Food) / FoodPerKg) * -FoodPerKg;
            if (Water < 0.6)
            {
                double drank = -ship.Add(Resource.Water, -(1 - Water) / WaterPerKg);
                Water += drank * WaterPerKg;
                if (ship.Count(ModuleType.Recycler) > 0) ship.Add(Resource.Water, drank * ShipSystems.RecyclerRecovery);
            }
            SuitO2 = SuitO2Capacity;
        }

        // ---------------- 저장·동기화 ----------------

        public void Write(BinaryWriter w)
        {
            w.Write(Name ?? ""); w.Write(Health); w.Write(Food); w.Write(Water); w.Write(SuitO2); w.Write(DownTimer);
            for (int i = 0; i < HotbarCount; i++) { w.Write(Slots[i].Used); w.Write((int)Slots[i].Item); w.Write(Slots[i].Kg); }
            w.Write(LastWarning ?? "");
        }

        /// <summary>가방 칸 (9번 이후). 예전 저장 형식과 맞추려고 따로 쓴다</summary>
        public void WriteExtra(BinaryWriter w)
        {
            w.Write(SlotCount - HotbarCount);
            for (int i = HotbarCount; i < SlotCount; i++) { w.Write(Slots[i].Used); w.Write((int)Slots[i].Item); w.Write(Slots[i].Kg); }
        }

        public void ReadExtra(BinaryReader r)
        {
            int n = r.ReadInt32();
            for (int k = 0; k < n; k++)
            {
                var slot = new Slot { Used = r.ReadBoolean(), Item = (Resource)r.ReadInt32(), Kg = r.ReadDouble() };
                if (HotbarCount + k < SlotCount) Slots[HotbarCount + k] = slot;
            }
        }

        public static PlayerState Read(BinaryReader r)
        {
            var p = new PlayerState
            {
                Name = r.ReadString(), Health = r.ReadDouble(), Food = r.ReadDouble(), Water = r.ReadDouble(),
                SuitO2 = r.ReadDouble(), DownTimer = r.ReadDouble(),
            };
            for (int i = 0; i < HotbarCount; i++) p.Slots[i] = new Slot { Used = r.ReadBoolean(), Item = (Resource)r.ReadInt32(), Kg = r.ReadDouble() };
            p.LastWarning = r.ReadString();
            return p;
        }

        public PlayerState Clone()
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) { Write(w); WriteExtra(w); }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var p = Read(r);
            p.ReadExtra(r);
            return p;
        }
    }
}
