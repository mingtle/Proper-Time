using System.Collections.Generic;
using ProperTime.Core;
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
    /// </summary>
    public sealed class DebrisField
    {
        public const double HookRange = 250;
        public const int MaxAlive = 5;

        public sealed class Item
        {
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
        public Item Hooked { get; private set; }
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
        /// 매 스텝: 잔해 궤도 적분(기준 천체 중력), 생성·제거, 갈고리 처리. 회수한 자원은 ship에 더한다.
        /// inOrbit = 우주선이 궤도 비행 중(착륙·항해·자동 조종 아님)
        /// </summary>
        public string Step(double dt, double time, double3 shipPos, double3 shipVel, CelestialBody reference,
                           IReadOnlyList<CelestialBody> bodies, bool inOrbit, ShipSystems ship, bool earth)
        {
            string collected = null;
            if (!inOrbit || dt > 60) { if (Items.Count > 0) Clear(); return null; }

            // 적분 (몇 초 단위면 충분히 정확)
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

            // 갈고리: 2초에 걸쳐 끌어온 뒤 회수
            if (Hooked != null)
            {
                _hookTimer -= dt;
                Hooked.Pos = math.lerp(Hooked.Pos, shipPos, math.saturate(dt * 1.5));
                Hooked.Vel = shipVel;
                if (_hookTimer <= 0)
                {
                    var parts = new List<string>();
                    foreach (var (res, kg) in Hooked.Contents)
                    {
                        double got = ship.Add(res, kg);
                        parts.Add($"{got:N0} kg {res}");
                    }
                    collected = $"Hooked {Hooked.Label}: " + string.Join(", ", parts);
                    Remove(Hooked);
                    Hooked = null;
                }
            }

            // 멀어진 잔해 제거, 새 잔해 생성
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
            var it = new Item();
            // 우주선 주변 80~350 m, 상대 속도 0.3~1.5 m/s (거의 같은 궤도)
            double3 dir = math.normalize(new double3(_rng.Gaussian(), _rng.Gaussian(), _rng.Gaussian()));
            it.Pos = shipPos + dir * _rng.Range(80, 350);
            double3 drift = math.normalize(new double3(_rng.Gaussian(), _rng.Gaussian(), _rng.Gaussian()));
            it.Vel = shipVel - dir * _rng.Range(0.2, 1.0) + drift * _rng.Range(0.1, 0.5); // 대체로 다가오는 쪽
            it.Spin = new Vector3((float)_rng.Range(-30, 30), (float)_rng.Range(-30, 30), (float)_rng.Range(-30, 30));

            double roll = _rng.NextDouble();
            GameObject go;
            if (earth && roll < 0.3)
            {
                it.Label = "supply capsule";
                it.Contents = new[] { (Resource.Water, _rng.Range(15, 40)), (Resource.Food, _rng.Range(5, 15)), (Resource.Oxygen, _rng.Range(3, 8)) };
                go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.transform.localScale = new Vector3(1.2f, 1.0f, 1.2f);
                go.GetComponent<MeshRenderer>().sharedMaterial = _capsule;
            }
            else if (earth)
            {
                it.Label = roll < 0.65 ? "satellite fragment" : "spent rocket stage piece";
                it.Contents = new[] { (Resource.Metal, _rng.Range(40, 140)) };
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.transform.localScale = new Vector3((float)_rng.Range(0.8, 2.2), (float)_rng.Range(0.4, 1.2), (float)_rng.Range(0.8, 2.5));
                go.GetComponent<MeshRenderer>().sharedMaterial = roll < 0.65 ? _foil : _metal;
            }
            else if (roll < 0.55)
            {
                it.Label = "ice chunk";
                it.Contents = new[] { (Resource.Water, _rng.Range(60, 200)) };
                go = RockObject(_ice);
            }
            else
            {
                it.Label = "rock fragment";
                it.Contents = new[] { (Resource.Metal, _rng.Range(40, 120)) };
                go = RockObject(_rock);
            }
            Object.Destroy(go.GetComponent<Collider>());
            go.name = "Debris: " + it.Label;
            it.Visual = go.transform;
            Items.Add(it);
        }

        private GameObject RockObject(Material m)
        {
            var go = new GameObject();
            go.AddComponent<MeshFilter>().sharedMesh = MeshFactory.Rocks[_rng.RangeInt(0, 4)];
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
            go.AddComponent<BoxCollider>();
            go.transform.localScale = Vector3.one * (float)_rng.Range(0.8, 1.8);
            return go;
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
