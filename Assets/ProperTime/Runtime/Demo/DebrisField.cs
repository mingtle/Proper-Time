using System;
using System.Collections.Generic;
using System.IO;
using ProperTime.Core;
using ProperTime.Game;
using ProperTime.Physics;
using ProperTime.Ship;
using ProperTime.World;
using Unity.Mathematics;
using UnityEngine;

namespace ProperTime.Demo
{
    /// <summary>
    /// 궤도를 떠도는 잔해 — 래프트의 "바다에 떠다니는 쓰레기"에 해당.
    /// 지구 궤도: 실제로 수만 개가 도는 우주 쓰레기(금속)와 버려진 보급 캡슐(물·식량·산소).
    /// 다른 천체 궤도: 얼음 조각(물)과 암석 파편(금속).
    /// 잔해는 우주선과 비슷한 궤도에 놓여 같은 중력을 받으며 천천히 멀어지거나 다가온다.
    /// 갈고리(F)로 250 m 안의 잔해를 끌어당겨 회수한다.
    /// 멀티플레이: 생성·회수는 호스트만, 참가자는 ApplyRemote로 같은 잔해를 보여 준다.
    /// </summary>
    public sealed class DebrisField
    {
        public const double HookRange = 60; // 기본 갈고리 줄 길이 (티타늄 110 m)
        public const int MaxAlive = 9;
        /// <summary>잔해 흐름: 래프트의 바다처럼 잔해가 한 방향으로 뗏목 옆을 흘러 지나간다 (궤도가 조금씩 다른 파편 띠)</summary>
        private double3 _flowDir;
        private double _flowTurn;

        public enum Kind { Capsule = 0, Foil = 1, Metal = 2, Ice = 3, Rock = 4, Panel = 5, Asteroid = 6, Derelict = 7 }

        public sealed class Item
        {
            public int Id;
            public Kind Kind;
            public float Size;
            public double3 Pos, Vel;
            public Transform Visual;
            public Vector3 Spin;
            public string Label;
            public (Resource res, double kg)[] Contents;
            public string Station;   // 버려진 정거장이면 그 천체 이름
        }

        public readonly List<Item> Items = new List<Item>();
        private readonly Material _metal, _foil, _ice, _rock, _capsule, _panel, _asteroid, _accent, _beacon;
        private double _spawnTimer = 5;
        private DeterministicRandom _rng = new DeterministicRandom(0xDEB815);
        private int _nextId = 1;
        public Item Hooked { get; private set; }
        public string LastHookedStation;
        /// <summary>마지막으로 회수한 잔해 (알림용): 이름, 내용물 목록</summary>
        public string LastHookedLabel;
        public (Resource res, double kg)[] LastHookedContents;

        public DebrisField(Material lit)
        {
            Material M(Color c, float s, float metal) { var m = new Material(lit) { color = c }; m.SetFloat("_Smoothness", s); m.SetFloat("_Metallic", metal); return m; }
            _metal = M(new Color(0.55f, 0.56f, 0.58f), 0.6f, 0.9f);
            _foil = M(new Color(0.85f, 0.65f, 0.2f), 0.85f, 1f);
            _ice = M(new Color(0.8f, 0.9f, 1f), 0.9f, 0f);
            _rock = M(new Color(0.35f, 0.32f, 0.3f), 0.2f, 0f);
            _capsule = M(new Color(0.95f, 0.95f, 0.95f), 0.5f, 0f);
            _panel = M(new Color(0.08f, 0.14f, 0.4f), 0.85f, 0.3f);
            _asteroid = M(new Color(0.42f, 0.38f, 0.34f), 0.55f, 0.75f);
            _accent = M(new Color(0.9f, 0.35f, 0.1f), 0.4f, 0f);
            _beacon = M(new Color(1f, 0.2f, 0.1f), 0.9f, 0f);
            _beacon.EnableKeyword("_EMISSION");
            _beacon.SetColor("_EmissionColor", new Color(3f, 0.5f, 0.2f));
        }

