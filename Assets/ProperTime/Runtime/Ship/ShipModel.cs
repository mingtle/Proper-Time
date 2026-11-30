using System.Collections.Generic;
using ProperTime.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProperTime.Ship
{
    /// <summary>
    /// "스페이스 래프트": 정사각형 갑판 판(2.5 m 격자)을 이어 붙인 뗏목형 우주선.
    /// 중앙 2×2칸 = 거주 모듈·조종석, 나머지 칸에 모듈을 짓고, 판을 붙여 바깥으로 넓혀 간다.
    /// 갑판 아래 중앙에 주 엔진(추력 방향 = +Y), 네 모서리에 착륙 다리.
    /// 원점 = 갑판 중심. 크기는 실제 m.
    /// </summary>
    public sealed class ShipModel
    {
        public const float LegHeight = 3.6f;      // 원점 ~ 착륙 다리 바닥
        public const float CellSize = 2.5f;
        public static readonly Vector3 BoundingSize = new Vector3(10f, 4f, 10f);

        public Transform Root { get; private set; }
        private Transform _plume, _plumeCore, _modules, _hook;
        private Material _plumeMat, _plumeCoreMat;
        private readonly Dictionary<string, Material> _mats = new Dictionary<string, Material>();
        private Material _lit;
        private int _builtHash = int.MinValue;
        private readonly List<Transform> _rcsPuffs = new List<Transform>();
        private readonly List<Transform> _crew = new List<Transform>();
        private Material _rcsMat;

        // 갑판 모서리 RCS 노즐 위치와 분사 방향 (우주선 좌표)
        private static readonly (Vector3 pos, Vector3 dir)[] RcsNozzles =
        {
            (new Vector3(5.2f, 0.2f, 0), Vector3.right), (new Vector3(-5.2f, 0.2f, 0), Vector3.left),
            (new Vector3(0, 0.2f, 5.2f), Vector3.forward), (new Vector3(0, 0.2f, -5.2f), Vector3.back),
            (new Vector3(3.5f, 0.6f, 3.5f), Vector3.up), (new Vector3(-3.5f, -0.4f, -3.5f), Vector3.down),
        };

        public static ShipModel Build(Material lit, Material additive)
        {
            var m = new ShipModel { _lit = lit };
            m.Root = new GameObject("Space Raft").transform;
            m.BuildCore();
            m._plumeMat = new Material(additive);
            m._plumeCoreMat = new Material(additive);
            m._plume = MeshObject(m.Root, "Plume", CreatePlume(24), m._plumeMat);
            m._plumeCore = MeshObject(m.Root, "Plume Core", CreatePlume(16), m._plumeCoreMat);
            m._hook = m.Prim(m.Root, PrimitiveType.Cylinder, "Hook Line", Vector3.zero, Vector3.one, Quaternion.identity, "frame");
            m._hook.gameObject.SetActive(false);
            m._rcsMat = new Material(additive);
            m._rcsMat.SetColor("_Color", new Color(1.5f, 1.6f, 1.8f));
            var puffMesh = CreatePlume(10);
            foreach (var (pos, dir) in RcsNozzles)
            {
                var t = MeshObject(m.Root, "RCS Puff", puffMesh, m._rcsMat);
                t.localPosition = pos;
                t.localRotation = Quaternion.FromToRotation(Vector3.down, dir); // 화염 메시는 아래(-Y)로 뻗는다
                t.localScale = new Vector3(0.25f, 1.6f, 0.25f);
                t.gameObject.SetActive(false);
                m._rcsPuffs.Add(t);
            }
            m.SetThrottle(0, 0);
            return m;
        }

        private Material Mat(string key)
        {
            if (_mats.TryGetValue(key, out var m)) return m;
            (Color c, float smooth, float metal) = key switch
            {
                "deckA" => (new Color(0.46f, 0.49f, 0.53f), 0.35f, 0.6f),
                "deckB" => (new Color(0.40f, 0.43f, 0.47f), 0.35f, 0.6f),
                "hazard" => (new Color(0.95f, 0.75f, 0.1f), 0.3f, 0f),
                "radiator" => (new Color(0.95f, 0.96f, 0.97f), 0.6f, 0.1f),
                "tank" => (new Color(0.9f, 0.55f, 0.2f), 0.35f, 0f),
                "window" => (new Color(0.3f, 0.75f, 0.95f), 0.95f, 0.1f),
                "navred" => (new Color(1f, 0.15f, 0.1f), 0.9f, 0f),
                "navgreen" => (new Color(0.15f, 1f, 0.3f), 0.9f, 0f),
                "wood" => (new Color(0.55f, 0.4f, 0.26f), 0.25f, 0f),
                "warmlight" => (new Color(1f, 0.85f, 0.6f), 0.9f, 0f),
                "frame" => (new Color(0.22f, 0.23f, 0.25f), 0.5f, 0.8f),
                "hull" => (new Color(0.86f, 0.87f, 0.88f), 0.45f, 0f),
                "accent" => (new Color(0.1f, 0.72f, 0.78f), 0.45f, 0.2f),
                "glass" => (new Color(0.05f, 0.12f, 0.2f), 0.95f, 0.2f),
                "engine" => (new Color(0.18f, 0.17f, 0.17f), 0.6f, 0.9f),
                "solar" => (new Color(0.06f, 0.1f, 0.3f), 0.8f, 0.3f),
                "green" => (new Color(0.2f, 0.6f, 0.15f), 0.3f, 0f),
                "battery" => (new Color(0.25f, 0.4f, 0.3f), 0.4f, 0.3f),
                "purple" => (new Color(0.45f, 0.2f, 0.7f), 0.7f, 0.5f),
                "burnt" => (new Color(0.05f, 0.04f, 0.04f), 0.1f, 0f),
                "suit" => (new Color(0.92f, 0.92f, 0.9f), 0.35f, 0f),
                "visor" => (new Color(0.75f, 0.55f, 0.15f), 0.95f, 1f),
                "hatch" => (new Color(0.32f, 0.34f, 0.38f), 0.5f, 0.6f),
                "light" => (new Color(0.6f, 0.9f, 1f), 0.9f, 0f),
                "alarm" => (new Color(1f, 0.1f, 0.05f), 0.9f, 0f),
                _ => (Color.gray, 0.3f, 0f),
            };
            m = new Material(_lit) { color = c };
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", metal);
            if (key == "engine") m.SetFloat("_Cull", 0f); // 노즐 안쪽도 보이도록 양면
            if (key == "light" || key == "navred" || key == "navgreen" || key == "window" || key == "alarm" || key == "warmlight")
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", c * 2.2f);
            }
            m.enableInstancing = true;
            _mats[key] = m;
            return m;
        }

        // ---------------- 고정 부분: 거주 모듈, 엔진, 다리, 태양전지판 ----------------

        private void BuildCore()
        {
            var root = Root;
            // ---- 거주 모듈: 눕힌 원통 + 둥근 끝 (우주정거장 모듈 모양) ----
            Vector3 hab = new Vector3(0, 1.5f, -0.7f);
            Prim(root, PrimitiveType.Capsule, "Habitat", hab, new Vector3(2.7f, 2.4f, 2.7f), Quaternion.Euler(0, 0, 90), "hull");
            foreach (float sx in new[] { -1f, 1f })
            {
                Prim(root, PrimitiveType.Cylinder, "Habitat Ring", hab + new Vector3(sx * 1.05f, 0, 0), new Vector3(2.82f, 0.09f, 2.82f), Quaternion.Euler(0, 0, 90), "accent");
                Prim(root, PrimitiveType.Cylinder, "Docking Port", hab + new Vector3(sx * 2.42f, 0, 0), new Vector3(0.9f, 0.08f, 0.9f), Quaternion.Euler(0, 0, 90), "frame");
                // 둥근 창 (앞쪽)
                Prim(root, PrimitiveType.Cylinder, "Porthole", hab + new Vector3(sx * 0.55f, 0.25f, 1.33f), new Vector3(0.55f, 0.03f, 0.55f), Quaternion.Euler(90, 0, 0), "window");
                Prim(root, PrimitiveType.Cylinder, "Porthole Rim", hab + new Vector3(sx * 0.55f, 0.25f, 1.31f), new Vector3(0.68f, 0.02f, 0.68f), Quaternion.Euler(90, 0, 0), "frame");
                // 받침대
                Box(root, "Habitat Saddle", new Vector3(sx * 1.2f, 0.35f, -0.7f), new Vector3(0.35f, 0.5f, 2.2f), "frame");
                // 방열판 (거주 모듈 옆으로 펼친 흰 판)
                Box(root, "Radiator", hab + new Vector3(sx * 2.75f, 0.7f, 0), new Vector3(0.05f, 1.2f, 2.0f), "radiator", Quaternion.Euler(0, 0, sx * -20));
            }
            // 문 (뒤쪽, 저장고·우주복 산소)
            Vector3 door = new Vector3(0, 1.25f, -2.06f);
            Box(root, "Hatch Frame", door, new Vector3(1.25f, 1.9f, 0.12f), "frame");
            Box(root, "Hatch", door + new Vector3(0, 0, -0.05f), new Vector3(1.0f, 1.65f, 0.06f), "hatch");
            Prim(root, PrimitiveType.Cylinder, "Hatch Wheel", door + new Vector3(0, 0.05f, -0.11f), new Vector3(0.42f, 0.03f, 0.42f), Quaternion.Euler(90, 0, 0), "frame");
            Prim(root, PrimitiveType.Sphere, "Door Light", door + new Vector3(0, 1.1f, -0.02f), Vector3.one * 0.16f, Quaternion.identity, "light");
            Box(root, "Door Plate", new Vector3(0, 0.17f, -2.4f), new Vector3(1.4f, 0.04f, 0.6f), "hazard");

            // ---- 조종석: 받침 위의 유리 돔 ----
            Vector3 pod = new Vector3(0, 0, 1.6f);
            Prim(root, PrimitiveType.Cylinder, "Cockpit Base", pod + new Vector3(0, 0.45f, 0), new Vector3(2.1f, 0.3f, 2.1f), Quaternion.identity, "hull");
            Prim(root, PrimitiveType.Cylinder, "Cockpit Ring", pod + new Vector3(0, 0.78f, 0), new Vector3(2.16f, 0.05f, 2.16f), Quaternion.identity, "accent");
            Prim(root, PrimitiveType.Sphere, "Cockpit", pod + new Vector3(0, 0.95f, 0), new Vector3(2.0f, 1.9f, 2.0f), Quaternion.identity, "glass");
            Prim(root, PrimitiveType.Sphere, "Nose Light", pod + new Vector3(0, 0.55f, 1.06f), Vector3.one * 0.18f, Quaternion.identity, "light");
            Box(root, "Cockpit Tunnel", new Vector3(0, 1.0f, 0.55f), new Vector3(1.0f, 1.0f, 0.6f), "hull");

            // ---- 위: 기둥 + 태양전지 날개 + 안테나 ----
            Prim(root, PrimitiveType.Cylinder, "Mast", new Vector3(0, 3.6f, -0.7f), new Vector3(0.18f, 0.8f, 0.18f), Quaternion.identity, "frame");
            Box(root, "Solar Boom", new Vector3(0, 4.4f, -0.7f), new Vector3(9.5f, 0.12f, 0.12f), "frame");
            foreach (float sx in new[] { -1f, 1f })
                for (int k = 0; k < 2; k++)
                {
                    float x = sx * (2.3f + k * 2.35f);
                    Box(root, "Solar Panel", new Vector3(x, 4.4f, -0.7f), new Vector3(2.2f, 0.05f, 2.6f), "solar", Quaternion.Euler(18, 0, 0));
                    Box(root, "Solar Frame", new Vector3(x, 4.39f, -0.7f), new Vector3(2.28f, 0.04f, 2.68f), "frame", Quaternion.Euler(18, 0, 0));
                }
            Prim(root, PrimitiveType.Cylinder, "Antenna Mast", new Vector3(0, 5.0f, -0.7f), new Vector3(0.07f, 0.55f, 0.07f), Quaternion.identity, "frame");
            Prim(root, PrimitiveType.Sphere, "Dish", new Vector3(0, 5.55f, -0.7f), new Vector3(1.1f, 0.22f, 1.1f), Quaternion.Euler(25, 0, 0), "hull");

            // ---- 모서리: 항해등 (왼쪽 빨강, 오른쪽 초록) + RCS ----
            foreach (var c in new[] { new Vector2(1, 1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(-1, -1) })
            {
                Box(root, "RCS Quad", new Vector3(c.x * 4.9f, 0.3f, c.y * 4.9f), new Vector3(0.4f, 0.4f, 0.4f), "engine");
                Prim(root, PrimitiveType.Sphere, "Nav Light", new Vector3(c.x * 4.9f, 0.62f, c.y * 4.9f), Vector3.one * 0.2f, Quaternion.identity, c.x < 0 ? "navred" : "navgreen");
            }

            // ---- 아래: 트러스 + 추진제 탱크 + 엔진 ----
            foreach (float sx in new[] { -1f, 1f })
            {
                Prim(root, PrimitiveType.Capsule, "LH2 Main Tank", new Vector3(sx * 2.1f, -1.15f, 0), new Vector3(1.7f, 2.6f, 1.7f), Quaternion.Euler(90, 0, 0), "tank");
                Prim(root, PrimitiveType.Cylinder, "Tank Band", new Vector3(sx * 2.1f, -1.15f, 1.3f), new Vector3(1.75f, 0.06f, 1.75f), Quaternion.Euler(90, 0, 0), "accent");
                Prim(root, PrimitiveType.Cylinder, "Tank Band", new Vector3(sx * 2.1f, -1.15f, -1.3f), new Vector3(1.75f, 0.06f, 1.75f), Quaternion.Euler(90, 0, 0), "accent");
            }
            Box(root, "Keel", new Vector3(0, -0.3f, 0), new Vector3(1.0f, 0.4f, 9.6f), "frame");
            Box(root, "Cross Beam", new Vector3(0, -0.3f, 0), new Vector3(9.6f, 0.4f, 1.0f), "frame");
            Prim(root, PrimitiveType.Cylinder, "Engine Mount", new Vector3(0, -0.8f, 0), new Vector3(1.9f, 0.4f, 1.9f), Quaternion.identity, "engine");
            for (int i = 0; i < 4; i++)
            {
                var a = Quaternion.Euler(0, 45 + i * 90, 0) * new Vector3(1.6f, 0, 0);
                Strut(root, new Vector3(a.x, -0.3f, a.z), new Vector3(a.x * 0.4f, -1.2f, a.z * 0.4f), 0.12f);
            }
            var bell = MeshObject(root, "Engine Bell", MeshFactory.CreateCone(24, 1.4f, 0.5f, 1.9f, false), Mat("engine"));
            bell.localPosition = new Vector3(0, -2.8f, 0);

            foreach (var c in new[] { new Vector2(1, 1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(-1, -1) })
            {
                var top = new Vector3(c.x * 3.8f, -0.15f, c.y * 3.8f);
                var foot = new Vector3(c.x * 4.6f, -LegHeight + 0.15f, c.y * 4.6f);
                Strut(root, top, foot, 0.22f);
                Strut(root, new Vector3(c.x * 2.2f, -0.15f, c.y * 2.2f), Vector3.Lerp(top, foot, 0.6f), 0.14f);
                Prim(root, PrimitiveType.Cylinder, "Foot", foot, new Vector3(1.1f, 0.1f, 1.1f), Quaternion.identity, "frame");
            }
        }

        // ---------------- 갑판·모듈 (건설에 따라 다시 만든다) ----------------

        public void Sync(ShipSystems ship)
        {
            int hash = ship.ContentHash;
            if (hash == _builtHash) return;
            _builtHash = hash;
            if (_modules != null) Object.Destroy(_modules.gameObject);
            _modules = new GameObject("Deck & Modules").transform;
            _modules.SetParent(Root, false);

            foreach (var cell in ship.DeckCells)
            {
                Vector3 c = CellCenter(cell);
                Box(_modules, "Deck", c, new Vector3(2.44f, 0.3f, 2.44f), ((cell.x + cell.y) & 1) == 0 ? "deckA" : "deckB");
                Box(_modules, "Deck Grip", c + new Vector3(0, 0.16f, 0), new Vector3(1.6f, 0.02f, 1.6f), "frame");
                // 바깥 가장자리: 노란 경고 띠 + 난간
                foreach (var d in new[] { new int2(1, 0), new int2(-1, 0), new int2(0, 1), new int2(0, -1) })
                {
                    if (ship.DeckCells.Contains(cell + d)) continue;
                    Vector3 edge = c + new Vector3(d.x, 0, d.y) * 1.2f;
                    bool alongZ = d.x != 0;
                    Box(_modules, "Edge Beam", edge, alongZ ? new Vector3(0.16f, 0.36f, 2.5f) : new Vector3(2.5f, 0.36f, 0.16f), "frame");
                    Box(_modules, "Hazard Strip", edge + new Vector3(-d.x * 0.18f, 0.16f, -d.y * 0.18f),
                        alongZ ? new Vector3(0.18f, 0.02f, 2.44f) : new Vector3(2.44f, 0.02f, 0.18f), "hazard");
                    Box(_modules, "Rail", edge + Vector3.up * 1.05f, alongZ ? new Vector3(0.07f, 0.07f, 2.5f) : new Vector3(2.5f, 0.07f, 0.07f), "accent");
                    foreach (float o in new[] { -0.95f, 0.95f })
                        Box(_modules, "Rail Post", edge + Vector3.up * 0.6f + (alongZ ? new Vector3(0, 0, o) : new Vector3(o, 0, 0)), new Vector3(0.08f, 0.9f, 0.08f), "frame");
                }
            }
            foreach (var (cell, type) in ship.Modules)
            {
                BuildModule(type, CellCenter(cell));
                if (ship.Broken.Contains(cell))
                {
                    // 고장: 그을린 구멍 + 빨간 경고등
                    Vector3 c = CellCenter(cell);
                    Prim(_modules, PrimitiveType.Sphere, "Damage", c + new Vector3(0.4f, 1.3f, 0.5f), new Vector3(0.9f, 0.5f, 0.9f), Quaternion.identity, "burnt");
                    Prim(_modules, PrimitiveType.Sphere, "Warning Light", c + new Vector3(0, 2.2f, 0), Vector3.one * 0.35f, Quaternion.identity, "alarm");
                }
            }
        }

        public static Vector3 CellCenter(int2 cell) => new Vector3((cell.x + 0.5f) * CellSize, 0, (cell.y + 0.5f) * CellSize);

        private void BuildModule(ModuleType type, Vector3 c)
        {
            var p = _modules;
            switch (type)
            {
                case ModuleType.Solar:
                    Prim(p, PrimitiveType.Cylinder, "Post", c + new Vector3(0, 0.9f, 0), new Vector3(0.15f, 0.8f, 0.15f), Quaternion.identity, "frame");
                    Box(p, "Panel", c + new Vector3(0, 1.8f, 0), new Vector3(2.3f, 0.05f, 2.3f), "solar", Quaternion.Euler(25, 0, 0));
                    break;
                case ModuleType.Battery:
                    Box(p, "Battery", c + new Vector3(0, 0.6f, 0), new Vector3(1.8f, 0.9f, 1.4f), "battery");
                    Box(p, "Terminal", c + new Vector3(0, 1.1f, 0.4f), new Vector3(0.3f, 0.15f, 0.3f), "accent");
                    break;
                case ModuleType.Recycler:
                    Prim(p, PrimitiveType.Cylinder, "Recycler", c + new Vector3(0, 1.1f, 0), new Vector3(1.4f, 0.95f, 1.4f), Quaternion.identity, "hull");
                    Prim(p, PrimitiveType.Cylinder, "Band", c + new Vector3(0, 1.1f, 0), new Vector3(1.45f, 0.12f, 1.45f), Quaternion.identity, "accent");
                    break;
                case ModuleType.Electrolyzer:
                    Box(p, "Cell Stack", c + new Vector3(0, 0.55f, 0), new Vector3(1.8f, 0.8f, 1.0f), "frame");
                    Prim(p, PrimitiveType.Sphere, "O2", c + new Vector3(-0.5f, 1.3f, 0), Vector3.one * 0.8f, Quaternion.identity, "hull");
                    Prim(p, PrimitiveType.Sphere, "H2", c + new Vector3(0.5f, 1.3f, 0), Vector3.one * 0.8f, Quaternion.identity, "accent");
                    break;
                case ModuleType.Hydroponics:
                    Box(p, "Greenhouse", c + new Vector3(0, 0.9f, 0), new Vector3(2.2f, 1.5f, 2.2f), "glass");
                    Box(p, "Plants", c + new Vector3(0, 0.6f, 0), new Vector3(1.9f, 0.6f, 1.9f), "green");
                    break;
                case ModuleType.Tank:
                    Prim(p, PrimitiveType.Capsule, "LH2 Tank", c + new Vector3(0, 1.0f, 0), new Vector3(1.6f, 1.2f, 1.6f), Quaternion.Euler(0, 0, 90), "hull");
                    Box(p, "Cradle", c + new Vector3(0, 0.35f, 0), new Vector3(1.6f, 0.4f, 1.2f), "frame");
                    break;
                case ModuleType.Reactor:
                    Prim(p, PrimitiveType.Cylinder, "Reactor", c + new Vector3(0, 1.2f, 0), new Vector3(1.2f, 1.0f, 1.2f), Quaternion.identity, "engine");
                    for (int i = 0; i < 4; i++)
                        Box(p, "Radiator", c + new Vector3(0, 1.4f, 0) + Quaternion.Euler(0, i * 90, 0) * new Vector3(0.9f, 0, 0),
                            new Vector3(0.9f, 1.6f, 0.05f), "hull", Quaternion.Euler(0, i * 90 + 90, 0));
                    break;
                case ModuleType.AntimatterTrap:
                    Prim(p, PrimitiveType.Sphere, "Trap Core", c + new Vector3(0, 1.2f, 0), Vector3.one * 0.9f, Quaternion.identity, "purple");
                    Prim(p, PrimitiveType.Cylinder, "Ring", c + new Vector3(0, 1.2f, 0), new Vector3(2.2f, 0.06f, 2.2f), Quaternion.Euler(90, 0, 0), "frame");
                    Prim(p, PrimitiveType.Cylinder, "Ring", c + new Vector3(0, 1.2f, 0), new Vector3(2.2f, 0.06f, 2.2f), Quaternion.Euler(0, 0, 90), "frame");
                    Prim(p, PrimitiveType.Cylinder, "Stand", c + new Vector3(0, 0.5f, 0), new Vector3(0.3f, 0.4f, 0.3f), Quaternion.identity, "frame");
                    break;
                case ModuleType.CraftingBench:
                    Box(p, "Bench Top", c + new Vector3(0, 0.95f, 0), new Vector3(2.0f, 0.12f, 1.1f), "wood");
                    foreach (var o in new[] { new Vector3(-0.9f, 0, -0.45f), new Vector3(0.9f, 0, -0.45f), new Vector3(-0.9f, 0, 0.45f), new Vector3(0.9f, 0, 0.45f) })
                        Box(p, "Leg", c + o + new Vector3(0, 0.5f, 0), new Vector3(0.1f, 0.9f, 0.1f), "frame");
                    Box(p, "Vise", c + new Vector3(0.6f, 1.12f, 0.2f), new Vector3(0.3f, 0.22f, 0.25f), "accent");
                    Box(p, "Tool Board", c + new Vector3(0, 1.6f, -0.5f), new Vector3(1.9f, 1.0f, 0.06f), "frame");
                    Prim(p, PrimitiveType.Cylinder, "Drill Press", c + new Vector3(-0.55f, 1.3f, 0.1f), new Vector3(0.18f, 0.3f, 0.18f), Quaternion.identity, "hatch");
                    break;
                case ModuleType.ResearchTable:
                    Box(p, "Desk", c + new Vector3(0, 0.85f, 0), new Vector3(1.8f, 0.1f, 1.0f), "hull");
                    Box(p, "Cabinet", c + new Vector3(-0.6f, 0.42f, 0), new Vector3(0.5f, 0.8f, 0.9f), "frame");
                    Box(p, "Screen", c + new Vector3(0.2f, 1.35f, -0.35f), new Vector3(0.9f, 0.6f, 0.05f), "window", Quaternion.Euler(-12, 0, 0));
                    Prim(p, PrimitiveType.Cylinder, "Microscope", c + new Vector3(0.65f, 1.1f, 0.2f), new Vector3(0.12f, 0.2f, 0.12f), Quaternion.identity, "hatch");
                    Prim(p, PrimitiveType.Sphere, "Sample", c + new Vector3(-0.2f, 0.98f, 0.25f), Vector3.one * 0.2f, Quaternion.identity, "window");
                    break;
                case ModuleType.Crate:
                    Box(p, "Crate", c + new Vector3(0, 0.6f, 0), new Vector3(1.8f, 0.9f, 1.4f), "tank");
                    Box(p, "Lid", c + new Vector3(0, 1.08f, 0), new Vector3(1.85f, 0.06f, 1.45f), "frame");
                    Box(p, "Strap", c + new Vector3(0, 0.6f, 0), new Vector3(1.82f, 0.92f, 0.12f), "frame");
                    break;
                case ModuleType.Bed:
                    Box(p, "Bed Frame", c + new Vector3(0, 0.35f, 0), new Vector3(1.1f, 0.3f, 2.1f), "frame");
                    Box(p, "Mattress", c + new Vector3(0, 0.56f, 0.05f), new Vector3(1.0f, 0.14f, 1.95f), "suit");
                    Box(p, "Blanket", c + new Vector3(0, 0.64f, 0.35f), new Vector3(1.04f, 0.06f, 1.2f), "accent");
                    Box(p, "Pillow", c + new Vector3(0, 0.68f, -0.75f), new Vector3(0.7f, 0.1f, 0.35f), "suit");
                    Box(p, "Strap", c + new Vector3(0, 0.66f, -0.1f), new Vector3(1.06f, 0.05f, 0.08f), "hazard"); // 무중력용 고정 끈
                    break;
                case ModuleType.Lamp:
                {
                    Prim(p, PrimitiveType.Cylinder, "Lamp Post", c + new Vector3(0, 1.0f, 0), new Vector3(0.08f, 0.9f, 0.08f), Quaternion.identity, "frame");
                    Prim(p, PrimitiveType.Cylinder, "Lamp Base", c + new Vector3(0, 0.2f, 0), new Vector3(0.4f, 0.05f, 0.4f), Quaternion.identity, "frame");
                    var bulb = Prim(p, PrimitiveType.Sphere, "Lamp", c + new Vector3(0, 2.0f, 0), Vector3.one * 0.35f, Quaternion.identity, "warmlight");
                    var light = bulb.gameObject.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.color = new Color(1f, 0.85f, 0.65f);
                    light.range = 9f;
                    light.intensity = 3f;
                    light.shadows = LightShadows.None;
                    break;
                }
                case ModuleType.Table:
                    Prim(p, PrimitiveType.Cylinder, "Table Top", c + new Vector3(0, 0.8f, 0), new Vector3(1.4f, 0.05f, 1.4f), Quaternion.identity, "wood");
                    Prim(p, PrimitiveType.Cylinder, "Table Leg", c + new Vector3(0, 0.4f, 0), new Vector3(0.12f, 0.4f, 0.12f), Quaternion.identity, "frame");
                    Prim(p, PrimitiveType.Cylinder, "Mug", c + new Vector3(0.3f, 0.9f, 0.2f), new Vector3(0.12f, 0.08f, 0.12f), Quaternion.identity, "accent");
                    break;
                case ModuleType.Chair:
                    Box(p, "Seat", c + new Vector3(0, 0.5f, 0), new Vector3(0.55f, 0.08f, 0.55f), "accent");
                    Box(p, "Back", c + new Vector3(0, 0.85f, -0.25f), new Vector3(0.55f, 0.6f, 0.06f), "accent");
                    Prim(p, PrimitiveType.Cylinder, "Chair Leg", c + new Vector3(0, 0.25f, 0), new Vector3(0.08f, 0.25f, 0.08f), Quaternion.identity, "frame");
                    break;
                case ModuleType.PlantPot:
                    Prim(p, PrimitiveType.Cylinder, "Pot", c + new Vector3(0, 0.3f, 0), new Vector3(0.6f, 0.25f, 0.6f), Quaternion.identity, "tank");
                    Prim(p, PrimitiveType.Sphere, "Leaves", c + new Vector3(0, 0.85f, 0), new Vector3(0.8f, 0.7f, 0.8f), Quaternion.identity, "green");
                    Prim(p, PrimitiveType.Sphere, "Leaves", c + new Vector3(0.2f, 1.15f, 0.1f), new Vector3(0.5f, 0.5f, 0.5f), Quaternion.identity, "green");
                    break;
                case ModuleType.Wall:
                    Box(p, "Wall", c + new Vector3(0, 1.3f, 0), new Vector3(2.4f, 2.3f, 0.15f), "hull");
                    Box(p, "Wall Window", c + new Vector3(0, 1.55f, 0), new Vector3(1.2f, 0.7f, 0.17f), "window");
                    Box(p, "Wall Trim", c + new Vector3(0, 2.45f, 0), new Vector3(2.44f, 0.08f, 0.2f), "accent");
                    break;
            }
        }

        // ---------------- 엔진 화염, 갈고리 ----------------

        public void SetThrottle(float throttle, float time)
        {
            bool on = throttle > 0.001f;
            _plume.gameObject.SetActive(on);
            _plumeCore.gameObject.SetActive(on);
            if (!on) return;
            float flicker = 1f + 0.06f * Mathf.Sin(time * 53f) + 0.04f * Mathf.Sin(time * 31f);
            float len = (3f + 12f * throttle) * flicker;
            _plume.localPosition = new Vector3(0, -2.8f, 0);
            _plume.localScale = new Vector3(1.3f, len, 1.3f);
            _plumeCore.localPosition = new Vector3(0, -2.8f, 0);
            _plumeCore.localScale = new Vector3(0.6f, len * 0.6f, 0.6f);
            _plumeMat.SetColor("_Color", new Color(1.2f, 0.55f, 0.25f) * (1.5f + 3f * throttle));
            _plumeCoreMat.SetColor("_Color", new Color(0.7f, 0.85f, 1.6f) * (2f + 6f * throttle));
        }

        /// <summary>
        /// RCS 분사 표시. localThrust = 우주선이 가속되는 방향(우주선 좌표). 노즐은 반대쪽으로 가스를 뿜는다.
        /// </summary>
        public void SetRcs(Vector3 localThrust)
        {
            for (int i = 0; i < RcsNozzles.Length; i++)
            {
                float k = Vector3.Dot(-RcsNozzles[i].dir, localThrust);
                _rcsPuffs[i].gameObject.SetActive(k > 0.2f);
            }
        }

        /// <summary>
        /// 승무원 표시 (주황색 우주복). 각자의 위치(우주선 기준 발 위치)·방향을 받는다. visible = false면 숨김 (1인칭인 나 자신).
        /// </summary>
        public void SetCrewPoses(IList<(Vector3 feet, float yaw, bool visible)> poses)
        {
            while (_crew.Count < poses.Count) _crew.Add(CreateCrewFigure(_crew.Count));
            for (int i = 0; i < _crew.Count; i++)
            {
                bool on = i < poses.Count && poses[i].visible;
                _crew[i].gameObject.SetActive(on);
                if (!on) continue;
                // 걷는 동작: 이동한 거리만큼 팔다리를 흔든다
                Vector3 feet = poses[i].feet;
                float moved = (feet - _crewLastFeet[i]).magnitude;
                _crewLastFeet[i] = feet;
                _crewPhase[i] += moved * 3.2f;
                float swing = moved > 1e-4f ? Mathf.Sin(_crewPhase[i]) * 28f : 0f;
                _crew[i].localPosition = feet;
                _crew[i].localRotation = Quaternion.Euler(0, poses[i].yaw, 0);
                SetLimb(_crew[i], "Leg L", swing); SetLimb(_crew[i], "Leg R", -swing);
                SetLimb(_crew[i], "Arm L", -swing * 0.8f); SetLimb(_crew[i], "Arm R", swing * 0.8f);
            }
        }

        public void SetCrew(int count, int pilotSlot)
        {
            while (_crew.Count < count)
            {
                var body = Prim(Root, PrimitiveType.Capsule, "Crew", Vector3.zero, new Vector3(0.6f, 0.9f, 0.6f), Quaternion.identity, "accent");
                Prim(body, PrimitiveType.Sphere, "Helmet", new Vector3(0, 0.75f, 0), new Vector3(1.1f, 0.55f, 1.1f), Quaternion.identity, "glass");
                _crew.Add(body);
            }
            for (int i = 0; i < _crew.Count; i++)
            {
                bool on = i < count;
                _crew[i].gameObject.SetActive(on);
                if (!on) continue;
                _crew[i].localPosition = i == pilotSlot ? new Vector3(0, 1.0f, 1.6f) : CrewSpot(i);
            }
        }

        public Vector3 CrewWorldPosition(int i) => i < _crew.Count ? _crew[i].position + Root.up * 2.2f : Root.position;

        private readonly List<Vector3> _crewLastFeet = new List<Vector3>();
        private readonly List<float> _crewPhase = new List<float>();
        private static readonly Color[] SuitStripes =
        {
            new Color(0.95f, 0.45f, 0.1f), new Color(0.2f, 0.55f, 0.95f), new Color(0.3f, 0.8f, 0.35f),
            new Color(0.9f, 0.25f, 0.3f), new Color(0.85f, 0.75f, 0.2f), new Color(0.65f, 0.35f, 0.85f),
        };

        /// <summary>
        /// 우주복 차림 승무원 (원점 = 발). 흰 우주복에 사람마다 다른 색 띠, 금빛 바이저, 생명 유지 배낭.
        /// 팔다리는 어깨·엉덩이를 축으로 흔들 수 있게 빈 관절 오브젝트에 붙인다.
        /// </summary>
        private Transform CreateCrewFigure(int index)
        {
            var root = new GameObject($"Crew {index}").transform;
            root.SetParent(Root, false);
            var stripe = new Material(Mat("accent")) { color = SuitStripes[index % SuitStripes.Length] };
            string suit = "suit", dark = "frame";
            Prim(root, PrimitiveType.Capsule, "Torso", new Vector3(0, 1.25f, 0), new Vector3(0.62f, 0.45f, 0.42f), Quaternion.identity, suit);
            var band = Prim(root, PrimitiveType.Cylinder, "Stripe", new Vector3(0, 1.32f, 0), new Vector3(0.64f, 0.05f, 0.45f), Quaternion.identity, suit);
            band.GetComponent<MeshRenderer>().sharedMaterial = stripe;
            Prim(root, PrimitiveType.Cube, "Backpack", new Vector3(0, 1.3f, -0.3f), new Vector3(0.5f, 0.62f, 0.24f), Quaternion.identity, suit);
            Prim(root, PrimitiveType.Sphere, "Helmet", new Vector3(0, 1.78f, 0), new Vector3(0.42f, 0.44f, 0.42f), Quaternion.identity, suit);
            Prim(root, PrimitiveType.Sphere, "Visor", new Vector3(0, 1.79f, 0.09f), new Vector3(0.32f, 0.26f, 0.28f), Quaternion.identity, "visor");
            foreach (var (name, x, y, len, thick) in new[] { ("Leg L", -0.14f, 0.9f, 0.44f, 0.2f), ("Leg R", 0.14f, 0.9f, 0.44f, 0.2f),
                                                              ("Arm L", -0.38f, 1.5f, 0.34f, 0.15f), ("Arm R", 0.38f, 1.5f, 0.34f, 0.15f) })
            {
                var joint = new GameObject(name).transform;
                joint.SetParent(root, false);
                joint.localPosition = new Vector3(x, y, 0);
                Prim(joint, PrimitiveType.Capsule, "Limb", new Vector3(0, -len, 0), new Vector3(thick, len, thick), Quaternion.identity, suit);
                if (name.StartsWith("Leg"))
                    Prim(joint, PrimitiveType.Cube, "Boot", new Vector3(0, -y + 0.06f, 0.05f), new Vector3(0.2f, 0.12f, 0.3f), Quaternion.identity, dark);
                else
                    Prim(joint, PrimitiveType.Sphere, "Glove", new Vector3(0, -len * 2 + 0.02f, 0), Vector3.one * 0.13f, Quaternion.identity, dark);
            }
            _crewLastFeet.Add(Vector3.zero);
            _crewPhase.Add(0);
            return root;
        }

        /// <summary>쓰러진 승무원: 바닥에 눕힌다</summary>
        public void SetCrewLying(int i, bool lying)
        {
            if (i >= _crew.Count || !lying) return;
            _crew[i].localRotation = _crew[i].localRotation * Quaternion.Euler(-90, 0, 0);
            _crew[i].localPosition += new Vector3(0, 0.25f, 0);
        }

        private static void SetLimb(Transform crew, string name, float angle)
        {
            var t = crew.Find(name);
            if (t != null) t.localRotation = Quaternion.Euler(angle, 0, 0);
        }

        private static Vector3 CrewSpot(int i)
        {
            Vector3[] spots = { new Vector3(-2.2f, 1.05f, 2.8f), new Vector3(2.2f, 1.05f, 2.8f), new Vector3(-3.4f, 1.05f, -1.2f),
                                new Vector3(3.4f, 1.05f, -1.2f), new Vector3(0f, 1.05f, -3.6f), new Vector3(-3.4f, 1.05f, -3.6f) };
            return spots[i % spots.Length];
        }

        /// <summary>갈고리 줄: 우주선(월드 원점)에서 target(월드)까지. null이면 숨김.</summary>
        public void SetHookLine(Vector3? target)
        {
            _hook.gameObject.SetActive(target.HasValue);
            if (!target.HasValue) return;
            Vector3 a = Root.position + Root.up * 1.5f, b = target.Value;
            Vector3 d = b - a;
            _hook.position = (a + b) * 0.5f;
            _hook.rotation = Quaternion.FromToRotation(Vector3.up, d);
            _hook.localScale = new Vector3(0.08f, d.magnitude * 0.5f, 0.08f);
        }

        // ---------------- 도우미 ----------------

        private Transform Box(Transform parent, string name, Vector3 pos, Vector3 size, string mat, Quaternion? rot = null) =>
            Prim(parent, PrimitiveType.Cube, name, pos, size, rot ?? Quaternion.identity, mat);

        private Transform Prim(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Quaternion rot, string mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = Mat(mat);
            r.shadowCastingMode = ShadowCastingMode.On;
            return go.transform;
        }

        private void Strut(Transform parent, Vector3 a, Vector3 b, float thickness)
        {
            Vector3 d = b - a;
            Prim(parent, PrimitiveType.Cylinder, "Strut", (a + b) * 0.5f, new Vector3(thickness, d.magnitude * 0.5f, thickness),
                 Quaternion.FromToRotation(Vector3.up, d), "frame");
        }

        private static Transform MeshObject(Transform parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return go.transform;
        }

        /// <summary>화염: 노즐 출구(y=0, 반지름 1)에서 아래로 가늘어지며 정점 알파가 줄어든다</summary>
        private static Mesh CreatePlume(int segments)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var idx = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                v.Add(dir); v.Add(dir * 0.15f + Vector3.down);
                Vector3 normal = (dir + Vector3.up * -0.85f).normalized;
                n.Add(normal); n.Add(normal);
                c.Add(new Color(1, 1, 1, 1)); c.Add(new Color(1, 1, 1, 0));
                if (i < segments)
                {
                    int b = i * 2;
                    idx.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
                }
            }
            var mesh = new Mesh { name = "Plume" };
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetColors(c); mesh.SetTriangles(idx, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
