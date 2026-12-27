using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// Sail: square-riggers and every other sailing ship. The plugin decides which sails to set for the ordered speed,
    /// the wind and the heel, works the crew, heels the ship, limits her speed to what the canvas gives, tacks or wears
    /// on its own when the order points into the wind, tears sails and carries away spars in squalls, and in the rare
    /// white squall can capsize a tender ship. The ship's model only shows it (objects &lt;prefix&gt;_set / _furled, Yard_*).
    /// Profile: [Sail] section of the unit's ini, or BepInEx/config/Sail/&lt;objectIniName&gt;.ini.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.silvio.seapower.sail";
        public const string Name = "Sail";
        public const string Version = "0.5.15";
        internal static ManualLogSource L;
        internal static Harmony H;
        internal static ConfigEntry<float> GustStrength, SquallsPerHour, WhiteSquallsPer100Hours, HeelScale, CarryWay, TackLegMinutes, TackConfirmSeconds, MinTackKn, HelmLagSeconds, SailPatienceSeconds, CloseHauledMargin, SetSeconds, FurlSeconds, WindShadowMax;
        internal static ConfigEntry<bool> FineTextures, SinkGuardOn, AllMessages, TestMenu, WindArrow, PlayerBeatAssist, PlayerTackWearAssist, AiSailAssist;
        internal static ConfigEntry<float> SinkGuardPitchFlood;
        internal static ConfigEntry<float> WindArrowPixels, CrewMinPixels;
        static string _logPath;

        private void Awake()
        {
            L = Logger;
            GustStrength = Config.Bind("Wind", "GustStrength", 0.12f, "Gustiness added to the game's steady wind (standard deviation of the gust factor, ~20 s gusts).");
            SquallsPerHour = Config.Bind("Wind", "SquallsPerHour", 2f, "Squalls per hour of game time (+45 % for 1-2 minutes).");
            WhiteSquallsPer100Hours = Config.Bind("Wind", "WhiteSquallsPer100Hours", 0.5f, "Sudden white squalls (+100..160 % in 3-6 s) per 100 hours, from sea state 4 up. The only thing that can capsize a well-handled ship.");
            CarryWay = Config.Bind("Speed", "Inertia", 1f, "Under sail her speed follows the forces (0.5.6): sails against the hull's drag, over her mass. This multiplies the mass: 1 = as computed, 2 = she gathers and loses way twice as slowly, 0 = the game's own acceleration and (motor-ship) slowing down.");
            HeelScale = Config.Bind("Heel", "VisualScale", 1f, "Multiplies the heel shown on the ship model (1 = as computed, 0 = none). Only the model is heeled; the game's physics are untouched.");
            WindShadowMax = Config.Bind("Wind", "WindShadowMax", 0.55f, "Wind taken from a ship close in the lee of another under full sail (0 = no wind shadow). Fades to nothing at 10 mast heights downwind.");
            TackConfirmSeconds = Config.Bind("Steering", "TackConfirmSeconds", 6f, "An order through the wind must stand this long (game seconds) before she goes about.");
            MinTackKn = Config.Bind("Steering", "MinTackKnots", 2.5f, "She goes about (bow through the wind) only with at least this way on her; below it she stands on close-hauled to gather way first.");
            TackLegMinutes = Config.Bind("Steering", "TackLegMinutes", 12f, "Beating straight into the wind: minutes on each tack before going about.");
            HelmLagSeconds = Config.Bind("Steering", "HelmLagSeconds", 150f, "The wind direction used for the course and the choice of canvas is averaged over about this many seconds: the ship no longer chases every passing shift (the shifts still heel her and change her speed).");
            PlayerBeatAssist = Config.Bind("Assists", "PlayerBeatAssist", false, "Your ships: an order into the wind is worked to windward by the officers, tacking on their own (off: she lies as close as she can on the board of your order, and you lay the zig-zag yourself, e.g. with waypoints). Can be changed for each ship in the right-click menu.");
            PlayerTackWearAssist = Config.Bind("Assists", "PlayerTackWearAssist", false, "Your ships: an order that takes her through the wind is carried out by tacking or by wearing as the officers judge best (off: she turns the way the helm is put - bow through the wind is a tack, stern through the wind is wearing; the menu has Tack now / Wear now). Can be changed for each ship.");
            AiSailAssist = Config.Bind("Assists", "AiSailAssist", true, "Ships of the AI: beat to windward and choose between tacking and wearing by themselves (they need it to reach a waypoint to windward).");
            CloseHauledMargin = Config.Bind("Steering", "CloseHauledMargin", 4f, "Degrees kept off the close-hauled limit when beating, so that a header does not leave her in irons.");
            SailPatienceSeconds = Config.Bind("Sails", "PatienceSeconds", 45f, "When the wind changes, a sail is set or furled only if the need lasts this long (speed orders, menu orders and striking canvas in gusts act at once).");
            SetSeconds = Config.Bind("Sails", "SetSeconds", 45f, "Seconds to make sail with a trained crew: every sail is worked at once, so from bare poles to all sail set takes this long (green crews and losses are slower).");
            FurlSeconds = Config.Bind("Sails", "FurlSeconds", 30f, "Seconds to take in sail with a trained crew (all sails at once).");
            AllMessages = Config.Bind("Messages", "AllMessages", false, "Report every sail change (otherwise only damage, squalls, missed stays and capsizing).");
            WindArrow = Config.Bind("Map", "WindArrow", true, "Draws on the battle map, beside each of your sailing ships, an arrow blowing the way the wind blows, with its speed in knots (gusts in brackets).");
            WindArrowPixels = Config.Bind("Map", "WindArrowPixels", 70f, "Length of the wind arrow on screen, in pixels (the same at any zoom).");
            CrewMinPixels = Config.Bind("Crew", "MinShipPixels", 300f, "Crew figures are drawn only when the ship is at least this many pixels long on screen.");
            FineTextures = Config.Bind("Performance", "FineTextures", true, "Ships that come with a relief map: smaller copies of the textures for the distance, and the relief of planks, ropes and canvas.");
            TestMenu = Config.Bind("Debug", "TestMenu", false, "Developer tests in the right-click menu (white squall, dismasting). Leave off.");
            SinkGuardOn = Config.Bind("Physics", "SinkGuard", true, "0.5.8: refuse the game's own sinking check when a sound sailing ship (integrity >= 90 %, flooding < 5 %) spikes past 8 deg pitch or 70 deg roll for a moment at high time compression; set her upright and log it. Off = the game decides.");
            SinkGuardPitchFlood = Config.Bind("Physics", "SinkGuardPitchFlood", 30f, "0.5.10: the game sinks a ship pitching past 8 deg with any compartment flooded beyond minor (a few shot holes in the bow). Sailing ships are held up against that check until the total flooding reaches this percentage (the game itself sinks at 40 %).");
            _logPath = Path.Combine(Paths.BepInExRootPath, "Sail.log");
            try { File.WriteAllText(_logPath, $"{Name} {Version} {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n"); } catch { }
            H = new Harmony(Guid);
            Steering.Install(H);
            Speed.Install(H);
            WindMap.Install(H);
            BattleDamage.Install(H);
            MissionAnchors.Install(H);
            SinkGuard.Install(H);
            var go = new GameObject("Sail_Runner"); DontDestroyOnLoad(go); go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<Runner>();
            L.LogWarning(Name + " " + Version + " loaded");
        }

        internal static void Log(string s)
        {
            try { File.AppendAllText(_logPath, $"[{DateTime.Now:HH:mm:ss}] {s}\n"); } catch { }
        }
    }

    internal class Runner : MonoBehaviour
    {
        internal static readonly Dictionary<ObjectBase, SailShip> Ships = new Dictionary<ObjectBase, SailShip>();
        readonly HashSet<ObjectBase> _plain = new HashSet<ObjectBase>();
        float _scan; object _mission;

        void LateUpdate()
        {
            try
            {
                var om = Singleton<ObjectsManager>.Instance;
                if (om == null || om._listOfAllUnits == null || om._listOfAllUnits.Count == 0) { if (Ships.Count > 0) { Ships.Clear(); _plain.Clear(); } return; }
                object key = Globals._playerTaskforce;
                if (!ReferenceEquals(key, _mission)) { _mission = key; WindMap.Clear(); foreach (var x in Ships.Values) x.DestroyBoats(); Ships.Clear(); _plain.Clear(); Ui.InstallOnce(Plugin.H); }
                _scan -= Time.unscaledDeltaTime;
                if (_scan <= 0f) { _scan = 2f; Scan(om); }
                float dt = GameTime.deltaTime;
                try { WindMap.Sync(); } catch (Exception e) { Plugin.Log("wind map: " + e.Message); }
                if (dt <= 0f) return;
                List<ObjectBase> dead = null;
                foreach (var kv in Ships)
                {
                    var s = kv.Value;
                    if (s.Unit == null || s.Unit.IsDestroyed) { (dead ??= new List<ObjectBase>()).Add(kv.Key); continue; }
                    try { s.Tick(dt); } catch (Exception e) { Plugin.Log("Tick " + s.Name + ": " + e); s.Restore(); (dead ??= new List<ObjectBase>()).Add(kv.Key); }
                }
                if (dead != null) foreach (var d in dead) { if (Ships.TryGetValue(d, out var x)) x.DestroyBoats(); Ships.Remove(d); }
            }
            catch (Exception e) { Plugin.Log("Runner: " + e); Plugin.L.LogError("Sail: " + e.Message); enabled = false; }
        }

        void Scan(ObjectsManager om)
        {
            foreach (var u in om._listOfAllUnits)
            {
                if (u == null || u.IsDestroyed || Ships.ContainsKey(u) || _plain.Contains(u)) continue;
                if (u._obp == null) continue;
                SailShip s = null;
                try { s = SailShip.TryCreate(u); } catch (Exception e) { Plugin.Log("profile " + u.name + ": " + e); }
                if (s == null) { _plain.Add(u); continue; }
                Ships[u] = s;
                Plugin.Log($"sailing ship: {s.Name} - {s.P.Groups.Count} sail groups, {s.P.DispT:0} t, GM {s.P.GM:0.00} m, engine {(s.EngineOn ? "on" : "off")}, hull k {s.P.HullK:0} Fn0 {s.P.Fn0:0.000} wave {s.P.WaveK:0.00}{(s.P.WettedArea > 0f ? $" (lines: {s.P.WettedArea:0} m2, Cp {s.P.Prismatic:0.00})" : "")}");
            }
        }
    }

    /// <summary>The speed she can make: the wanted speed the game will steer for is set from the sails.</summary>
    internal static class Speed
    {
        public static void Install(Harmony h)
        {
            try
            {
                var m = AccessTools.Method(typeof(Compartments), nameof(Compartments.UpdateWantedVelocityInKnots));
                h.Patch(m, postfix: new HarmonyMethod(typeof(Speed), nameof(Post)));
                var t = AccessTools.Method(typeof(Vessel), "applyMainThrust");
                h.Patch(t, prefix: new HarmonyMethod(typeof(Speed), nameof(Thrust)));
            }
            catch (Exception e) { Plugin.Log("speed patch: " + e.Message); }
        }

        /// <summary>0.5.6: under sail her speed is the one integrated from the forces (Tick), written just before the game
        /// moves her: the game's own acceleration and its motor-ship slowing down are left with nothing to do.</summary>
        static void Thrust(Vessel __instance)
        {
            try { if (Runner.Ships.TryGetValue(__instance, out var s)) s.WriteSpeed(); }
            catch (Exception e) { Plugin.Log("thrust: " + e.Message); }
        }

        static void Post(Compartments __instance)
        {
            try { var ob = __instance._baseObject; if (ob != null && Runner.Ships.TryGetValue(ob, out var s)) s.ClampWanted(__instance); }
            catch (Exception e) { Plugin.Log("speed: " + e.Message); }
        }
    }

    /// <summary>Close-hauled limit, tacking and wearing: rewrites the heading error the game is about to steer by.</summary>
    internal static class Steering
    {
        public static void Install(Harmony h)
        {
            try
            {
                var m = AccessTools.Method(typeof(Vessel), nameof(Vessel.SetRudderToHeading));
                h.Patch(m, prefix: new HarmonyMethod(typeof(Steering), nameof(Prefix)));
                Helm.Install(h);
            }
            catch (Exception e) { Plugin.Log("steering patch: " + e.Message); }
        }

        static void Prefix(Vessel __instance, ref float deltaHeading)
        {
            try { if (Runner.Ships.TryGetValue(__instance, out var s)) deltaHeading = s.Steer(deltaHeading); }
            catch (Exception e) { Plugin.Log("steer: " + e.Message); }
        }
    }
}

namespace Sail
{
    /// <summary>
    /// Entry point when the plugin comes from the Workshop (loaded by Anchor Chain, not by BepInEx): adds the BepInEx
    /// plugin to the BepInEx manager object. A copy in BepInEx/plugins is detected and not started twice.
    /// </summary>
    [AnchorChain.ACPlugin(Plugin.Guid, Plugin.Name, Plugin.Version)]
    public class AnchorChainEntry : AnchorChain.IAnchorChainMod
    {
        public void TriggerEntryPoint()
        {
            var mgr = BepInEx.Bootstrap.Chainloader.ManagerObject;
            if (mgr == null) { UnityEngine.Debug.LogWarning("[Sail] BepInEx manager object not found; not started."); return; }
            if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(Plugin.Guid) || mgr.GetComponent<Plugin>() != null)
            { UnityEngine.Debug.LogWarning("[Sail] already loaded (a copy is also in BepInEx/plugins); keep only one copy."); return; }
            mgr.AddComponent<Plugin>();
        }
    }
}
