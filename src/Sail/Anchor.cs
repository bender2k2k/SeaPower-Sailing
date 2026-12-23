using System;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// Ground tackle. With her sails in she still drifts to leeward (Handling.Leeway): only her anchors hold her.
    ///  - Let go: if the bottom is within reach of her cable (a third of its length). She runs out about four times the
    ///    depth and rides to it, lying to leeward of the anchor with her head to the wind, sheering a little. Let go at
    ///    more than a few knots and the cable may part. A second anchor holds more.
    ///  - She drags when wind and sea are more than her anchors can hold: the anchor ploughs to leeward.
    ///  - Weigh: at the capstan, heaving her up to the anchor (minutes, by the cable out and the hands); then she is free.
    ///  - Cut the cable: at once, and the anchor is lost (Aboukir).
    /// Profile keys ([Sail]): Anchors (bowers ready, default 2), CableM (length of a cable, default 200 m),
    /// AnchorHoldKn (true wind an anchor holds in, default 40 kn; less in a heavy sea), WeighSec (fixed part of weighing,
    /// default 90 s, plus 1.5 s per metre of cable out).
    /// Model parts (optional): Anchor_stowed_&lt;n&gt; (the anchor at the cathead, hidden once let go or lost) and
    /// Anchor_cable_&lt;n&gt; (the cable from the hawse into the water, shown while she rides to anchor n).
    /// </summary>
    internal partial class SailShip
    {
        public enum Ground { Aweigh, Riding, Dragging, Weighing }
        public Ground Anch = Ground.Aweigh;
        public int AnchorsDown, AnchorsLost;
        public bool Anchored => AnchorsDown > 0;
        GeoPosition _anchorGeo, _rideGeo;
        float _rideYaw, _scopeM, _depthAtAnchor, _weighSec;
        double _weighStart, _nextHold;
        bool _dragSaid;
        // the spring: a hawser from the quarter to the cable, to cant her and bring her broadside to bear
        public float SpringTarget; float _springNow; double _springReady;
        /// <summary>The ship's officers work the spring themselves to keep the nearest enemy on the beam: always for the
        /// AI, off by default for the player (Ship > Sail menu).</summary>
        bool _auto; public bool AutoSpring { get { if (!_autoInit) { _autoInit = true; _auto = Unit._taskforce != Globals._playerTaskforce; } return _auto; } set { _autoInit = true; _auto = value; } } bool _autoInit; double _nextAuto, _lastAutoSet;
        public bool SpringRigged => _springReady > 0 && GameTime.missionElapsedTime >= _springReady;

        public int AnchorsReady => Mathf.Max(0, P.Anchors - AnchorsLost - AnchorsDown);

        /// <summary>Depth of water under her (m), from the game's terrain.</summary>
        public float DepthM()
        {
            try { return Mathf.Max(0f, -TerrainUtils.GetHeightAt(Unit.getGeoPosition()) * 67.200066f); }
            catch { return 9999f; }
        }

        public void LetGo()
        {
            if (AnchorsReady <= 0) { Event("No anchor ready to let go", true); return; }
            float depth = DepthM();
            float reach = P.CableM / 3f;
            if (depth > reach) { Event($"No bottom for the anchor: {depth:0} m of water, her cable reaches {reach:0} m", true); return; }
            var tr = ((Component)Unit).transform;
            float v = Mathf.Max(0f, Unit._velocityInKnots);
            if (AnchorsDown == 0)
            {
                // too much way on her: the cable takes the strain all at once
                if (v > 5f && UnityEngine.Random.value < Mathf.Clamp01((v - 5f) / 5f))
                {
                    AnchorsLost++; Event($"Let go at {v:0} kn: the cable parted and the anchor is lost", true); return;
                }
                Vector3 hawse = tr.position + Flat(tr.forward) * (0.45f * P.Lwl * Constants.METER_TO_UNITY);
                _anchorGeo = new GeoPosition(hawse);
                _depthAtAnchor = depth;
                _scopeM = Mathf.Clamp(4f * depth, 40f, P.CableM);
                _rideGeo = Unit.getGeoPosition();
                _rideYaw = tr.eulerAngles.y;
                Anch = Ground.Riding; _dragSaid = false;
                AnchorsDown = 1;
                if (!SailsFurled && !EngineOn) ToggleSails();                 // the hands go aloft and furl
                Event($"Let go the anchor in {depth:0} m: riding to {_scopeM:0} m of cable", true);
            }
            else
            {
                AnchorsDown++;
                Event($"Let go a second anchor: she holds better", true);
            }
            RefreshAnchorParts();
        }

        public void Weigh()
        {
            if (!Anchored || Anch == Ground.Weighing) return;
            Anch = Ground.Weighing;
            _weighStart = GameTime.missionElapsedTime;
            float hands = Mathf.Clamp(CrewFactor, 0.8f, 2.5f) * 0.5f + 0.5f;  // fewer or greener hands at the capstan: slower
            _weighSec = (P.WeighSec + 1.5f * _scopeM) * AnchorsDown * hands;
            Event($"Weighing anchor: heaving in {_scopeM:0} m of cable, about {_weighSec / 60f:0} min", true);
        }

        /// <summary>Clap a spring on the cable and cant her this many degrees (+ to starboard, - to port; 0 casts it off).
        /// Rigging it takes a few minutes; once rigged she is hove round at a quarter of a degree a second.</summary>
        public void SetSpring(float deg, bool quiet = false)
        {
            if (!Anchored || Anch == Ground.Weighing) return;
            deg = Mathf.Clamp(deg, -90f, 90f);
            if (Mathf.Abs(deg - SpringTarget) < 1f && (_springReady > 0 || Mathf.Abs(deg) < 1f)) return;
            SpringTarget = deg;
            if (Mathf.Abs(deg) < 1f) { if (!quiet) Event("Cast off the spring: she rides head to wind again", true); return; }
            if (_springReady <= 0)
            {
                float hands = Mathf.Clamp(CrewFactor, 0.8f, 2.5f) * 0.5f + 0.5f;
                _springReady = GameTime.missionElapsedTime + P.SpringSec * hands;
                if (!quiet) Event($"Clapping a spring on the cable: she will cant {Mathf.Abs(deg):0}° to {(deg > 0 ? "starboard" : "port")} in about {P.SpringSec * hands / 60f:0} min", true);
            }
            else if (!quiet) Event($"Heaving on the spring: {Mathf.Abs(deg):0}° to {(deg > 0 ? "starboard" : "port")}", true);
        }

        public void CutCable()
        {
            if (!Anchored) return;
            int n = AnchorsDown;
            AnchorsLost += n; AnchorsDown = 0; Anch = Ground.Aweigh; ResetSpring();
            Event(n > 1 ? $"Cut the cables: {n} anchors lost" : "Cut the cable: the anchor is lost", true);
            RefreshAnchorParts();
        }

        void AutoSpringTick(double now)
        {
            if (!AutoSpring || now < _nextAuto) return;
            _nextAuto = now + 15.0;
            try
            {
                var me = ((Component)Unit).transform.position;
                ObjectBase best = null; float bd = 2600f * Constants.METER_TO_UNITY;
                foreach (var u in Singleton<ObjectsManager>.Instance._listOfAllUnits)
                {
                    if (!(u is Vessel) || u == Unit || u.IsDestroyed || u._taskforce == null || Unit._taskforce == null) continue;
                    if (Unit._taskforce.RelationshipTo(u._taskforce) != RelationsState.Hostile) continue;
                    Vector3 d0 = ((Component)u).transform.position - me; d0.y = 0f;
                    if (d0.magnitude < bd) { bd = d0.magnitude; best = u; }
                }
                if (best == null) return;
                Vector3 d = ((Component)best).transform.position - me; d.y = 0f;
                float brg = Mathf.Atan2(d.x, d.z) * Phys.Deg;
                Vector3 toA = _anchorGeo.ToUnity() - _rideGeo.ToUnity(); toA.y = 0f;
                float natural = toA.magnitude > 1e-4f ? Mathf.Atan2(toA.x, toA.z) * Phys.Deg : Mathf.Atan2(HelmWindFrom.x, HelmWindFrom.z) * Phys.Deg;
                float a = Mathf.DeltaAngle(natural, brg - 90f), b = Mathf.DeltaAngle(natural, brg + 90f);   // enemy on the starboard / port beam
                float want = Mathf.Abs(a) <= Mathf.Abs(b) ? a : b;
                want = Mathf.Clamp(Mathf.Round(want / 15f) * 15f, -90f, 90f);
                if (Mathf.Abs(want - SpringTarget) >= 30f && now - _lastAutoSet > 120.0)
                {
                    _lastAutoSet = now;
                    SetSpring(want);
                }
            }
            catch { }
        }

        void ResetSpring() { SpringTarget = 0f; _springNow = 0f; _springReady = 0; }

        /// <summary>At the start of a mission: lying at anchor where the mission put her (Anchored=True in her section).</summary>
        /// <summary>
        /// The terrain may still be loading when she is first seen (a deep reading where the chart is shoal): she waits up
        /// to 20 s for a bottom her cable reaches. After that the mission's anchor stands anyway, on all her cable
        /// (0.5.7: before, she was left under way and becalmed missions could not start).
        /// </summary>
        public bool AnchoredAtStart(double now)
        {
            float depth = DepthM();
            if (depth > P.CableM / 3f)
            {
                if (now < 20.0) return false;
                Plugin.Log($"{Name}: Anchored=True in {depth:0} m of water (more than her cable reaches): the mission's anchor stands, on all her cable");
                depth = Mathf.Min(depth, P.CableM / 3f);
            }
            var tr = ((Component)Unit).transform;
            Vector3 down = -Flat(HelmWindFrom);
            _depthAtAnchor = depth;
            _scopeM = Mathf.Clamp(4f * depth, 40f, P.CableM);
            float r = Mathf.Sqrt(Mathf.Max(0f, _scopeM * _scopeM - depth * depth)) * 0.85f;
            Vector3 hawse = tr.position + Flat(tr.forward) * (0.45f * P.Lwl * Constants.METER_TO_UNITY);
            // the anchor lies up wind of her, so that she rides where the mission placed her
            _anchorGeo = new GeoPosition(tr.position - down * (r * Constants.METER_TO_UNITY));
            _rideGeo = Unit.getGeoPosition();
            _rideYaw = Mathf.Atan2(HelmWindFrom.x, HelmWindFrom.z) * Phys.Deg;
            Anch = Ground.Riding; AnchorsDown = 1; _dragSaid = false;
            if (!SailsFurled && !EngineOn) { SailsFurled = true; }
            RefreshAnchorParts();
            Plugin.Log($"{Name}: at anchor from the start, {depth:0} m of water, {_scopeM:0} m of cable");
            return true;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.forward; }

        /// <summary>Per tick while at anchor: she lies to leeward of her anchor, head to wind. False when she is free.</summary>
        bool AnchorTick(float dt)
        {
            if (!Anchored) return false;
            var tr = ((Component)Unit).transform;
            double now = GameTime.missionElapsedTime;
            Vector3 down = -Flat(HelmWindFrom);                              // to leeward
            float u = Constants.METER_TO_UNITY;
            float r = Mathf.Sqrt(Mathf.Max(0f, _scopeM * _scopeM - _depthAtAnchor * _depthAtAnchor)) * 0.85f;  // the cable's catenary

            if (Anch == Ground.Weighing)
            {
                float k = Mathf.Clamp01((float)(now - _weighStart) / Mathf.Max(10f, _weighSec));
                r *= 1f - k;                                                  // heaving her up to the anchor
                if (k >= 1f)
                {
                    AnchorsDown = 0; Anch = Ground.Aweigh; ResetSpring();
                    Event("Anchor's aweigh: she is free", true);
                    RefreshAnchorParts();
                    return false;
                }
            }
            else if (now >= _nextHold)
            {
                _nextHold = now + 2.0;
                int ss = 0; try { ss = Singleton<SeaPower.Environment>.Instance.SeaState; } catch { }
                float hold = P.AnchorHoldKn * (AnchorsDown > 1 ? 1.35f : 1f) - Mathf.Max(0, ss - 4) * 4f;
                float wind = TwsKn;
                if (wind > hold)
                {
                    // the anchor ploughs to leeward
                    float ms = Mathf.Min(1.0f, 0.04f * (wind - hold));
                    _anchorGeo = _anchorGeo.OffsetByGridVector(down * (ms * 2f * u));
                    if (Anch != Ground.Dragging) { Anch = Ground.Dragging; }
                    if (!_dragSaid) { _dragSaid = true; Event($"She is dragging her anchor{(AnchorsDown > 1 ? "s" : "")}! (wind {wind:0} kn)", true); }
                }
                else if (Anch == Ground.Dragging && wind < hold - 3f)
                {
                    Anch = Ground.Riding; _dragSaid = false;
                    Event("The anchor has bitten again: she rides to it", true);
                }
            }

            if (Anch == Ground.Riding || Anch == Ground.Dragging) AutoSpringTick(now);

            // where she lies, and how she heads
            Vector3 a = _anchorGeo.ToUnity();
            Vector3 pos = _rideGeo.ToUnity();
            Vector3 aim = a + down * (r * u);
            aim.y = pos.y;
            Vector3 d = aim - pos;
            float maxStep = 1.2f * u * dt;                                    // she moves at most about 2 kn on her cable
            Vector3 step = d * Mathf.Clamp01(dt / 30f);
            if (step.magnitude > maxStep) step = step.normalized * maxStep;
            pos += step;
            _rideGeo = new GeoPosition(pos);

            Vector3 toA = a - pos; toA.y = 0f;
            float wantYaw = toA.magnitude > 2f * u
                ? Mathf.Atan2(toA.x, toA.z) * Phys.Deg
                : Mathf.Atan2(HelmWindFrom.x, HelmWindFrom.z) * Phys.Deg;      // up and down: head to the wind
            wantYaw += 5f * Mathf.Sin((float)(now / 47.0) + (((Component)Unit).GetInstanceID() & 63)) * (Mathf.Abs(_springNow) > 5f ? 0.3f : 1f);   // she sheers about her anchor
            // on a spring: heaving in or veering the spring cants her across the wind
            float sp = _springReady > 0 && now >= _springReady ? SpringTarget : 0f;
            _springNow = Mathf.MoveTowards(_springNow, sp, 0.25f * dt);
            wantYaw += _springNow;
            _rideYaw = Mathf.MoveTowardsAngle(_rideYaw, wantYaw, 0.6f * dt);

            Vector3 p = tr.position; p.x = pos.x; p.z = pos.z; tr.position = p;
            Vector3 e = tr.eulerAngles; tr.rotation = Quaternion.Euler(e.x, _rideYaw, e.z);
            return true;
        }

        /// <summary>The anchors at the catheads and the cables from the hawse.</summary>
        void RefreshAnchorParts()
        {
            try
            {
                if (_anchorParts == null) FindAnchorParts();
                foreach (var (t, n, cable) in _anchorParts)
                {
                    bool show = cable ? n <= AnchorsDown : n > AnchorsDown + AnchorsLost;
                    if (t.gameObject.activeSelf != show) t.gameObject.SetActive(show);
                }
            }
            catch { }
        }

        System.Collections.Generic.List<(Transform, int, bool)> _anchorParts;
        void FindAnchorParts()
        {
            _anchorParts = new System.Collections.Generic.List<(Transform, int, bool)>();
            foreach (var t in ((Component)Unit).GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                int i = n.IndexOf("anchor_stowed_"), j = n.IndexOf("anchor_cable_");
                if (i >= 0 && int.TryParse(Digits(n.Substring(i + 14)), out int a)) _anchorParts.Add((t, a, false));
                else if (j >= 0 && int.TryParse(Digits(n.Substring(j + 13)), out int b)) _anchorParts.Add((t, b, true));
            }
            if (_anchorParts.Count > 0) Plugin.Log($"{Name}: {_anchorParts.Count} anchor parts");
        }
        static string Digits(string s) { int k = 0; while (k < s.Length && char.IsDigit(s[k])) k++; return s.Substring(0, k); }

        public string AnchorStatus()
        {
            switch (Anch)
            {
                case Ground.Riding: return $"at anchor ({AnchorsDown}), {_scopeM:0} m of cable in {_depthAtAnchor:0} m{(Mathf.Abs(SpringTarget) > 1f ? (SpringRigged ? $", on a spring {SpringTarget:+0;-0}°" : ", rigging a spring") : "")}";
                case Ground.Dragging: return "dragging her anchor";
                case Ground.Weighing:
                    float k = Mathf.Clamp01((float)(GameTime.missionElapsedTime - _weighStart) / Mathf.Max(10f, _weighSec));
                    return $"weighing anchor, {k * 100f:0}%";
                default: return null;
            }
        }
    }
}
