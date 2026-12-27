using System;
using System.Collections.ObjectModel;
using HarmonyLib;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Sail
{
    /// <summary>Right-click menu of player sailing ships: status, auxiliary engine on/off, all sails in / make sail.</summary>
    internal static class Ui
    {
        static bool _installed;

        public static void InstallOnce(Harmony h)
        {
            if (_installed || h == null) return;
            _installed = true;
            try
            {
                var m1 = AccessTools.Method(typeof(ObjectBaseViewModel), "GetContextMenuItems");
                if (m1 != null) h.Patch(m1, postfix: new HarmonyMethod(typeof(Ui), nameof(OwnMenuPost)));
                var m2 = AccessTools.Method(typeof(MapUnitViewModel), "GetContextMenuItems");
                if (m2 != null) h.Patch(m2, postfix: new HarmonyMethod(typeof(Ui), nameof(MapMenuPost)));
            }
            catch (Exception e) { Plugin.Log("menus: " + e.Message); }
        }

        static ContextMenuItem Item(string label, Action act)
        {
            return new ContextMenuItem(label, (TrulyObservableCollection<ContextMenuItem>)null, (System.Windows.Input.ICommand)new DelegateCommand((object _) =>
            {
                try { act?.Invoke(); } catch (Exception e) { Plugin.Log("menu: " + e.Message); }
            }), null, null, null, null, null, null, null);
        }

        static void OwnMenuPost(ObjectBaseViewModel __instance, ref TrulyObservableCollection<ContextMenuItem> __result)
        { try { Add(__instance?._objectBase, __result); } catch (Exception e) { Plugin.Log("menu: " + e.Message); } }

        static void MapMenuPost(MapUnitViewModel __instance, ref TrulyObservableCollection<ContextMenuItem> __result)
        { try { Add(__instance?.Unit?.BaseObject, __result); } catch (Exception e) { Plugin.Log("menu: " + e.Message); } }

        static void Add(ObjectBase o, TrulyObservableCollection<ContextMenuItem> menu)
        {
            if (menu == null || o == null || o._taskforce != Globals._playerTaskforce) return;
            if (!Runner.Ships.TryGetValue(o, out var s) || s.Capsized) return;
            var m = Sub(menu, "Sail");
            m.Add(Item(s.Status(), () => { }));
            if (!s.EngineOn && !s.SailsFurled && !s.Anchored && !s.Aground && s.Man == Manoeuvre.None)
            {
                m.Add(Item("Tack now (bow through the wind)", () => s.GoAbout(true)));
                m.Add(Item("Wear now (stern through the wind)", () => s.GoAbout(false)));
            }
            // all the assists in one place: Ship > Assists (Broadside adds its own there too)
            var a = Sub(menu, "Assists");
            a.Add(Item(s.BeatAssist ? "Beat to windward by the officers: on (switch off)" : "Beat to windward by the officers: off (switch on)", () => s.BeatOverride = !s.BeatAssist));
            a.Add(Item(s.ManAssist ? "Officers choose tack or wear: on (switch off)" : "Officers choose tack or wear: off (switch on)", () => s.ManOverride = !s.ManAssist));
            if (s.Anchored && s.Anch != SailShip.Ground.Weighing)
                a.Add(Item(s.AutoSpring ? "Spring by the officers (at anchor): on (switch off)" : "Spring by the officers (at anchor): off (keep the nearest enemy abeam)", () => s.AutoSpring = !s.AutoSpring));
            if (s.P.EnginePowerKW > 0f)
                m.Add(Item(s.HasSweeps ? (s.EngineOn ? "In sweeps (sail only)" : "Out sweeps (row)") : (s.EngineOn ? "Stop auxiliary engine (sail only)" : "Start auxiliary engine"), s.ToggleEngine));
            if (!s.RigDown) m.Add(Item(s.SailsFurled ? "Make sail" : (s.EngineOn ? (s.HasSweeps ? "Furl all sails (sweeps only)" : "Furl all sails (engine only)") : "Furl all sails"), s.ToggleSails));
            if (!s.Anchored)
            {
                if (s.AnchorsReady > 0) m.Add(Item($"Let go anchor ({s.DepthM():0} m of water)", s.LetGo));
            }
            else
            {
                if (s.Anch != SailShip.Ground.Weighing) m.Add(Item("Weigh anchor", s.Weigh));
                if (s.AnchorsReady > 0 && s.AnchorsDown < 2 && s.Anch != SailShip.Ground.Weighing) m.Add(Item("Let go a second anchor", s.LetGo));
                if (s.Anch != SailShip.Ground.Weighing)
                {
                    float t = s.SpringTarget;
                    if (t > -89f) m.Add(Item($"Spring: cant her 45° more to port ({t - 45f:+0;-0}°)", () => { s.AutoSpring = false; s.SetSpring(t - 45f); }));
                    if (t < 89f) m.Add(Item($"Spring: cant her 45° more to starboard ({t + 45f:+0;-0}°)", () => { s.AutoSpring = false; s.SetSpring(t + 45f); }));
                    if (Mathf.Abs(t) > 1f) m.Add(Item("Cast off the spring", () => { s.AutoSpring = false; s.SetSpring(0f); }));
                }
                m.Add(Item(s.AnchorsDown > 1 ? "Cut the cables (anchors lost)" : "Cut the cable (anchor lost)", s.CutCable));
            }
            if (s.Towing != null) m.Add(Item("Cast off the tow", () => s.CastOffTow()));
            if (s.TowedBy != null) m.Add(Item("Cast off the tow (from her)", () => s.TowedBy.CastOffTow()));
            if (s.TowedBy == null && s.Towing == null && !s.Anchored && !s.Aground)
                foreach (var kv in Runner.Ships)
                {
                    var t = kv.Value;
                    if (t == s || t.Unit == null || t.Unit._taskforce != o._taskforce || t.Towing != null || t.Anchored || t.Aground || t.TowedBy != null) continue;
                    Vector3 d = ((Component)t.Unit).transform.position - ((Component)o).transform.position; d.y = 0f;
                    if (d.magnitude * 67.2f > 400f) continue;
                    var tug = t; m.Add(Item($"Take her in tow by {tug.Name} ({d.magnitude * 67.2f:0} m)", () => tug.TakeInTow(o)));
                }
            switch (s.Job)
            {
                case SailShip.BoatJob.None:
                    if (!s.Anchored && !s.Aground && !s.HasSweeps && s.BoatsReady > 0) m.Add(Item(s.BoatsReady == 1 ? "Boat: tow her (in a calm)" : "Boats: tow her (in a calm)", s.TowWithBoats));
                    if (!s.Anchored && s.BoatsReady > 0) m.Add(Item(s.Aground ? "Boats: kedge her off (toward the deep water)" : "Boats: kedge her ahead", () => s.Kedge()));
                    break;
                case SailShip.BoatJob.Towing:
                    m.Add(Item("Boats: fresh hands to the oars", s.RelieveRowers));
                    m.Add(Item("Boats: kedge her ahead instead", () => s.Kedge()));
                    m.Add(Item("Boats: recall", () => s.RecallBoats()));
                    break;
                case SailShip.BoatJob.Kedging:
                    m.Add(Item("Boats: stop kedging (recall)", () => s.RecallBoats()));
                    break;
            }
            if (s.HasYardCrew) m.Add(Item(s.ManYards ? "Lay down from aloft" : "Man the yards", s.ToggleManYards));
            if (Plugin.TestMenu.Value)
            {
                m.Add(Item("Test: white squall", s.ForceWhiteSquall));
                foreach (var mast in s.MastNames()) { string mm = mast; m.Add(Item("Test: dismast " + mm, () => s.Dismast(mm, "test"))); }
            }
        }

        /// <summary>The shared "Ship" submenu (Sail, Broadside: each finds it or creates it) and its "name" submenu.</summary>
        internal static Collection<ContextMenuItem> Sub(TrulyObservableCollection<ContextMenuItem> menu, string name)
        {
            var top = (Collection<ContextMenuItem>)(object)menu;
            var ship = Find(top, "Ship");
            if (ship == null) { ship = new ContextMenuItem("Ship", new TrulyObservableCollection<ContextMenuItem>(), null, null, null, null, null, null, null, null); top.Add(ship); }
            if (ship.Items == null) ship.Items = new TrulyObservableCollection<ContextMenuItem>();
            var mid = (Collection<ContextMenuItem>)(object)ship.Items;
            var sub = Find(mid, name);
            if (sub == null) { sub = new ContextMenuItem(name, new TrulyObservableCollection<ContextMenuItem>(), null, null, null, null, null, null, null, null); mid.Add(sub); }
            if (sub.Items == null) sub.Items = new TrulyObservableCollection<ContextMenuItem>();
            return (Collection<ContextMenuItem>)(object)sub.Items;
        }
        static ContextMenuItem Find(Collection<ContextMenuItem> c, string label)
        {
            foreach (var it in c) if (it != null && it.Label is string s && s == label) return it;
            return null;
        }

        internal static void Alert(ObjectBase o, string text)
        {
            try { if (o != null && o._taskforce == Globals._playerTaskforce) Globals._mainGameViewModel?.RaiseAlert(o, text); } catch { }
        }
    }
}
