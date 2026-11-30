using System;
using System.Collections.Generic;

namespace ProperTime.Ship
{
    public enum ItemCategory { LifeSupport, Fuel, Material, Part, Tool, Data }

    /// <summary>
    /// 물건 정의. 원자재는 kg, 부품·도구는 개수(unit)로 센다.
    /// 어디서 나오는가:
    ///   · 지구 궤도 우주 쓰레기 — 위성 파편(금속·플라스틱·구리·전자 부품), 로켓 단(금속·티타늄), 태양전지판 조각(실리콘·유리·구리)
    ///   · 다른 천체 궤도 — 암석(금속·실리콘), 얼음(물), 금속성 소행성 조각(금속·티타늄·구리)
    ///   · 행성 표면 드릴 — 달(실리콘·티타늄: 일메나이트), 화성(실리콘·구리·물), 수성(티타늄·금속) …
    ///   · 버려진 정거장 — 데이터 코어(고급 연구에 필요), 전자 부품
    /// </summary>
    public sealed class ItemInfo
    {
        public Resource Id;
        public string Name;
        public ItemCategory Category;
        public bool Unit;              // 개수로 센다
        public double Stack;           // 가방 한 칸에 들어가는 양
        public float R, G, B;          // 표시 색

        public static readonly Dictionary<Resource, ItemInfo> All = new Dictionary<Resource, ItemInfo>();

        private static void Add(Resource id, string name, ItemCategory cat, bool unit, double stack, float r, float g, float b) =>
            All[id] = new ItemInfo { Id = id, Name = name, Category = cat, Unit = unit, Stack = stack, R = r, G = g, B = b };

        static ItemInfo()
        {
            Add(Resource.Oxygen, "Oxygen", ItemCategory.LifeSupport, false, 2, 0.55f, 0.85f, 1f);
            Add(Resource.Water, "Water", ItemCategory.LifeSupport, false, 10, 0.35f, 0.6f, 1f);
            Add(Resource.Food, "Food", ItemCategory.LifeSupport, false, 4, 0.95f, 0.72f, 0.3f);
            Add(Resource.Hydrogen, "Hydrogen", ItemCategory.Fuel, false, 20, 0.9f, 0.92f, 0.97f);
            Add(Resource.Antimatter, "Antimatter", ItemCategory.Fuel, false, 1, 0.8f, 0.4f, 1f);
            Add(Resource.Metal, "Metal", ItemCategory.Material, false, 200, 0.7f, 0.7f, 0.72f);
            Add(Resource.Plastic, "Plastic", ItemCategory.Material, false, 50, 0.95f, 0.95f, 0.85f);
            Add(Resource.Copper, "Copper", ItemCategory.Material, false, 50, 0.85f, 0.5f, 0.3f);
            Add(Resource.Silicon, "Silicon", ItemCategory.Material, false, 50, 0.45f, 0.5f, 0.6f);
            Add(Resource.Titanium, "Titanium", ItemCategory.Material, false, 50, 0.75f, 0.78f, 0.86f);
            Add(Resource.Glass, "Glass", ItemCategory.Material, false, 30, 0.6f, 0.9f, 0.95f);
            Add(Resource.Electronics, "Scrap electronics", ItemCategory.Material, false, 20, 0.3f, 0.75f, 0.35f);
            Add(Resource.DataCore, "Data core", ItemCategory.Data, true, 5, 1f, 0.85f, 0.3f);
            Add(Resource.Plate, "Metal plate", ItemCategory.Part, true, 20, 0.6f, 0.63f, 0.68f);
            Add(Resource.Wire, "Wire", ItemCategory.Part, true, 20, 0.95f, 0.6f, 0.25f);
            Add(Resource.Pipe, "Pipe", ItemCategory.Part, true, 20, 0.55f, 0.6f, 0.65f);
            Add(Resource.Circuit, "Circuit board", ItemCategory.Part, true, 20, 0.25f, 0.7f, 0.4f);
            Add(Resource.SolarCell, "Solar cell", ItemCategory.Part, true, 20, 0.2f, 0.3f, 0.75f);
            Add(Resource.TitaniumHook, "Titanium hook", ItemCategory.Tool, true, 1, 0.85f, 0.9f, 1f);
            Add(Resource.StunBaton, "Stun baton", ItemCategory.Tool, true, 1, 1f, 0.9f, 0.3f);
        }