        private static void Kill(UnityEngine.Object o)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        public void Clear()
        {
            foreach (var it in Items) Kill(it.Visual.gameObject);
            Items.Clear();
            Hooked = null;
            State = HookState.Idle;
        }

        /// <summary>
        /// 매 스텝(호스트): 잔해 궤도 적분, 생성·제거, 갈고리 처리. 회수한 자원은 ship에 더한다.
        /// inOrbit = 우주선이 궤도 비행 중(착륙·항해·자동 조종 아님)
        /// </summary>
        // ---------------- 갈고리 (던지기 → 걸기 → 감기) ----------------

        public enum HookState : byte { Idle, Flying, Reeling, Returning }
        public HookState State { get; private set; }
        public double3 HookPos, HookVel;
        public int HookOwner;
        private double _ropeMax = 60, _reelSpeed = 6;
        private double3 _hookRel, _hookRelVel;
        private bool _relInit;
        public const double BasicRope = 60, TitaniumRope = 110;

        /// <summary>
        /// 갈고리 던지기 (호스트). from = 던지는 손의 위치(월드), dir = 조준 방향, power 0~1 (F를 누른 시간).
        /// 던지는 속도 15~50 m/s, 줄 길이 60 m (티타늄 갈고리 110 m).
        /// </summary>
        public bool Throw(double3 from, double3 dir, double power, double3 shipPos, double3 shipVel, bool titanium, int owner)
        {
            if (State != HookState.Idle || math.lengthsq(dir) < 1e-6) return false;
            _ropeMax = titanium ? TitaniumRope : BasicRope;
            _reelSpeed = titanium ? 12 : 6;
            State = HookState.Flying;
            // 던지는 순간 우주선 기준 위치·속도로 기록 (궤도 속도 7.7 km/s라 한 프레임만 늦어도 100 m 넘게 어긋난다)
            _hookRel = from - shipPos;
            _hookRelVel = math.normalize(dir) * (20 + 45 * math.saturate(power));
            _relInit = true;
            HookPos = from;
            HookVel = shipVel + math.normalize(dir) * (20 + 45 * math.saturate(power)); // 20~65 m/s
            HookOwner = owner;
            return true;
        }

