using System;
using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// The ship's boats. 0.5.15: they are her own - the ones that lie on her deck or hang in her davits, one submodel each,
    /// listed in her profile. Hoisted out (BoatLowerSec, a few minutes, by her hands) they are gone from the deck, and lie
    /// in the water with their own oars and men (men away from the guns and the rigging: Hands); hoisted in, they are back
    /// in their places. A boat shot to pieces does not come back. A ship without boats cannot be towed by boats nor kedge.
    ///  - Tow: in a calm (true wind under 7 kn) the boats tow her ahead, at what their oars can pull against her hull.
    ///    The rowers tire after half an hour; relieve them to recover. A breeze springing up (over 9 kn) sends them back aboard.
    ///  - Kedge: the biggest boat carries the kedge anchor out ahead (or toward the deep water when she is aground), lets it go,
    ///    and the hands heave her up to it at the capstan; again and again while the order stands. It also warps her out
    ///    of a harbour against the wind, and kedges her off a shoal if she is not hard aground.
    ///  - Under fire: shot striking near the ship kills rowers; a boat with too few men left is lost.
    ///  - The AI hoists them out by itself in a calm when no enemy is near (to close or to escape), and kedges off when
    ///    aground; it never sends its boats out under fire.
    /// Profile keys ([Sail]): Boat1..Boat12, BoatLowerSec (300). See docs/MANUAL.md.
    /// </summary>
    internal partial class SailShip
    {
        public enum BoatJob { None, Lowering, Towing, Kedging, Hoisting }
        public BoatJob Job = BoatJob.None;
        BoatJob _after;                                  // what the boats do once they are in the water
        public int MenAway;
        int[] _rowers;                                   // men in each boat away (0: lost)
        int[] _out = new int[0];                         // which of her boats they are (index in P.BoatList)
        readonly HashSet<int> _boatsLost = new HashSet<int>();
        double _jobT0, _fatigueT0, _relieveUntil, _nextBoatAi, _calmSince = -1, _breezeSince = -1;
        float _kedgeDist = 250f;
        /// <summary>Boats she still has, aboard or away.</summary>
        public int BoatsReady => P.BoatList.Count - _boatsLost.Count;

        // kedging
        GeoPosition _kedgeGeo, _kedgeBoat; float _kedgeBrg; int _kedgePhase; double _kedgeT; bool _kedgeOff, _kedgeAgain;

        public bool BoatsBusy => Job != BoatJob.None;

        /// <summary>Her boats that are not lost: for the tow all of them, the biggest first; for the kedge the biggest.</summary>
        int[] PickBoats(BoatJob job)
        {
            var l = new List<int>(); for (int i = 0; i < P.BoatList.Count; i++) if (!_boatsLost.Contains(i)) l.Add(i);
            l.Sort((a, b) => { int c = P.BoatList[b].L.CompareTo(P.BoatList[a].L); return c != 0 ? c : a.CompareTo(b); });
            if (job == BoatJob.Kedging && l.Count > 1) l.RemoveRange(1, l.Count - 1);
            return l.ToArray();
        }
        int FullCrew(int i) => i < _out.Length ? P.BoatList[_out[i]].Men : 1;

        // ---------------------------------------------------------------- orders
        public void TowWithBoats()
        {
            if (HasSweeps) { Event("She has her own sweeps: out sweeps instead of towing with the boat", true); return; }
            if (TwsKn > 7f) { Event($"Too much wind for the boats to tow her ({TwsKn:0} kn): she can sail", true); return; }
            if (Anchored || Aground) { Event("She cannot be towed at anchor or aground", true); return; }
            if (BoatsReady <= 0) { Event(P.BoatList.Count == 0 ? "She carries no boats" : "She has no boats left", true); return; }
            StartBoats(BoatJob.Towing);
        }

        public void Kedge(float? bearing = null)
        {
            if (Anchored) { Event("Weigh anchor first", true); return; }
            if (BoatsReady <= 0) { Event(P.BoatList.Count == 0 ? "She carries no boats" : "She has no boats left", true); _nextBoatAi = GameTime.missionElapsedTime + 3600.0; return; }
            float brg = bearing ?? ((Component)Unit).transform.eulerAngles.y;
            if (Aground)
            {
                float d0 = DepthM();
                if (d0 < 0.85f * P.Draft) { Event($"She is hard aground ({d0:0.0} m of water, she draws {P.Draft:0.0}): she will not come off", true); return; }
                brg = DeepestBearing();
                _kedgeOff = true;
            }
            else _kedgeOff = false;
            float dist = KedgeDistance(brg);
            if (dist <= 0f) { Event($"Too deep to kedge: {DepthAt(brg, 60f):0} m of water even close to her", true); _nextBoatAi = GameTime.missionElapsedTime + 600.0; return; }
            _kedgeDist = dist;
            _kedgeBrg = brg; _kedgeAgain = true; _kedgePhase = 0;
            if (Job == BoatJob.Towing) { Job = BoatJob.Kedging; BeginKedgeCycle(); return; }
            StartBoats(BoatJob.Kedging);
            Event(_kedgeOff ? $"Kedging her off toward the deep water ({brg:000}°)" : $"Kedging ahead ({brg:000}°): the launch carries out the kedge", true);
        }

        public void RecallBoats(string why = null)
        {
            if (Job == BoatJob.None || Job == BoatJob.Hoisting) return;
            if (Job == BoatJob.Lowering) { double done = GameTime.missionElapsedTime - _jobT0; Job = BoatJob.Hoisting; _jobT0 = GameTime.missionElapsedTime - Math.Max(0.0, _lowerSec * 0.8f - done); _kedgeAgain = false; Event(why ?? "Boats back aboard", true); return; }
            Job = BoatJob.Hoisting; _jobT0 = GameTime.missionElapsedTime; _kedgeAgain = false;
            Event(why ?? "Recalling the boats", true);
        }

        public void RelieveRowers()
        {
            if (Job != BoatJob.Towing) return;
            _relieveUntil = GameTime.missionElapsedTime + 120.0; _fatigueT0 = GameTime.missionElapsedTime + 120.0;
            Event("Fresh hands to the oars", true);
        }

        void StartBoats(BoatJob job)
        {
            var pick = PickBoats(job); int n = pick.Length; if (n == 0) return;
            if (Job == BoatJob.None || Job == BoatJob.Hoisting)
            {
                _out = pick; _rowers = new int[n]; for (int i = 0; i < n; i++) _rowers[i] = P.BoatList[pick[i]].Men;
                Job = BoatJob.Lowering; _after = job; _jobT0 = GameTime.missionElapsedTime;
                float hands = Mathf.Clamp(CrewFactor, 0.8f, 1.8f) * 0.4f + 0.6f;
                _lowerSec = P.BoatLowerSec * hands * (job == BoatJob.Kedging ? 0.5f : 1f);
                if (job == BoatJob.Towing) Event($"Hoisting out {(n > 1 ? n + " boats" : "her boat")} to tow her (about {_lowerSec / 60f:0} min)", true);
                if (job == BoatJob.Kedging) Event($"Hoisting out the launch with the kedge (about {_lowerSec / 60f:0} min)", true);
            }
            else _after = job;
        }
        float _lowerSec = 300f;

        float DepthAt(float brg, float distM)
        {
            try
            {
                Vector3 dir = Quaternion.Euler(0f, brg, 0f) * Vector3.forward;
                var g = Unit.getGeoPosition().OffsetByGridVector(dir * (distM * Constants.METER_TO_UNITY));
                return Mathf.Max(0f, -TerrainUtils.GetHeightAt(g) * 67.200066f);
            }
            catch { return 9999f; }
        }
        /// <summary>How far out the kedge can be laid on a bearing: the farthest of 250..50 m where there is bottom it
        /// can bite on (2-60 m of water). 0: nowhere.</summary>
        float KedgeDistance(float brg)
        {
            foreach (float d in new[] { 250f, 200f, 160f, 120f, 90f, 60f, 45f })
            {
                float z = DepthAt(brg, d);
                if (z >= 2f && z <= 60f) return d;
            }
            return 0f;
        }
        /// <summary>Aground: the way off - the bearing where the water deepens fastest close to her and a kedge can still be
        /// laid (usually back the way she came).</summary>
        float DeepestBearing()
        {
            float back = ((Component)Unit).transform.eulerAngles.y + 180f;
            float best = back, bs = -1f;
            for (int i = 0; i < 12; i++)
            {
                float b = i * 30f;
                if (KedgeDistance(b) <= 0f) continue;
                float score = DepthAt(b, 45f) + 0.5f * DepthAt(b, 90f) + (Mathf.Abs(Mathf.DeltaAngle(b, back)) < 50f ? 2f : 0f);
                if (score > bs) { bs = score; best = b; }
            }
            return best;
        }

        // ---------------------------------------------------------------- per tick
        /// <summary>Returns true when the boats move her (kedging): no leeway, no other motion this tick.</summary>
        bool BoatsTick(float dt, double now)
        {
            BoatAi(now);
            bool moving = false;
            switch (Job)
            {
                case BoatJob.Lowering:
                    if (now - _jobT0 >= _lowerSec)
                    {
                        MenAway = 0; for (int i = 0; i < _rowers.Length; i++) MenAway += _rowers[i] = FullCrew(i);
                        Job = _after; _jobT0 = now; _fatigueT0 = now;
                        if (Job == BoatJob.Towing) Event($"The boats have the tow: {_rowers.Length} boat{(_rowers.Length > 1 ? "s" : "")}, {MenAway} men", true);
                        if (Job == BoatJob.Kedging) BeginKedgeCycle();
                    }
                    break;
                case BoatJob.Towing:
                    if (TwsKn > 9f) RecallBoats($"The breeze has come ({TwsKn:0} kn): boats recalled");
                    break;
                case BoatJob.Kedging:
                    moving = KedgeTick(dt, now);
                    break;
                case BoatJob.Hoisting:
                    if (now - _jobT0 >= _lowerSec * 0.8f)
                    {
                        Job = BoatJob.None; MenAway = 0; _rowers = null; _out = new int[0];
                        Event("Boats hoisted in", false);
                    }
                    break;
            }
            try { BoatLooks(now); } catch (Exception e) { Plugin.Log($"{Name}: boats look: {e.Message}"); }
            return moving;
        }

        /// <summary>The pull of the boats' oars (N): their rowers, tiring after half an hour.</summary>
        public float TowPullN(double now)
        {
            if (Job != BoatJob.Towing || _rowers == null) return 0f;
            float pull = 0f;
            for (int i = 0; i < _rowers.Length; i++) if (_rowers[i] > 0) pull += P.BoatList[_out[i]].Motor ? 3000f : 0f;
            float oars = 0f; for (int i = 0; i < _rowers.Length; i++) if (!P.BoatList[_out[i]].Motor) oars += Mathf.Max(0, _rowers[i] - 1);
            float tired = 1f - 0.45f * Mathf.Clamp01((float)(now - _fatigueT0 - 1800.0) / 2700f);
            if (now < _relieveUntil) tired *= 0.5f;
            return pull + oars * 48f * tired;
        }

        /// <summary>The speed the boats can tow her at (kn): their pull against her hull.</summary>
        public float TowKn(double now)
        {
            float t = TowPullN(now); if (t <= 0f) return 0f;
            float k = Mathf.Max(100f, P.HullK);
            return Mathf.Sqrt(t / k) / Phys.KN;
        }

        void BeginKedgeCycle()
        {
            _kedgePhase = 0; _kedgeT = GameTime.missionElapsedTime;
            var tr = ((Component)Unit).transform;
            _kedgeBoat = new GeoPosition(tr.position + Flat(tr.forward) * (0.5f * P.Lwl * Constants.METER_TO_UNITY));
            Vector3 dir = Quaternion.Euler(0f, _kedgeBrg, 0f) * Vector3.forward;
            _kedgeGeo = Unit.getGeoPosition().OffsetByGridVector(dir * (_kedgeDist * Constants.METER_TO_UNITY));
        }

        /// <summary>Kedging: 0 the launch rows the kedge out, 1 the hands heave her up to it, 2 breaking it out.</summary>
        bool KedgeTick(float dt, double now)
        {
            var tr = ((Component)Unit).transform;
            float u = Constants.METER_TO_UNITY;
            if (_kedgePhase == 0)
            {
                Vector3 b = _kedgeBoat.ToUnity(), k = _kedgeGeo.ToUnity(); k.y = b.y;
                Vector3 d = k - b;
                float step = 1.3f * u * dt * (_rowers != null && _rowers.Length > 0 ? Mathf.Clamp01(_rowers[0] / (float)FullCrew(0)) : 0f);
                if (d.magnitude <= step) { _kedgePhase = 1; _kedgeT = now; Plugin.Log($"{Name}: kedge let go, heaving in"); }
                else _kedgeBoat = new GeoPosition(b + d.normalized * step);
                return Aground;                                                // aground she waits; afloat she drifts meanwhile
            }
            // phase 1: heave her up to it at the capstan (about 0.7 kn, slower with few hands)
            Vector3 pos = tr.position, kp = _kedgeGeo.ToUnity(); kp.y = pos.y;
            Vector3 to = kp - pos;
            float hands = Mathf.Clamp(CrewFactor, 0.8f, 2.5f);
            float v = 0.36f / hands * u;
            if (_kedgePhase == 1 && to.magnitude > 40f * u)
            {
                Vector3 mv = to.normalized * (v * dt);
                tr.position = pos + mv;
                float want = Mathf.Atan2(to.x, to.z) * Phys.Deg;
                Vector3 e = tr.eulerAngles; tr.rotation = Quaternion.Euler(e.x, Mathf.MoveTowardsAngle(e.y, want, 0.4f * dt), e.z);
                if (Aground) { _groundGeo = Unit.getGeoPosition(); _groundYaw = tr.eulerAngles.y; RefloatCheck(); }
                return true;
            }
            if (_kedgePhase == 1) { _kedgePhase = 2; _kedgeT = now; }
            if (now - _kedgeT < 60.0) return true;                              // breaking out the kedge
            if (_kedgeAgain && Job == BoatJob.Kedging)
            {
                if (_kedgeOff && !Aground) { _kedgeAgain = false; RecallBoats("Afloat again: boats recalled"); return false; }
                float nd = KedgeDistance(_kedgeBrg);
                if (nd <= 0f) { _kedgeAgain = false; RecallBoats("Too deep to kedge further: boats recalled"); return false; }
                _kedgeDist = nd;
                BeginKedgeCycle();
                return true;
            }
            RecallBoats("Kedging done: boats recalled");
            return false;
        }

        void RefloatCheck()
        {
            float dMid = DepthM(), dBow = 9999f;
            try
            {
                var tr = ((Component)Unit).transform;
                dBow = Mathf.Max(0f, -TerrainUtils.GetHeightAt(Unit.getGeoPosition().OffsetByGridVector(Flat(tr.forward) * (0.42f * P.Lwl * Constants.METER_TO_UNITY))) * 67.200066f);
            }
            catch { }
            if (Mathf.Min(dMid, dBow) >= P.Draft * 1.02f) { Aground = false; Event("She is afloat again!", true); }
        }

        /// <summary>Shot falling about her: the men in the boats are hit.</summary>
        public void BoatsUnderFire(bool grape)
        {
            if (_rowers == null || (Job != BoatJob.Towing && Job != BoatJob.Kedging)) return;
            for (int i = 0; i < _rowers.Length; i++)
            {
                if (_rowers[i] <= 0) continue;
                if (UnityEngine.Random.value > (grape ? 0.45f : 0.15f)) continue;
                int k = Mathf.Min(_rowers[i], UnityEngine.Random.Range(1, grape ? 5 : 3));
                _rowers[i] -= k; MenAway -= k; Casualties = Mathf.Min(Complement, Casualties + k);
                Plugin.Log($"{Name}: boat {i + 1} hit, {k} men down, {_rowers[i]} left");
                if (_rowers[i] < Mathf.Max(2, Mathf.CeilToInt(0.4f * FullCrew(i))))
                {
                    Event($"Boat {i + 1} shot to pieces: the survivors swim back to the ship", true);
                    MenAway -= _rowers[i]; _rowers[i] = 0; _boatsLost.Add(_out[i]);
                }
            }
            bool any = false; foreach (var r in _rowers) if (r > 0) any = true;
            if (!any) { Job = BoatJob.None; MenAway = 0; _rowers = null; _out = new int[0]; _kedgeAgain = false; Event("No boats left in the water", true); }
        }

        // ---------------------------------------------------------------- the AI's own use of the boats
        void BoatAi(double now)
        {
            if (IsPlayer || now < _nextBoatAi) return;
            _nextBoatAi = now + 20.0;
            // the wind is read over the first minute of the mission: the boats are aboard at the start, always
            if (now < 90.0) return;
            float enemy = NearestEnemyM();
            // a calm must last two minutes before she hoists out; a breeze of 5 kn for half a minute brings them back
            if (TwsKn < 3f) { if (_calmSince < 0) _calmSince = now; } else _calmSince = -1;
            if (TwsKn > 5f) { if (_breezeSince < 0) _breezeSince = now; } else _breezeSince = -1;
            bool calm = _calmSince >= 0 && now - _calmSince >= 120.0;
            bool breeze = _breezeSince >= 0 && now - _breezeSince >= 30.0;
            // first: never under fire
            if (enemy < 1500f) { if (Job == BoatJob.Towing || Job == BoatJob.Kedging || Job == BoatJob.Lowering) RecallBoats("Enemy close: boats recalled"); return; }
            if (BoatsReady <= 0 && !HasSweeps) return;
            if (Aground && Job == BoatJob.None && BoatsReady > 0) { if (DepthM() >= 0.85f * P.Draft) Kedge(); else _nextBoatAi = now + 600.0; return; }
            if (Anchored || Aground) return;
            if (P.Galley) return;                            // her captain decides (Galleys)
            if (HasSweeps)
            {   // a small vessel with sweeps rows herself: out sweeps becalmed with an enemy in sight, in again with a breeze
                if (!EngineOn && calm && ReqKn > 0.5f && enemy < 15000f) ToggleEngine();
                else if (EngineOn && (breeze || enemy >= 15000f)) ToggleEngine();
                return;
            }
            if (Job == BoatJob.None && calm && ReqKn > 0.5f && enemy < 15000f) TowWithBoats();   // becalmed with an enemy in sight
            else if ((Job == BoatJob.Towing || (Job == BoatJob.Lowering && _after == BoatJob.Towing)) && (breeze || enemy >= 15000f || ReqKn <= 0.5f))
                RecallBoats(breeze ? $"A breeze ({TwsKn:0} kn): boats recalled" : null);
        }

        float NearestEnemyM()
        {
            float best = float.MaxValue;
            try
            {
                var me = ((Component)Unit).transform.position;
                foreach (var o in Singleton<ObjectsManager>.Instance._listOfAllUnits)
                {
                    if (!(o is Vessel) || o == Unit || o.IsDestroyed || o._taskforce == null || Unit._taskforce == null) continue;
                    if (Unit._taskforce.RelationshipTo(o._taskforce) != RelationsState.Hostile) continue;
                    Vector3 d = ((Component)o).transform.position - me; d.y = 0f;
                    best = Mathf.Min(best, d.magnitude * 67.2f);
                }
            }
            catch { }
            return best;
        }

        public string BoatStatus()
        {
            switch (Job)
            {
                case BoatJob.Lowering: return "hoisting out the boats";
                case BoatJob.Towing: return $"towed by her boats ({TowKn(GameTime.missionElapsedTime):0.0} kn)";
                case BoatJob.Kedging: return _kedgePhase == 0 ? "kedging: the launch is carrying out the kedge" : _kedgePhase == 1 ? "kedging: heaving her up to the kedge" : "kedging: breaking out the kedge";
                case BoatJob.Hoisting: return "hoisting in the boats";
                default: return null;
            }
        }
    }
}
