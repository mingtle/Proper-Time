using System;
using System.Collections.Generic;
using ProperTime.Audio;
using ProperTime.Game;
using ProperTime.Player;
using ProperTime.Ship;
using UnityEngine;

namespace ProperTime.Demo
{
    /// <summary>
    /// Tab 화면: [가방·저장고] [제작] [연구].
    ///   · 칸을 끌어다 놓아 옮기기·바꾸기, 저장고로 끌면 넣기, 저장고 칸을 가방으로 끌면 꺼내기
    ///   · 오른쪽 클릭: 먹기·마시기·산소 채우기 (아니면 저장고에 넣기)
    /// </summary>
    public partial class SolarSystemDemo
    {
        private int _invTab;
        private int _dragSlot = -1;                 // 가방 칸
        private Resource? _dragRes;                 // 저장고 물건
        private Vector2 _craftScroll, _researchScroll, _storeScroll;
        private string _invHint = "";

        private static readonly Color Panel1 = new Color(0.05f, 0.07f, 0.1f, 0.94f);
        private static readonly Color SlotBg = new Color(0.14f, 0.16f, 0.2f, 0.95f);

        private void DrawInventory(GUIStyle b)
        {
            if (!_storageOpen) { _dragSlot = -1; _dragRes = null; return; }
            EnsureHudTextures();
            float W = Mathf.Min(940, Screen.width - 40), H = Mathf.Min(600, Screen.height - 60);
            var box = new Rect((Screen.width - W) * 0.5f, (Screen.height - H) * 0.5f, W, H);
            Panel(new Rect(0, 0, Screen.width, Screen.height), 0.35f);
            RoundBox(box, Panel1);

            // 탭
            string[] tabs = { Loc.T("Pack & storage"), Loc.T("Crafting"), Loc.T("Research") };
            float tw = 180;
            for (int i = 0; i < tabs.Length; i++)
            {
                var r = new Rect(box.x + 16 + i * (tw + 8), box.y + 14, tw, 36);
                bool sel = i == _invTab;
                RoundBox(r, sel ? HudAccent : new Color(1, 1, 1, 0.08f));
                if (GUI.Button(r, GUIContent.none, GUIStyle.none)) { _invTab = i; Sfx(SoundId.Click, 0.5f); }
                GUI.Label(r, tabs[i], Style(b, 15, sel ? new Color(0.1f, 0.08f, 0.02f) : HudText, TextAnchor.MiddleCenter, true));
            }
            GUI.Label(new Rect(box.xMax - 240, box.y + 14, 224, 36), Loc.T("Tab / Esc to close"), Style(b, 12, HudDim, TextAnchor.MiddleRight));

            var content = new Rect(box.x + 16, box.y + 64, box.width - 32, box.height - 80);
            _invHint = "";
            switch (_invTab)
            {
                case 0: DrawPackTab(b, content); break;
                case 1: DrawCraftTab(b, content); break;
                case 2: DrawResearchTab(b, content); break;
            }
            if (_invHint.Length > 0)
                GUI.Label(new Rect(box.x + 16, box.yMax - 26, box.width - 32, 20), _invHint, Style(b, 12, HudDim, TextAnchor.MiddleLeft));
        }

        // ---------------- 가방·저장고 ----------------

        private void ItemTile(GUIStyle b, Rect r, Resource item, double amount, bool dim = false)
        {
            var info = ItemInfo.Of(item);
            var c = new Color(info.R, info.G, info.B, dim ? 0.4f : 1f);
            RoundBox(new Rect(r.x + 8, r.y + 8, r.width - 16, r.height - 30), c);
            var ts = Style(b, 10, new Color(0.06f, 0.06f, 0.08f), TextAnchor.MiddleCenter, true);
            ts.wordWrap = true;
            GUI.Label(new Rect(r.x + 9, r.y + 8, r.width - 18, r.height - 30), ItemShort(item), ts);
            ShadowLabel(new Rect(r.x, r.yMax - 22, r.width - 6, 20), ItemInfo.Format(item, amount), Style(b, 11, HudText, TextAnchor.MiddleRight, true));
        }