        public string Step(double dt, double time, double3 shipPos, double3 shipVel, CelestialBody reference,
                           IReadOnlyList<CelestialBody> bodies, bool inOrbit, ShipSystems ship, bool earth,
                           ICollection<string> looted)
        {
            string collected = null;
            LastHookedStation = null;
            if (!inOrbit || dt > 60) { if (Items.Count > 0) Clear(); return null; }

            foreach (var it in Items)
            {
                if (it == Hooked) continue;
                double remaining = dt;
                while (remaining > 0)
                {
                    double h = math.min(remaining, 1.0);
                    GravityIntegrator.Step(ref it.Pos, ref it.Vel, time, h, bodies, double3.zero);
                    remaining -= h;
                }
            }

            switch (State)
            {
                case HookState.Flying:
                    // 갈고리·잡힌 잔해는 우주선 기준 좌표로 움직인다 (둘 다 같은 궤도로 자유낙하하므로, 우주선에서 보면 직선)
                    if (!_relInit) { _hookRel = HookPos - shipPos; _hookRelVel = HookVel - shipVel; _relInit = true; }
                    _hookRel += _hookRelVel * dt;
                    HookPos = shipPos + _hookRel;
                    HookVel = shipVel + _hookRelVel;
                    foreach (var it in Items)
                        if (math.distance(it.Pos, HookPos) < 3.0 + it.Size) { Hooked = it; State = HookState.Reeling; _hookRel = it.Pos - shipPos; break; } // 갈고리 갈퀴가 넓게 걸린다
                    if (State == HookState.Flying && math.length(_hookRel) > _ropeMax) State = HookState.Returning;
                    break;
                case HookState.Reeling:
                    if (Hooked == null || !Items.Contains(Hooked)) { State = HookState.Returning; break; }
                    {
                        // 우주선 기준 위치를 계속 들고 간다 (절대 좌표로 다시 빼면 그 사이 우주선이 움직인 만큼 어긋난다)
                        double d = math.length(_hookRel);
                        double3 dirIn = -_hookRel / math.max(d, 1e-6);
                        _hookRel += dirIn * math.min(_reelSpeed * dt, d);
                        Hooked.Pos = shipPos + _hookRel;
                        Hooked.Vel = shipVel + dirIn * _reelSpeed;
                        HookPos = Hooked.Pos;
                        HookVel = Hooked.Vel;
                        if (d < 5)
                        {
                            // 내용물은 갈고리를 던진 사람에게 간다 (호출한 쪽이 인벤토리에 넣는다)
                            LastHookedLabel = Hooked.Label;
                            LastHookedContents = Hooked.Contents;
                            LastHookedStation = Hooked.Station;
                            collected = Hooked.Label;
                            Remove(Hooked);
                            Hooked = null;
                            State = HookState.Idle;
                        }
                    }
                    break;
                case HookState.Returning:
                {
                    double d = math.length(_hookRel);
                    double3 dirIn = -_hookRel / math.max(d, 1e-6);
                    _hookRel += dirIn * math.min(30 * dt, d);
                    HookPos = shipPos + _hookRel;
                    HookVel = shipVel + dirIn * 30;
                    if (d < 4) State = HookState.Idle;
                    break;
                }
            }

            for (int i = Items.Count - 1; i >= 0; i--)
                if (Items[i] != Hooked && math.distance(Items[i].Pos, shipPos) > (Items[i].Kind == Kind.Derelict ? 1500 : 400)) Remove(Items[i]); // 지나가 버린 잔해

            // 버려진 정거장: 이 천체 궤도에 하나, 아직 뒤지지 않았으면
            string station = StationAt(reference);
            if (station != null && !looted.Contains(station) && !Items.Exists(x => x.Kind == Kind.Derelict))
                SpawnDerelict(shipPos, shipVel, station);

            _spawnTimer -= dt;
            if (_spawnTimer <= 0 && Items.Count < MaxAlive)
            {
                _spawnTimer = _rng.Range(4, 9);
                Spawn(shipPos, shipVel, earth);
            }
            return collected;
        }

        /// <summary>우주복을 입고 손으로 잡았다 (호스트) — 갈고리 없이 바로 회수</summary>
        public void TakeByHand(Item it)
        {
            if (it == Hooked) return;
            Remove(it);
        }

        /// <summary>버려진 정거장이 있는 천체: 태양계는 달·화성·금성·목성·토성, 다른 별에서는 행성 셋 중 하나꼴</summary>
        public static string StationAt(CelestialBody b)
        {
            if (b == null || b.IsStar) return null;
            switch (b.Name)
            {
                case "Moon": case "Mars": case "Venus": case "Jupiter": case "Saturn": return b.Name;
                case "Earth": case "Mercury": case "Uranus": case "Neptune": case "Phobos": case "Deimos": return null;
            }
            int h = 0;
            foreach (char c in b.Name) h = h * 31 + c;
            return (h & 0x7fffffff) % 3 == 0 ? b.Name : null;
        }

        private void SpawnDerelict(double3 shipPos, double3 shipVel, string station)
        {
            var it = new Item { Id = _nextId++, Kind = Kind.Derelict, Size = 4f, Station = station };
            double3 dir = math.normalize(new double3(_rng.Gaussian(), _rng.Gaussian(), _rng.Gaussian() * 0.3));
            it.Pos = shipPos + dir * 70;
            it.Vel = shipVel - dir * 0.4;
            it.Contents = new[]
            {
                (Resource.DataCore, 1.0), (Resource.Electronics, Math.Round(_rng.Range(6, 12))),
                (Resource.Circuit, Math.Round(_rng.Range(2, 4))), (Resource.Titanium, Math.Round(_rng.Range(10, 20))),
                (Resource.Plate, Math.Round(_rng.Range(4, 8))),
            };
            CreateVisual(it);
            Items.Add(it);
        }