        public static ItemInfo Of(Resource r) => All[r];
        public static string Format(Resource r, double amount) => All[r].Unit ? $"×{amount:0}" : amount >= 10 ? $"{amount:0} kg" : $"{amount:0.#} kg";
    }

    /// <summary>제작법: 재료 → 결과. 일부는 제작대가 있어야 하고, 일부는 연구로 열린다.</summary>
    public sealed class Recipe
    {
        public Resource Output;
        public double Count;
        public (Resource res, double amount)[] Inputs;
        public bool NeedsBench;
        public string Tech;           // null = 처음부터

        public static readonly List<Recipe> All = new List<Recipe>
        {
            new Recipe { Output = Resource.Plate, Count = 1, Inputs = new[] { (Resource.Metal, 10.0) } },
            new Recipe { Output = Resource.Pipe, Count = 1, Inputs = new[] { (Resource.Metal, 6.0) } },
            new Recipe { Output = Resource.Wire, Count = 2, Inputs = new[] { (Resource.Copper, 2.0), (Resource.Plastic, 1.0) } },
            new Recipe { Output = Resource.Circuit, Count = 1, Inputs = new[] { (Resource.Wire, 2.0), (Resource.Silicon, 1.0), (Resource.Electronics, 1.0) }, NeedsBench = true, Tech = "electronics" },
            new Recipe { Output = Resource.Glass, Count = 2, Inputs = new[] { (Resource.Silicon, 4.0) }, NeedsBench = true, Tech = "silicon" },
            new Recipe { Output = Resource.SolarCell, Count = 1, Inputs = new[] { (Resource.Silicon, 2.0), (Resource.Glass, 1.0), (Resource.Wire, 1.0) }, NeedsBench = true, Tech = "silicon" },
            new Recipe { Output = Resource.TitaniumHook, Count = 1, Inputs = new[] { (Resource.Titanium, 4.0), (Resource.Wire, 2.0) }, NeedsBench = true, Tech = "titanium" },
            new Recipe { Output = Resource.StunBaton, Count = 1, Inputs = new[] { (Resource.Pipe, 2.0), (Resource.Circuit, 1.0) }, NeedsBench = true, Tech = "titanium" },
        };
    }

    /// <summary>연구: 표본을 연구대에 넣으면 제작법·모듈이 열린다 (래프트의 연구대)</summary>
    public sealed class Tech
    {
        public string Id, Name, Description;
        public (Resource res, double amount)[] Cost;
        public ModuleType[] Modules = Array.Empty<ModuleType>();

        public static readonly List<Tech> All = new List<Tech>
        {
            new Tech { Id = "electronics", Name = "Electronics", Description = "Circuit boards, batteries and lamps.",
                Cost = new[] { (Resource.Electronics, 3.0), (Resource.Copper, 4.0) }, Modules = new[] { ModuleType.Battery, ModuleType.Lamp } },
            new Tech { Id = "silicon", Name = "Silicon & glass", Description = "Melt regolith silicon into glass and solar cells.",
                Cost = new[] { (Resource.Silicon, 6.0) }, Modules = new[] { ModuleType.Solar, ModuleType.Hydroponics } },
            new Tech { Id = "water", Name = "Water systems", Description = "Recycle water and split it into oxygen and hydrogen fuel.",
                Cost = new[] { (Resource.Pipe, 4.0), (Resource.Circuit, 1.0) }, Modules = new[] { ModuleType.Recycler, ModuleType.Electrolyzer } },
            new Tech { Id = "titanium", Name = "Titanium working", Description = "A longer, faster titanium hook, a stun baton and bigger fuel tanks.",
                Cost = new[] { (Resource.Titanium, 6.0) }, Modules = new[] { ModuleType.Tank } },
            new Tech { Id = "fission", Name = "Fission power", Description = "A 500 kW reactor. Needs a data core from a derelict station.",
                Cost = new[] { (Resource.DataCore, 1.0), (Resource.Titanium, 10.0), (Resource.Circuit, 4.0) }, Modules = new[] { ModuleType.Reactor } },
            new Tech { Id = "antimatter", Name = "Antimatter capture", Description = "Magnetic scoop for gas-giant antiprotons. Needs two data cores.",
                Cost = new[] { (Resource.DataCore, 2.0), (Resource.Circuit, 6.0) }, Modules = new[] { ModuleType.AntimatterTrap } },
        };