        private void DrawPackTab(GUIStyle b, Rect area)
        {
            var me = Me;
            var e = Event.current;
            bool near = NearStorage(_localId);
            float slot = 74, gap = 8;
            int cols = 5;
            var packArea = new Rect(area.x, area.y + 28, cols * (slot + gap), 4 * (slot + gap));
            GUI.Label(new Rect(area.x, area.y, 400, 24), Loc.T("Your pack"), Style(b, 15, HudText, TextAnchor.MiddleLeft, true));
            GUI.Label(new Rect(area.x + 120, area.y, 300, 24), Loc.T("(slots 1–8 are your hotbar)"), Style(b, 12, HudDim, TextAnchor.MiddleLeft));

            int hoverSlot = -1;
            for (int i = 0; i < PlayerState.SlotCount; i++)
            {
                var r = new Rect(packArea.x + (i % cols) * (slot + gap), packArea.y + (i / cols) * (slot + gap), slot, slot);
                if (r.Contains(e.mousePosition)) hoverSlot = i;
                RoundBox(r, i < PlayerState.HotbarCount ? new Color(0.18f, 0.2f, 0.25f, 0.95f) : SlotBg);
                if (i == hoverSlot) RoundBox(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), new Color(1, 1, 1, 0.12f));
                GUI.Label(new Rect(r.x + 5, r.y + 2, 20, 14), (i + 1).ToString(), Style(b, 10, HudDim, TextAnchor.UpperLeft));
                if (i == 0) { DrawHammerIcon(new Rect(r.x + 18, r.y + 12, r.width - 36, r.height - 30)); GUI.Label(new Rect(r.x, r.yMax - 20, r.width, 16), Loc.T("Hammer"), Style(b, 10, HudText)); continue; }
                if (!me.Slots[i].Used || i == _dragSlot) continue;
                ItemTile(b, r, me.Slots[i].Item, me.Slots[i].Kg);
            }

            // 배 저장고
            var storeArea = new Rect(packArea.xMax + 30, area.y + 28, area.xMax - packArea.xMax - 30, area.height - 90);
            GUI.Label(new Rect(storeArea.x, area.y, 300, 24), Loc.T("Ship storage"), Style(b, 15, HudText, TextAnchor.MiddleLeft, true));
            if (!near) GUI.Label(new Rect(storeArea.x + 110, area.y, storeArea.width - 110, 24), Loc.T("Go to the habitat door or a crate to use storage"), Style(b, 12, HudBad, TextAnchor.MiddleLeft));
            RoundBox(storeArea, new Color(1, 1, 1, near ? 0.04f : 0.02f));
            var items = new List<Resource>();
            foreach (Resource r in Enum.GetValues(typeof(Resource)))
                if (_res.Amount[r] > 0.01 && ItemInfo.Of(r).Category != ItemCategory.Fuel) items.Add(r);
            int scols = Mathf.Max(1, (int)((storeArea.width - 12) / (slot + gap)));
            float contentH = Mathf.Ceil(items.Count / (float)scols) * (slot + gap) + 8;
            _storeScroll = GUI.BeginScrollView(storeArea, _storeScroll, new Rect(0, 0, storeArea.width - 20, contentH));
            Resource? hoverRes = null;
            for (int k = 0; k < items.Count; k++)
            {
                var r = new Rect(8 + (k % scols) * (slot + gap), 8 + (k / scols) * (slot + gap), slot, slot);
                RoundBox(r, SlotBg);
                if (r.Contains(e.mousePosition)) { hoverRes = items[k]; RoundBox(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), new Color(1, 1, 1, 0.12f)); }
                ItemTile(b, r, items[k], _res.Amount[items[k]], !near);
            }
            GUI.EndScrollView();
            bool overStore = storeArea.Contains(e.mousePosition);

            // 아래 버튼
            float by = area.yMax - 50;
            GUI.enabled = near;
            if (Button(b, new Rect(storeArea.x, by, 220, 36), Loc.T("Put everything in storage"))) Issue(new Command { Type = Cmd.Deposit });
            if (Button(b, new Rect(storeArea.x + 230, by, 220, 36), Loc.T("Refill suit oxygen"))) Issue(new Command { Type = Cmd.Refill });
            GUI.enabled = true;