        private void Spawn(double3 shipPos, double3 shipVel, bool earth)
        {
            var it = new Item { Id = _nextId++ };
            // 흐름 방향은 몇 분에 걸쳐 천천히 바뀐다
            _flowTurn -= 1;
            if (_flowTurn <= 0 || math.lengthsq(_flowDir) < 0.5)
            {
                _flowDir = math.normalize(new double3(_rng.Gaussian(), _rng.Gaussian(), _rng.Gaussian() * 0.3));
                _flowTurn = _rng.Range(8, 16);
            }
            // 흐름의 상류 110~150 m에서 나타나, 뗏목 옆 6~45 m를 2~4 m/s로 지나간다 (약 1분 동안 건질 기회)
            double3 side = math.normalize(math.cross(_flowDir, new double3(_rng.Gaussian(), _rng.Gaussian(), _rng.Gaussian())));
            double speed = _rng.Range(2.0, 4.0);
            it.Pos = shipPos - _flowDir * _rng.Range(110, 150) + side * _rng.Range(6, 45);
            it.Vel = shipVel + _flowDir * speed;

            double R(double a, double b) => Math.Round(_rng.Range(a, b));
            double roll = _rng.NextDouble();
            if (earth)
            {
                // 지구 궤도: 실제 우주 쓰레기 — 위성·로켓·태양전지판 조각, 버려진 보급 캡슐
                if (roll < 0.2) { it.Kind = Kind.Capsule; it.Contents = new[] { (Resource.Water, R(8, 20)), (Resource.Food, R(3, 8)), (Resource.Oxygen, R(1, 3)), (Resource.Plastic, R(3, 8)) }; }
                else if (roll < 0.5) { it.Kind = Kind.Foil; it.Contents = new[] { (Resource.Metal, R(20, 50)), (Resource.Plastic, R(5, 15)), (Resource.Copper, R(3, 8)), (Resource.Electronics, R(1, 3)) }; }
                else if (roll < 0.75) { it.Kind = Kind.Metal; it.Contents = new[] { (Resource.Metal, R(40, 100)), (Resource.Titanium, R(1, 4)), (Resource.Plastic, R(2, 6)) }; }
                else { it.Kind = Kind.Panel; it.Contents = new[] { (Resource.Silicon, R(4, 10)), (Resource.Glass, R(2, 5)), (Resource.Copper, R(2, 5)) }; }
            }
            else
            {
                // 다른 천체 궤도: 얼음, 암석, 금속성 소행성 조각
                if (roll < 0.4) { it.Kind = Kind.Ice; it.Contents = new[] { (Resource.Water, R(40, 120)) }; }
                else if (roll < 0.75) { it.Kind = Kind.Rock; it.Contents = new[] { (Resource.Metal, R(30, 80)), (Resource.Silicon, R(5, 15)) }; }
                else { it.Kind = Kind.Asteroid; it.Contents = new[] { (Resource.Metal, R(40, 90)), (Resource.Titanium, R(4, 10)), (Resource.Copper, R(3, 8)) }; }
            }
            it.Size = (float)_rng.Range(0.8, 1.8);
            CreateVisual(it);
            Items.Add(it);
        }

        private static string LabelOf(Kind k) => k switch
        {
            Kind.Capsule => "supply capsule",
            Kind.Foil => "satellite fragment",
            Kind.Metal => "spent rocket stage piece",
            Kind.Panel => "solar panel fragment",
            Kind.Ice => "ice chunk",
            Kind.Asteroid => "metallic asteroid fragment",
            Kind.Derelict => "derelict station",
            _ => "rock fragment",
        };