        public static Tech Find(string id) => All.Find(t => t.Id == id);

        /// <summary>처음부터 지을 수 있는 모듈</summary>
        public static readonly ModuleType[] BaseModules =
        {
            ModuleType.DeckPlate, ModuleType.CraftingBench, ModuleType.ResearchTable, ModuleType.Crate,
            ModuleType.Bed, ModuleType.Table, ModuleType.Chair, ModuleType.PlantPot, ModuleType.Wall,
        };

        public static bool ModuleUnlocked(ModuleType t, ICollection<string> unlocked)
        {
            if (Array.IndexOf(BaseModules, t) >= 0) return true;
            foreach (var tech in All)
                if (Array.IndexOf(tech.Modules, t) >= 0 && unlocked.Contains(tech.Id)) return true;
            return false;
        }

        public static bool RecipeUnlocked(Recipe r, ICollection<string> unlocked) => r.Tech == null || unlocked.Contains(r.Tech);
    }

    /// <summary>
    /// 재료 계산: 가방(먼저) + 배 저장고(나머지)에서 꺼낸다. 순수 계산이라 시험하기 쉽다.
    /// </summary>
    public static class Stock
    {
        public static double Have(Resource r, ProperTime.Player.PlayerState pack, ShipSystems ship) =>
            (pack?.Count(r) ?? 0) + ship.Amount[r];

        public static bool CanPay((Resource res, double amount)[] cost, ProperTime.Player.PlayerState pack, ShipSystems ship)
        {
            foreach (var (res, amount) in cost) if (Have(res, pack, ship) < amount - 1e-9) return false;
            return true;
        }

        public static bool Pay((Resource res, double amount)[] cost, ProperTime.Player.PlayerState pack, ShipSystems ship)
        {
            if (!CanPay(cost, pack, ship)) return false;
            foreach (var (res, amount) in cost)
            {
                double fromPack = pack?.Remove(res, amount) ?? 0;
                ship.Add(res, -(amount - fromPack));
            }
            return true;
        }

        /// <summary>가방에 넣고, 넘치면 배 저장고로</summary>
        public static void Give(Resource r, double amount, ProperTime.Player.PlayerState pack, ShipSystems ship)
        {
            double got = pack != null && !pack.Down ? pack.Add(r, amount) : 0;
            if (got < amount - 1e-9) ship.Add(r, amount - got);
        }

        public static bool Craft(Recipe recipe, ProperTime.Player.PlayerState pack, ShipSystems ship, ICollection<string> unlocked, out string why)
        {
            why = "";
            if (!Tech.RecipeUnlocked(recipe, unlocked)) { why = "not researched"; return false; }
            if (recipe.NeedsBench && ship.Count(ModuleType.CraftingBench) == 0) { why = "needs a crafting bench"; return false; }
            if (!Pay(recipe.Inputs, pack, ship)) { why = "missing materials"; return false; }
            Give(recipe.Output, recipe.Count, pack, ship);
            return true;
        }

        public static bool Research(Tech tech, ProperTime.Player.PlayerState pack, ShipSystems ship, ICollection<string> unlocked, out string why)
        {
            why = "";
            if (unlocked.Contains(tech.Id)) { why = "already researched"; return false; }
            if (ship.Count(ModuleType.ResearchTable) == 0) { why = "needs a research table"; return false; }
            if (!Pay(tech.Cost, pack, ship)) { why = "missing materials"; return false; }
            unlocked.Add(tech.Id);
            return true;
        }
    }
}