            // ---- 마우스: 끌기·놓기·오른쪽 클릭 ----
            if (e.type == EventType.MouseDown)
            {
                if (e.button == 0 && hoverSlot > 0 && me.Slots[hoverSlot].Used) { _dragSlot = hoverSlot; e.Use(); }
                else if (e.button == 0 && hoverRes.HasValue && near) { _dragRes = hoverRes; e.Use(); }
                else if (e.button == 1 && hoverSlot > 0 && me.Slots[hoverSlot].Used)
                {
                    var it = me.Slots[hoverSlot].Item;
                    if (it == Resource.Food || it == Resource.Water || it == Resource.Oxygen) Issue(new Command { Type = Cmd.UseItem, I0 = hoverSlot });
                    else if (near) Issue(new Command { Type = Cmd.DepositSlot, I0 = hoverSlot });
                    e.Use();
                }
                else if (e.button == 1 && hoverRes.HasValue && near)
                {
                    Issue(new Command { Type = Cmd.Take, I0 = (int)hoverRes.Value, D = ItemInfo.Of(hoverRes.Value).Stack });
                    e.Use();
                }
            }
            if (e.type == EventType.MouseUp && e.button == 0)
            {
                if (_dragSlot > 0)
                {
                    if (hoverSlot > 0 && hoverSlot != _dragSlot) Issue(new Command { Type = Cmd.MoveSlot, I0 = _dragSlot, I1 = hoverSlot });
                    else if (overStore && near) Issue(new Command { Type = Cmd.DepositSlot, I0 = _dragSlot });
                    Sfx(SoundId.Click, 0.4f);
                }
                else if (_dragRes.HasValue && packArea.Contains(e.mousePosition))
                {
                    Issue(new Command { Type = Cmd.Take, I0 = (int)_dragRes.Value, D = ItemInfo.Of(_dragRes.Value).Stack });
                    Sfx(SoundId.Click, 0.4f);
                }
                _dragSlot = -1; _dragRes = null;
                e.Use();
            }
            // 끌고 있는 물건
            if (_dragSlot > 0 && me.Slots[_dragSlot].Used) ItemTile(b, new Rect(e.mousePosition.x - 34, e.mousePosition.y - 34, 68, 68), me.Slots[_dragSlot].Item, me.Slots[_dragSlot].Kg);
            if (_dragRes.HasValue) ItemTile(b, new Rect(e.mousePosition.x - 34, e.mousePosition.y - 34, 68, 68), _dragRes.Value, Math.Min(_res.Amount[_dragRes.Value], ItemInfo.Of(_dragRes.Value).Stack));

            // 생존 상태 요약
            float sy = packArea.yMax + 6;
            var st = Style(b, 13, HudText, TextAnchor.MiddleLeft);
            GUI.Label(new Rect(area.x, sy, packArea.width, 20), Loc.F("Health {0}% · Food {1}% · Water {2}% · Suit O₂ {3}%",
                (me.Health * 100).ToString("0"), (me.Food * 100).ToString("0"), (me.Water * 100).ToString("0"), (me.SuitO2 / PlayerState.SuitO2Capacity * 100).ToString("0")), st);
            string days(Resource r) { double d = _res.DaysLeft(r); return double.IsInfinity(d) ? "∞" : d > 999 ? ">999" : d.ToString("0.0"); }
            GUI.Label(new Rect(area.x, sy + 20, packArea.width, 20), Loc.F("Habitat air {0} days · fuel Δv {1} km/s · battery {2}%",
                days(Resource.Oxygen), (_res.MainEngineDeltaV / 1000).ToString("0.0"), (_res.BatteryEnergy / Math.Max(_res.BatteryCapacity, 1) * 100).ToString("0")), Style(b, 12, HudDim, TextAnchor.MiddleLeft));