        private Transform Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Quaternion rot, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            Kill(go.GetComponent<Collider>());
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            var t = go.transform;
            t.SetParent(parent, false);
            t.localPosition = pos; t.localScale = scale; t.localRotation = rot;
            return t;
        }

        /// <summary>잔해 모양: 종류마다 실제 우주 쓰레기를 닮게 여러 부품으로 조립한다</summary>
        private void CreateVisual(Item it)
        {
            it.Label = LabelOf(it.Kind);
            var rng = new DeterministicRandom((ulong)it.Id * 7919);
            it.Spin = new Vector3((float)rng.Range(-30, 30), (float)rng.Range(-30, 30), (float)rng.Range(-30, 30));
            if (it.Kind == Kind.Derelict) it.Spin *= 0.1f;
            var root = new GameObject("Debris: " + it.Label).transform;
            float s = it.Size;
            var id = Quaternion.identity;
            switch (it.Kind)
            {
                case Kind.Capsule:
                    Part(root, PrimitiveType.Capsule, Vector3.zero, new Vector3(1.2f, 1.0f, 1.2f), id, _capsule);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, -0.95f, 0), new Vector3(1.3f, 0.12f, 1.3f), id, _metal);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.2f, 0), new Vector3(1.25f, 0.06f, 1.25f), id, _accent);
                    break;
                case Kind.Foil: // 위성: 금박 덮인 몸체 + 태양전지 날개 하나 + 안테나
                    Part(root, PrimitiveType.Cube, Vector3.zero, new Vector3(s, s * 0.8f, s), id, _foil);
                    Part(root, PrimitiveType.Cube, new Vector3(s * 1.3f, 0, 0), new Vector3(s * 1.6f, 0.04f, s * 0.8f), id, _panel);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, s * 0.6f, 0), new Vector3(0.05f, s * 0.3f, 0.05f), id, _metal);
                    Part(root, PrimitiveType.Sphere, new Vector3(0, s * 0.95f, 0), new Vector3(s * 0.5f, 0.08f, s * 0.5f), id, _capsule);
                    break;
                case Kind.Metal: // 로켓 단 조각: 원통 + 노즐
                    Part(root, PrimitiveType.Cylinder, Vector3.zero, new Vector3(s * 0.9f, s * 0.9f, s * 0.9f), id, _capsule);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, s * 0.55f, 0), new Vector3(s * 0.92f, 0.06f, s * 0.92f), id, _accent);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, -s * 1.0f, 0), new Vector3(s * 0.5f, s * 0.2f, s * 0.5f), id, _metal);
                    break;
                case Kind.Panel: // 태양전지판 조각
                    Part(root, PrimitiveType.Cube, Vector3.zero, new Vector3(s * 2.2f, 0.05f, s * 1.1f), id, _panel);
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.03f, 0), new Vector3(s * 2.26f, 0.03f, s * 1.16f), id, _metal);
                    break;
                case Kind.Derelict: // 버려진 정거장: 원통 모듈 두 개, 태양전지 날개, 트러스, 깜빡이는 등
                {
                    Part(root, PrimitiveType.Capsule, Vector3.zero, new Vector3(2.4f, 3.2f, 2.4f), Quaternion.Euler(0, 0, 90), _capsule);
                    Part(root, PrimitiveType.Capsule, new Vector3(0, 0, 3.2f), new Vector3(2.0f, 2.2f, 2.0f), Quaternion.Euler(90, 0, 0), _foil);
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, -2.5f), new Vector3(0.3f, 0.3f, 3f), id, _metal);
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Part(root, PrimitiveType.Cube, new Vector3(sx * 6.5f, 0, -2.5f), new Vector3(7f, 0.06f, 2.4f), id, _panel);
                        Part(root, PrimitiveType.Cube, new Vector3(sx * 3.5f, 0, -2.5f), new Vector3(1.2f, 0.12f, 0.12f), id, _metal);
                    }
                    Part(root, PrimitiveType.Sphere, new Vector3(0, 1.3f, 0), Vector3.one * 0.35f, id, _beacon);
                    break;
                }
                default: // 암석·얼음·금속성 소행성
                {
                    var go = root.gameObject;
                    go.AddComponent<MeshFilter>().sharedMesh = MeshFactory.Rocks[it.Id % 4];
                    go.AddComponent<MeshRenderer>().sharedMaterial = it.Kind == Kind.Ice ? _ice : it.Kind == Kind.Asteroid ? _asteroid : _rock;
                    root.localScale = Vector3.one * s;
                    break;
                }
            }
            it.Visual = root;
        }

        private void Remove(Item it)
        {
            Kill(it.Visual.gameObject);
            Items.Remove(it);
        }

        public Item Nearest(double3 shipPos, out double distance)
        {
            Item best = null;
            distance = double.MaxValue;
            foreach (var it in Items)
            {
                double d = math.distance(it.Pos, shipPos);
                if (d < distance) { distance = d; best = it; }
            }
            return best;
        }

        // ---------------- 멀티플레이 동기화 ----------------

        public void Write(BinaryWriter w)
        {
            w.Write(Items.Count);
            foreach (var it in Items)
            {
                w.Write(it.Id); w.Write((byte)it.Kind); w.Write(it.Size);
                WorldState.Write(w, it.Pos); WorldState.Write(w, it.Vel);
            }
            w.Write(Hooked?.Id ?? 0);
            w.Write((byte)State); WorldState.Write(w, HookPos); WorldState.Write(w, HookVel); w.Write(HookOwner);
        }

        /// <summary>참가자: 호스트가 보낸 잔해 목록으로 맞춘다 (없어진 것 제거, 새것 생성, 위치 갱신)</summary>
        public void ApplyRemote(BinaryReader r)
        {
            int n = r.ReadInt32();
            var seen = new HashSet<int>();
            for (int i = 0; i < n; i++)
            {
                int id = r.ReadInt32();
                var kind = (Kind)r.ReadByte();
                float size = r.ReadSingle();
                double3 pos = WorldState.ReadDouble3(r), vel = WorldState.ReadDouble3(r);
                seen.Add(id);
                var it = Items.Find(x => x.Id == id);
                if (it == null)
                {
                    it = new Item { Id = id, Kind = kind, Size = size };
                    CreateVisual(it);
                    Items.Add(it);
                }
                it.Pos = pos;
                it.Vel = vel;
            }
            int hookedId = r.ReadInt32();
            State = (HookState)r.ReadByte(); HookPos = WorldState.ReadDouble3(r); HookVel = WorldState.ReadDouble3(r); HookOwner = r.ReadInt32();
            for (int i = Items.Count - 1; i >= 0; i--) if (!seen.Contains(Items[i].Id)) Remove(Items[i]);
            Hooked = hookedId != 0 ? Items.Find(x => x.Id == hookedId) : null;
        }

        /// <summary>참가자: 스냅샷 사이에는 속도로 이어서 움직인다 (수 초 동안 중력 효과는 무시할 만큼 작다)</summary>
        public void Extrapolate(double dt)
        {
            foreach (var it in Items) it.Pos += it.Vel * dt;
            if (State != HookState.Idle) HookPos += HookVel * dt;
        }

        /// <summary>렌더링 (원점 = 우주선)</summary>
        public void Render(double3 origin, float deltaTime)
        {
            foreach (var it in Items)
            {
                it.Visual.position = WorldSpace.ToUnity(it.Pos - origin);
                it.Visual.Rotate(it.Spin * deltaTime, Space.Self);
            }
        }
    }
}
