using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// Crew figures of the model (all optional; names matched like the other parts):
    ///   &lt;sail prefix&gt;_crew_&lt;mast&gt;  topmen, shown while that sail is being set or furled (square sails turn with the yards)
    ///   Crew_yards_&lt;mast&gt;          hands manning the yards, on the "Man the yards" order once the canvas is in
    ///   Crew_helm                   helmsmen;  Wheel_spin: the wheel, turned with the rudder (about its fore-and-aft axis)
    ///   Crew_watch_&lt;k&gt;             the watch on deck, k = 1..3: sets 3 and 2 disappear as the ship is knocked about
    ///   Crew_braces_&lt;k&gt;            hands at the braces, k = 1..2: shown while tacking, wearing or working sail
    /// All of them are hidden when the ship is small on screen, sinking or capsized.
    /// </summary>
    internal partial class SailShip
    {
        readonly List<(Transform t, Quaternion rest, SailGroup g, string mast)> _crewAloft = new List<(Transform, Quaternion, SailGroup, string)>();
        readonly List<(Transform t, Quaternion rest, string mast)> _crewYards = new List<(Transform, Quaternion, string)>();
        readonly List<(Transform t, string kind, int k)> _crewDeck = new List<(Transform, string, int)>();
        Transform _wheel; Quaternion _wheelRest;
        readonly List<(Transform t, Quaternion rest, int side, int k)> _sweeps = new List<(Transform, Quaternion, int, int)>();
        float _sweepPhase;
        public bool HasSweeps => _sweeps.Count > 0 || P.Galley;
        public bool ManYards;
        public bool HasYardCrew => _crewYards.Count > 0;
        bool _crewNear = true; double _nextNear; float _shipLen;
        static AccessTools.FieldRef<Vessel, float> _rudder;

        /// <summary>Called from FindLooks for each transform not taken yet; true if it is a crew part.</summary>
        bool TakeCrew(Transform t, string n, Func<string, string, int> at)
        {
            foreach (var g in P.Groups)
            {
                string head = g.ObjectPrefix.ToLowerInvariant() + "_crew_"; int i = at(n, head);
                if (i < 0) continue;
                string mast = n.Substring(i + head.Length); int us = mast.IndexOf('_'); if (us >= 0) mast = mast.Substring(0, us);
                _crewAloft.Add((t, t.localRotation, g, mast)); return true;
            }
            int j = at(n, "crew_yards_");
            if (j >= 0) { string mast = n.Substring(j + 11); int us = mast.IndexOf('_'); if (us >= 0) mast = mast.Substring(0, us); _crewYards.Add((t, t.localRotation, mast)); return true; }
            foreach (var kind in new[] { "crew_watch_", "crew_braces_" })
            {
                j = at(n, kind); if (j < 0) continue;
                string rest = n.Substring(j + kind.Length); int us = rest.IndexOf('_'); if (us >= 0) rest = rest.Substring(0, us);
                int.TryParse(rest, out int k); _crewDeck.Add((t, kind, Math.Max(1, k))); return true;
            }
            if (at(n, "crew_helm") >= 0) { _crewDeck.Add((t, "crew_helm", 1)); return true; }
            if (at(n, "wheel_spin") >= 0) { _wheel = t; _wheelRest = t.localRotation; return true; }
            j = at(n, "sweep_");
            if (j >= 0)
            {   // Sweep_<S|P>_<k>: long oars, origin on the thole; shown and pulled only while the "engine" (the sweeps) is on
                string rest = n.Substring(j + 6); int side = rest.StartsWith("p") ? -1 : 1; int k = 0;
                int us = rest.IndexOf('_'); if (us >= 0) int.TryParse(rest.Substring(us + 1).Split('_')[0], out k);
                _sweeps.Add((t, t.localRotation, side, k)); t.gameObject.SetActive(false); return true;
            }
            return false;
        }

        public void ToggleManYards()
        {
            if (!ManYards)
            {
                ManYards = true;
                if (!SailsFurled) ToggleSails();
                Event("Hands aloft: man the yards", true);
            }
            else { ManYards = false; Event("Lay down from aloft", true); }
        }

        static void Show(Transform t, bool on) { if (t != null && t.gameObject.activeSelf != on) t.gameObject.SetActive(on); }

        /// <summary>Sweeps: out and pulling while the auxiliary "engine" runs (a ship with Sweeps=... in [Sail] rows instead of steaming).
        /// About 18 strokes a minute with a full, trained crew; slower and fewer with a green or depleted one.</summary>
        void SweepLooks()
        {
            if (_sweeps.Count == 0) return;
            bool alive = !Capsized && !(Unit.Compartments?._isSinking ?? false) && !Unit.IsDestroyed;
            bool on = alive && EngineOn;
            float rate = 0.30f / Mathf.Clamp(CrewFactor, 0.7f, 2.5f);
            _sweepPhase += Time.deltaTime * rate * 2f * Mathf.PI; if (_sweepPhase > 1000f) _sweepPhase -= 2f * Mathf.PI * 150f;
            float sweep = 24f * Mathf.Cos(_sweepPhase);                         // + : blade forward (catch), - : blade aft (finish); sin>0 = the drive
            float lift = Mathf.Sin(_sweepPhase) < 0f ? -9f * Mathf.Sin(_sweepPhase) : 0f;  // recovery (blade going forward): out of the water
            foreach (var (t, rest, side, k) in _sweeps)
            {
                Show(t, on);
                if (on) t.localRotation = rest * Quaternion.AngleAxis(-sweep * side, Vector3.up) * Quaternion.AngleAxis(lift * side, Vector3.forward);
            }
        }

        void CrewLooks(Quaternion turn)
        {
            SweepLooks();
            if (_crewAloft.Count == 0 && _crewYards.Count == 0 && _crewDeck.Count == 0 && _wheel == null) return;
            double now = GameTime.missionElapsedTime;
            if (now >= _nextNear || now < _nextNear - 5) { _nextNear = now + 0.5; _crewNear = Near(); }
            bool alive = !Capsized && !(Unit.Compartments?._isSinking ?? false) && !Unit.IsDestroyed;
            bool show = alive && _crewNear;
            float harm = HullHarm();
            bool working = Man == Manoeuvre.Tacking || Man == Manoeuvre.Wearing;
            bool allIn = true;
            foreach (var g in P.Groups) { if (g.Active) working = true; if (g.State > 0.02f && g.Usable) allIn = false; }

            foreach (var (t, rest, g, mast) in _crewAloft)
            {
                bool on = show && g.Active && g.Usable && !g.Lost.Contains(mast) && !_lostMasts.Contains(mast);
                Show(t, on);
                if (on && g.Square) t.localRotation = rest * turn;
            }
            foreach (var (t, rest, mast) in _crewYards)
            {
                bool on = show && ManYards && allIn && !_lostMasts.Contains(mast);
                Show(t, on);
                if (on) t.localRotation = rest * turn;
            }
            foreach (var (t, kind, k) in _crewDeck)
            {
                bool on = show;
                if (kind == "crew_watch_") on &= harm < (k >= 3 ? 0.3f : k == 2 ? 0.55f : 0.85f);
                else if (kind == "crew_braces_") on &= working && harm < (k >= 2 ? 0.45f : 0.8f);
                Show(t, on);
            }
            if (_wheel != null)
            {
                float rud = 0f;
                try { _rudder ??= AccessTools.FieldRefAccess<Vessel, float>("_currentRudderAngle"); rud = _rudder(Vessel); } catch { }
                _wheel.localRotation = _wheelRest * Quaternion.AngleAxis(rud * 12f, Vector3.forward);   // about 1.2 turns hard over
            }
        }

        /// <summary>Figures are drawn only when the ship looks big enough on screen for them to be seen.</summary>
        bool Near()
        {
            try
            {
                var cam = Camera.main; if (cam == null) return true;
                var tr = ((Component)Unit).transform;
                if (_shipLen <= 0f)
                {
                    var b = new Bounds(tr.position, Vector3.zero); bool any = false;
                    foreach (var r in tr.GetComponentsInChildren<Renderer>(false)) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
                    _shipLen = any ? Mathf.Max(b.size.x, b.size.z) : 0f;
                    if (_shipLen <= 0f) return true;
                }
                Vector3 a = cam.WorldToScreenPoint(tr.position), c = cam.WorldToScreenPoint(tr.position + cam.transform.right * _shipLen);
                if (a.z < 0f) return false;                               // behind the camera
                return Vector2.Distance(a, c) >= Plugin.CrewMinPixels.Value;
            }
            catch { return true; }
        }
    }
}