            _invHint = hoverSlot > 0 && me.Slots[hoverSlot].Used ? ItemHint(me.Slots[hoverSlot].Item)
                     : hoverRes.HasValue ? ItemHint(hoverRes.Value)
                     : Loc.T("Drag to move · drag into storage to store · right-click to use or store");
        }

        private static string ItemHint(Resource r) => Loc.T(ItemInfo.Of(r).Name) + " — " + Loc.T(r switch
        {
            Resource.Metal => "From debris and drilling. Craft into plates and pipes.",
            Resource.Plastic => "From satellite junk and capsules. For wire, beds, chairs.",
            Resource.Copper => "From satellites, solar panels, metallic asteroids, Mars. For wire.",
            Resource.Silicon => "From solar panel fragments, rocks, and drilling on the Moon or Mars.",
            Resource.Titanium => "From rocket stages, metallic asteroids, and the Moon (ilmenite).",
            Resource.Glass => "From solar panel fragments, or melt silicon at the bench.",
            Resource.Electronics => "From satellites, derelict stations and drones.",
            Resource.DataCore => "Only from derelict stations. Needed for advanced research.",
            Resource.Food => "Right-click to eat.",
            Resource.Water => "Right-click to drink.",
            Resource.Oxygen => "Right-click to refill your suit.",
            _ => "Crafted part.",
        });

        private bool Button(GUIStyle b, Rect r, string text, bool primary = false)
        {
            bool hover = r.Contains(Event.current.mousePosition) && GUI.enabled;
            RoundBox(r, !GUI.enabled ? new Color(1, 1, 1, 0.05f) : primary ? (hover ? new Color(1f, 0.9f, 0.5f) : HudAccent) : new Color(1, 1, 1, hover ? 0.2f : 0.1f));
            GUI.Label(r, text, Style(b, 13, primary && GUI.enabled ? new Color(0.1f, 0.08f, 0.02f) : GUI.enabled ? HudText : HudDim, TextAnchor.MiddleCenter, true));
            bool clicked = GUI.Button(r, GUIContent.none, GUIStyle.none);
            if (clicked) Sfx(SoundId.Click, 0.5f);
            return clicked;
        }

        // ---------------- 제작 ----------------

        private void CostLine(GUIStyle b, Rect r, (Resource res, double amount)[] cost)
        {
            float x = r.x;
            foreach (var (res, amount) in cost)
            {
                double have = Stock.Have(res, Me, _res);
                bool ok = have >= amount - 1e-9;
                var info = ItemInfo.Of(res);
                RoundBox(new Rect(x, r.y + 5, 14, 14), new Color(info.R, info.G, info.B));
                string t = $"{Loc.T(info.Name)} {Math.Floor(have)}/{amount}";
                var s = Style(b, 12, ok ? HudText : HudBad, TextAnchor.MiddleLeft);
                float w = s.CalcSize(new GUIContent(t)).x;
                GUI.Label(new Rect(x + 18, r.y, w + 4, 24), t, s);
                x += w + 34;
            }
        }

        private void DrawCraftTab(GUIStyle b, Rect area)
        {
            bool bench = _res.Count(ModuleType.CraftingBench) > 0;
            GUI.Label(new Rect(area.x, area.y, area.width, 22),
                bench ? Loc.T("Crafting bench ready — all recipes available") : Loc.T("No crafting bench: only hand recipes. Build one with the hammer."),
                Style(b, 13, bench ? new Color(0.5f, 1f, 0.6f) : HudAccent, TextAnchor.MiddleLeft));
            var view = new Rect(area.x, area.y + 30, area.width, area.height - 60);
            float rowH = 62;
            _craftScroll = GUI.BeginScrollView(view, _craftScroll, new Rect(0, 0, view.width - 20, Recipe.All.Count * rowH));
            for (int i = 0; i < Recipe.All.Count; i++)
            {
                var rc = Recipe.All[i];
                var r = new Rect(0, i * rowH, view.width - 24, rowH - 6);
                bool unlocked = Tech.RecipeUnlocked(rc, _unlocked);
                bool benchOk = !rc.NeedsBench || bench;
                RoundBox(r, new Color(1, 1, 1, 0.05f));
                ItemTile(b, new Rect(r.x + 4, r.y + 2, 52, 52), rc.Output, rc.Count, !unlocked);
                var info = ItemInfo.Of(rc.Output);
                GUI.Label(new Rect(r.x + 66, r.y + 4, 360, 22), Loc.T(info.Name) + (rc.Count > 1 ? $" ×{rc.Count}" : ""), Style(b, 15, unlocked ? HudText : HudDim, TextAnchor.MiddleLeft, true));
                if (!unlocked) GUI.Label(new Rect(r.x + 66, r.y + 28, 500, 22), Loc.F("Research \"{0}\" first", Loc.T(Tech.Find(rc.Tech).Name)), Style(b, 12, HudDim, TextAnchor.MiddleLeft));
                else CostLine(b, new Rect(r.x + 66, r.y + 26, r.width - 300, 24), rc.Inputs);
                if (rc.NeedsBench) GUI.Label(new Rect(r.xMax - 330, r.y + 4, 100, 22), Loc.T("bench"), Style(b, 11, benchOk ? HudDim : HudBad, TextAnchor.MiddleRight));
                GUI.enabled = unlocked && benchOk && Stock.CanPay(rc.Inputs, Me, _res);
                if (Button(b, new Rect(r.xMax - 220, r.y + 10, 100, 34), Loc.T("Craft"), true)) Issue(new Command { Type = Cmd.Craft, I0 = i, I1 = 1 });
                if (Button(b, new Rect(r.xMax - 112, r.y + 10, 100, 34), "×5")) Issue(new Command { Type = Cmd.Craft, I0 = i, I1 = 5 });
                GUI.enabled = true;
            }
            GUI.EndScrollView();
            _invHint = Loc.T("Materials come from your pack first, then ship storage. Results go into your pack.");
        }

        // ---------------- 연구 ----------------

        private void DrawResearchTab(GUIStyle b, Rect area)
        {
            bool table = _res.Count(ModuleType.ResearchTable) > 0;
            GUI.Label(new Rect(area.x, area.y, area.width, 22),
                table ? Loc.T("Research table ready — study samples to unlock blueprints") : Loc.T("Build a research table with the hammer to research."),
                Style(b, 13, table ? new Color(0.5f, 1f, 0.6f) : HudAccent, TextAnchor.MiddleLeft));
            var view = new Rect(area.x, area.y + 30, area.width, area.height - 60);
            float rowH = 84;
            _researchScroll = GUI.BeginScrollView(view, _researchScroll, new Rect(0, 0, view.width - 20, Tech.All.Count * rowH));
            for (int i = 0; i < Tech.All.Count; i++)
            {
                var t = Tech.All[i];
                var r = new Rect(0, i * rowH, view.width - 24, rowH - 8);
                bool done = _unlocked.Contains(t.Id);
                RoundBox(r, done ? new Color(0.3f, 0.8f, 0.4f, 0.12f) : new Color(1, 1, 1, 0.05f));
                GUI.Label(new Rect(r.x + 14, r.y + 4, 400, 24), (done ? "✓ " : "") + Loc.T(t.Name), Style(b, 16, done ? new Color(0.55f, 1f, 0.65f) : HudText, TextAnchor.MiddleLeft, true));
                GUI.Label(new Rect(r.x + 14, r.y + 28, r.width - 260, 20), Loc.T(t.Description), Style(b, 12, HudDim, TextAnchor.MiddleLeft));
                var unlocks = new List<string>();
                foreach (var m in t.Modules) unlocks.Add(Loc.T(ModuleSpec.All[m].Name));
                foreach (var rc in Recipe.All) if (rc.Tech == t.Id) unlocks.Add(Loc.T(ItemInfo.Of(rc.Output).Name));
                if (!done) CostLine(b, new Rect(r.x + 14, r.y + 50, r.width - 260, 24), t.Cost);
                else GUI.Label(new Rect(r.x + 14, r.y + 50, r.width - 260, 22), Loc.T("Unlocked") + ": " + string.Join(", ", unlocks), Style(b, 12, HudText, TextAnchor.MiddleLeft));
                if (!done)
                {
                    GUI.Label(new Rect(r.xMax - 240, r.y + 50, 230, 22), Loc.T("Unlocks") + ": " + string.Join(", ", unlocks), Style(b, 11, HudDim, TextAnchor.MiddleRight));
                    GUI.enabled = table && Stock.CanPay(t.Cost, Me, _res);
                    if (Button(b, new Rect(r.xMax - 130, r.y + 10, 116, 34), Loc.T("Research"), true)) Issue(new Command { Type = Cmd.Research, I0 = i });
                    GUI.enabled = true;
                }
            }
            GUI.EndScrollView();
            _invHint = Loc.T("Research uses up the samples. Data cores come only from derelict stations around other worlds.");
        }
    }
}
