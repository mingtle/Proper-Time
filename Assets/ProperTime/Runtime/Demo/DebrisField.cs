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
        public const double HookRange = 250;
        public const int MaxAlive = 5;

        public enum Kind { Capsule = 0, Foil = 1, Metal = 2, Ice = 3, Rock = 4 }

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
        }

        public readonly List<Item> Items = new List<Item>();
        private readonly Material _metal, _foil, _ice, _rock, _capsule;
        private double _spawnTimer = 5;
        private DeterministicRandom _rng = new DeterministicRandom(0xDEB815);
        private int _nextId = 1;
        public Item Hooked { get; private set; }
        /// <summary>마지막으로 회수한 잔해 (알림용): 이름, 내용물 목록</summary>
        public string LastHookedLabel;
        public (Resource res, double kg)[] LastHookedContents;
        private double _hookTimer;

        public DebrisField(Material lit)
        {
            Material M(Color c, float s, float metal) { var m = new Material(lit) { color = c }; m.SetFloat("_Smoothness", s); m.SetFloat("_Metallic", metal); return m; }
            _metal = M(new Color(0.55f, 0.56f, 0.58f), 0.6f, 0.9f);
            _foil = M(new Color(0.85f, 0.65f, 0.2f), 0.85f, 1f);
            _ice = M(new Color(0.8f, 0.9f, 1f), 0.9f, 0f);
            _rock = M(new Color(0.35f, 0.32f, 0.3f), 0.2f, 0f);
            _capsule = M(new Color(0.95f, 0.95f, 0.95f), 0.5f, 0f);
        }

        public void Clear()
        {
            foreach (var it in Items) Object.Destroy(it.Visual.gameObject);
            Items.Clear();
            Hooked = null;
        }

        /// <summary>
        /// 매 스텝(호스트): 잔해 궤도 적분, 생성·제거, 갈고리 처리. 회수한 자원은 ship에 더한다.
        /// inOrbit = 우주선이 궤도 비행 중(착륙·항해·자동 조종 아님)
        /// </summary>
        public string Step(double dt, double time, double3 shipPos, double3 shipVel, CelestialBody reference,
                           IReadOnlyList<CelestialBody> bodies, bool inOrbit, ShipSystems ship, bool earth)
        {
            string collected = null;
            if (!inOrbit || dt > 60) { if (Items.Count > 0) Clear(); return null; }

            foreach (var it in Items)
            {
                double remaining = dt;
                while (remaining > 0)
                {
                    double h = math.min(remaining, 1.0);
                    GravityIntegrator.Step(ref it.Pos, ref it.Vel, time, h, bodies, double3.zero);
                    remaining -= h;
                }
            }

            if (Hooked != null)
            {
                _hookTimer -= dt;
                Hooked.Pos = math.lerp(Hooked.Pos, shipPos, math.saturate(dt * 1.5));
                Hooked.Vel = shipVel;
                if (_hookTimer <= 0)
                {
                    // 내용물은 갈고리를 던진 사람에게 간다 (호출한 쪽이 인벤토리에 넣는다)
                    LastHookedLabel = Hooked.Label;
                    LastHookedContents = Hooked.Contents;
                    collected = Hooked.Label;
                    Remove(Hooked);
                    Hooked = null;
                }
            }

            for (int i = Items.Count - 1; i >= 0; i--)
                if (Items[i] != Hooked && math.distance(Items[i].Pos, shipPos) > 3000) Remove(Items[i]);
            _spawnTimer -= dt;
            if (_spawnTimer <= 0 && Items.Count < MaxAlive)
            {
                _spawnTimer = _rng.Range(15, 35);
                Spawn(shipPos, shipVel, earth);
            }
            return collected;
        }

        private void Spawn(double3 shipPos, double3 shipVel, bool earth)
        {
            var it = new Item { Id = _nextId++ };
            // 우주선 주변 80~350 m, 상대 속도 0.3~1.5 m/s (거의 같은 궤도)
            double3 dir = math.normalize(new double3(_rng.Gaussian(), _rng.Gaussian(), _rng.Gaussian()));
            it.Pos = shipPos + dir * _rng.Range(80, 350);
            double3 drift = math.normalize(new double3(_rng.Gaussian(), _rng.Gaussian(), _rng.Gaussian()));
            it.Vel = shipVel - dir * _rng.Range(0.2, 1.0) + drift * _rng.Range(0.1, 0.5);

            double roll = _rng.NextDouble();
            if (earth && roll < 0.3)
            {
                it.Kind = Kind.Capsule;
                it.Contents = new[] { (Resource.Water, _rng.Range(15, 40)), (Resource.Food, _rng.Range(5, 15)), (Resource.Oxygen, _rng.Range(3, 8)) };
            }
            else if (earth)
            {
                it.Kind = roll < 0.65 ? Kind.Foil : Kind.Metal;
                it.Contents = new[] { (Resource.Metal, _rng.Range(40, 140)) };
            }
            else if (roll < 0.55)
            {
                it.Kind = Kind.Ice;
                it.Contents = new[] { (Resource.Water, _rng.Range(60, 200)) };
            }
            else
            {
                it.Kind = Kind.Rock;
                it.Contents = new[] { (Resource.Metal, _rng.Range(40, 120)) };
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
            Kind.Ice => "ice chunk",
            _ => "rock fragment",
        };

        private void CreateVisual(Item it)
        {
            it.Label = LabelOf(it.Kind);
            var rng = new DeterministicRandom((ulong)it.Id * 7919);
            it.Spin = new Vector3((float)rng.Range(-30, 30), (float)rng.Range(-30, 30), (float)rng.Range(-30, 30));
            GameObject go;
            switch (it.Kind)
            {
                case Kind.Capsule:
                    go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    go.transform.localScale = new Vector3(1.2f, 1.0f, 1.2f);
                    go.GetComponent<MeshRenderer>().sharedMaterial = _capsule;
                    break;
                case Kind.Foil:
                case Kind.Metal:
                    go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.transform.localScale = new Vector3(it.Size * 1.2f, it.Size * 0.6f, it.Size * 1.4f);
                    go.GetComponent<MeshRenderer>().sharedMaterial = it.Kind == Kind.Foil ? _foil : _metal;
                    break;
                default:
                    go = new GameObject();
                    go.AddComponent<MeshFilter>().sharedMesh = MeshFactory.Rocks[it.Id % 4];
                    go.AddComponent<MeshRenderer>().sharedMaterial = it.Kind == Kind.Ice ? _ice : _rock;
                    go.transform.localScale = Vector3.one * it.Size;
                    break;
            }
            var col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);
            go.name = "Debris: " + it.Label;
            it.Visual = go.transform;
        }

        private void Remove(Item it)
        {
            Object.Destroy(it.Visual.gameObject);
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

        public bool TryHook(double3 shipPos)
        {
            if (Hooked != null) return false;
            var it = Nearest(shipPos, out double d);
            if (it == null || d > HookRange) return false;
            Hooked = it;
            _hookTimer = 2.0;
            return true;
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
            for (int i = Items.Count - 1; i >= 0; i--) if (!seen.Contains(Items[i].Id)) Remove(Items[i]);
            Hooked = hookedId != 0 ? Items.Find(x => x.Id == hookedId) : null;
        }

        /// <summary>참가자: 스냅샷 사이에는 속도로 이어서 움직인다 (수 초 동안 중력 효과는 무시할 만큼 작다)</summary>
        public void Extrapolate(double dt)
        {
            foreach (var it in Items) it.Pos += it.Vel * dt;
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
