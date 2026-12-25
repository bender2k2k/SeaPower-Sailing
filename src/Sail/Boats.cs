using System;
using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// The ship's boats. Hoisted out (BoatLowerSec, a few minutes, by her hands), manned by BoatOars rowers each and a
    /// coxswain (men away from the guns and the rigging: Hands), and hoisted in again. They are drawn by the plugin
    /// (procedural boats with rowers and oars, and their tow lines), so any ship has them.
    ///  - Tow: in a calm (true wind under 7 kn) the boats tow her ahead, at what their oars can pull against her hull:
    ///    a frigate about 2 kn, a first rate 1-1.5. The rowers tire after half an hour; relieve them to recover.
    ///    A breeze springing up (over 9 kn) sends them back aboard.
    ///  - Kedge: the launch carries the kedge anchor out ahead (or toward the deep water when she is aground), lets it go,
    ///    and the hands heave her up to it at the capstan; again and again while the order stands. It also warps her out
    ///    of a harbour against the wind, and kedges her off a shoal if she is not hard aground.
    ///  - Under fire: shot striking near the ship kills rowers; a boat with too few oars left pulls back to the ship.
    ///  - The AI hoists them out by itself in a calm when no enemy is near (to close or to escape), and kedges off when
    ///    aground; it never sends its boats out under fire.
    /// Profile keys ([Sail]): Boats (default 2/3/4 by size), BoatOars (12), BoatLowerSec (300), BoatLenM (8-9.5).
    /// </summary>
    internal partial class SailShip
    {
        public enum BoatJob { None, Lowering, Towing, Kedging, Hoisting }
        public BoatJob Job = BoatJob.None;
        BoatJob _after;                                  // what the boats do once they are in the water
        public int MenAway;
        int[] _rowers;                                   // men at the oars in each boat (0: aboard)
        double _jobT0, _fatigueT0, _relieveUntil, _nextBoatAi, _calmSince = -1, _breezeSince = -1;
        float _kedgeDist = 250f;
        public int BoatsReady => P.Boats;
        BoatsLook _look;

        // kedging
        GeoPosition _kedgeGeo, _kedgeBoat; float _kedgeBrg; int _kedgePhase; double _kedgeT; bool _kedgeOff, _kedgeAgain;

        public bool BoatsBusy => Job != BoatJob.None;

        int CrewPerBoat => Mathf.Max(4, P.BoatOars) + 2;

        // ---------------------------------------------------------------- orders
        public void TowWithBoats()
        {
            if (HasSweeps) { Event("She has her own sweeps: out sweeps instead of towing with the boat", true); return; }
            if (TwsKn > 7f) { Event($"Too much wind for the boats to tow her ({TwsKn:0} kn): she can sail", true); return; }
            if (Anchored || Aground) { Event("She cannot be towed at anchor or aground", true); return; }
            StartBoats(BoatJob.Towing, P.Boats);
        }

        public void Kedge(float? bearing = null)
        {
            if (Anchored) { Event("Weigh anchor first", true); return; }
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
            StartBoats(BoatJob.Kedging, 1);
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

        void StartBoats(BoatJob job, int n)
        {
            n = Mathf.Clamp(n, 1, Mathf.Max(1, P.Boats));
            if (Job == BoatJob.None || Job == BoatJob.Hoisting)
            {
                _rowers = new int[n];
                Job = BoatJob.Lowering; _after = job; _jobT0 = GameTime.missionElapsedTime;
                float hands = Mathf.Clamp(CrewFactor, 0.8f, 1.8f) * 0.4f + 0.6f;
                _lowerSec = P.BoatLowerSec * hands * (job == BoatJob.Kedging ? 0.5f : 1f);
                if (job == BoatJob.Towing) Event($"Hoisting out {n} boat{(n > 1 ? "s" : "")} to tow her (about {_lowerSec / 60f:0} min)", true);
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
                        for (int i = 0; i < _rowers.Length; i++) _rowers[i] = CrewPerBoat;
                        MenAway = CrewPerBoat * _rowers.Length;
                        Job = _after; _jobT0 = now; _fatigueT0 = now;
                        if (Job == BoatJob.Towing) Event($"The boats have the tow: {_rowers.Length} boats, {MenAway} men", true);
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
                        Job = BoatJob.None; MenAway = 0; _rowers = null;
                        Event("Boats hoisted in", false);
                    }
                    break;
            }
            try { if (Job != BoatJob.None) { _look ??= new BoatsLook(this); _look.Update(now); } else if (_look != null) { _look.Destroy(); _look = null; } } catch (Exception e) { Plugin.Log($"{Name}: boats look: {e.Message}"); _look = null; }
            return moving;
        }

        /// <summary>The pull of the boats' oars (N): their rowers, tiring after half an hour.</summary>
        public float TowPullN(double now)
        {
            if (Job != BoatJob.Towing || _rowers == null) return 0f;
            int oars = 0; foreach (var r in _rowers) oars += Mathf.Max(0, r - 2);
            float tired = 1f - 0.45f * Mathf.Clamp01((float)(now - _fatigueT0 - 1800.0) / 2700f);
            if (now < _relieveUntil) tired *= 0.5f;
            return oars * 48f * tired;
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
                float step = 1.3f * u * dt * (_rowers != null && _rowers.Length > 0 ? Mathf.Clamp01(_rowers[0] / (float)CrewPerBoat) : 0f);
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
                if (_rowers[i] < 6)
                {
                    Event($"Boat {i + 1} shot to pieces: the survivors pull back to the ship", true);
                    MenAway -= _rowers[i]; _rowers[i] = 0;
                }
            }
            bool any = false; foreach (var r in _rowers) if (r > 0) any = true;
            if (!any) { Job = BoatJob.None; MenAway = 0; _rowers = null; Event("No boats left in the water", true); }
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
            if (Aground && Job == BoatJob.None) { if (DepthM() >= 0.85f * P.Draft) Kedge(); else _nextBoatAi = now + 600.0; return; }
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

        public void DestroyBoats() { try { _look?.Destroy(); } catch { } _look = null; }

        // ---------------------------------------------------------------- what is seen
        /// <summary>Procedural boats: a clinker-built pulling boat (white sides, black sheer strake, bare wood inside),
        /// thwarts, rowers in blue jackets and white trousers, oars swinging, and the tow lines or the kedge warp.</summary>
        sealed class BoatsLook
        {
            readonly SailShip S;
            readonly List<GameObject> _boats = new List<GameObject>();
            readonly List<List<Transform>> _oars = new List<List<Transform>>();
            readonly List<LineRenderer> _lines = new List<LineRenderer>();
            static Material _mat, _rope;
            static Mesh _hull, _man, _oar;
            const float U = 1f / 67.2f;

            public BoatsLook(SailShip s) { S = s; }

            static Material MakeMat(SailShip s, Texture2D tex)
            {
                Material src = null;
                foreach (var r in ((Component)s.Unit).GetComponentsInChildren<MeshRenderer>(true))
                    if (r.sharedMaterial != null && r.sharedMaterial.HasProperty("_MainTex")) { src = r.sharedMaterial; break; }
                var m = src != null ? new Material(src) : new Material(Shader.Find("Standard"));
                m.mainTexture = tex;
                if (m.HasProperty("_SpecTex")) m.SetTexture("_SpecTex", null);
                return m;
            }

            // a 4x4 palette: cell centres
            static readonly Color[] Pal = {
                new Color(0.86f,0.85f,0.80f), new Color(0.08f,0.08f,0.08f), new Color(0.55f,0.38f,0.22f), new Color(0.72f,0.60f,0.40f),
                new Color(0.12f,0.16f,0.32f), new Color(0.90f,0.90f,0.86f), new Color(0.85f,0.66f,0.52f), new Color(0.40f,0.33f,0.25f) };
            static Vector2 Cell(int i) => new Vector2(((i % 4) + 0.5f) / 4f, ((i / 4) + 0.5f) / 4f);
            static Texture2D Palette()
            {
                var t = new Texture2D(16, 16, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) { int i = (y / 4) * 4 + x / 4; t.SetPixel(x, y, i < Pal.Length ? Pal[i] : Color.gray); }
                t.Apply(); return t;
            }

            static void Quad(List<Vector3> v, List<int> tri, List<Vector2> uv, Vector3 a, Vector3 b, Vector3 c, Vector3 d, int cell, bool both = true)
            {
                int n = v.Count; v.Add(a); v.Add(b); v.Add(c); v.Add(d); var w = Cell(cell); for (int k = 0; k < 4; k++) uv.Add(w);
                tri.AddRange(new[] { n, n + 1, n + 2, n, n + 2, n + 3 });
                if (both) tri.AddRange(new[] { n, n + 2, n + 1, n, n + 3, n + 2 });
            }
            static void Box(List<Vector3> v, List<int> tri, List<Vector2> uv, Vector3 c, Vector3 h, int cell)
            {
                Vector3 p(float x, float y, float z) => c + new Vector3(x * h.x, y * h.y, z * h.z);
                Quad(v, tri, uv, p(-1, -1, -1), p(1, -1, -1), p(1, 1, -1), p(-1, 1, -1), cell, false);
                Quad(v, tri, uv, p(1, -1, 1), p(-1, -1, 1), p(-1, 1, 1), p(1, 1, 1), cell, false);
                Quad(v, tri, uv, p(-1, -1, 1), p(-1, -1, -1), p(-1, 1, -1), p(-1, 1, 1), cell, false);
                Quad(v, tri, uv, p(1, -1, -1), p(1, -1, 1), p(1, 1, 1), p(1, 1, -1), cell, false);
                Quad(v, tri, uv, p(-1, 1, -1), p(1, 1, -1), p(1, 1, 1), p(-1, 1, 1), cell, false);
                Quad(v, tri, uv, p(-1, -1, 1), p(1, -1, 1), p(1, -1, -1), p(-1, -1, -1), cell, false);
            }
            static Mesh Build(List<Vector3> v, List<int> tri, List<Vector2> uv)
            {
                var m = new Mesh(); m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds(); return m;
            }

            /// <summary>The hull of a pulling boat, metres: x athwart, y up, z forward; sheer and a fine bow and stern.</summary>
            static Mesh HullMesh(float L)
            {
                var v = new List<Vector3>(); var tri = new List<int>(); var uv = new List<Vector2>();
                float B = 0.24f * L, D = 0.085f * L;
                int N = 12;
                Vector3 Sec(int i, float side, float level)
                {
                    float t = i / (float)N, z = (t - 0.5f) * L;
                    float w = Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp(t * 0.96f + 0.02f, 0f, 1f)), 0.55f) * B * 0.5f;
                    float sheer = 0.25f * D * (Mathf.Pow(2f * t - 1f, 2f));
                    float y = level >= 1f ? D + sheer : level <= 0f ? -0.25f * D : (D + sheer) * level - 0.25f * D * (1 - level);
                    float ww = w * (level <= 0f ? 0.25f : level < 0.6f ? 0.85f : 1f);
                    return new Vector3(side * ww, y, z);
                }
                for (int i = 0; i < N; i++)
                    foreach (var s in new[] { -1f, 1f })
                    {
                        // bottom -> bilge -> topside (white) and the sheer strake (black)
                        Quad(v, tri, uv, Sec(i, s, 0f), Sec(i + 1, s, 0f), Sec(i + 1, s, 0.5f), Sec(i, s, 0.5f), 0);
                        Quad(v, tri, uv, Sec(i, s, 0.5f), Sec(i + 1, s, 0.5f), Sec(i + 1, s, 0.88f), Sec(i, s, 0.88f), 0);
                        Quad(v, tri, uv, Sec(i, s, 0.88f), Sec(i + 1, s, 0.88f), Sec(i + 1, s, 1f), Sec(i, s, 1f), 1);
                    }
                // keel and bottom boards (wood), thwarts
                for (int i = 0; i < N; i++) Quad(v, tri, uv, Sec(i, -1f, 0f), Sec(i + 1, -1f, 0f), Sec(i + 1, 1f, 0f), Sec(i, 1f, 0f), 2);
                int th = 5;
                for (int k = 0; k < th; k++)
                {
                    float z = (-0.3f + 0.6f * k / (th - 1)) * L;
                    Box(v, tri, uv, new Vector3(0, 0.55f * D, z), new Vector3(B * 0.46f, 0.02f * L * 0.5f, 0.035f * L * 0.5f), 7);
                }
                return Build(v, tri, uv);
            }

            /// <summary>A rower seated on a thwart: white trousers, blue jacket, flesh head and hands.</summary>
            static Mesh ManMesh()
            {
                var v = new List<Vector3>(); var tri = new List<int>(); var uv = new List<Vector2>();
                Box(v, tri, uv, new Vector3(0, 0.10f, 0.12f), new Vector3(0.17f, 0.10f, 0.22f), 5);     // thighs
                Box(v, tri, uv, new Vector3(0, 0.42f, -0.02f), new Vector3(0.19f, 0.26f, 0.12f), 4);    // jacket
                Box(v, tri, uv, new Vector3(0, 0.78f, 0.0f), new Vector3(0.10f, 0.11f, 0.10f), 6);      // head
                Box(v, tri, uv, new Vector3(0, 0.90f, 0.0f), new Vector3(0.11f, 0.025f, 0.11f), 1);     // hat
                return Build(v, tri, uv);
            }
            static Mesh OarMesh(float len)
            {
                var v = new List<Vector3>(); var tri = new List<int>(); var uv = new List<Vector2>();
                Box(v, tri, uv, new Vector3(len * 0.30f, 0, 0), new Vector3(len * 0.46f, 0.022f, 0.022f), 3);  // loom, from the handle inboard to the blade
                Box(v, tri, uv, new Vector3(-len * 0.14f, 0, 0), new Vector3(len * 0.05f, 0.03f, 0.03f), 3);   // handle
                Box(v, tri, uv, new Vector3(len * 0.85f, 0, 0), new Vector3(len * 0.13f, 0.075f, 0.010f), 3);  // blade, edge-on to the hull, square to the water
                return Build(v, tri, uv);
            }

            GameObject NewObj(string name, Mesh mesh, Material mat, Transform parent)
            {
                var go = new GameObject(name);
                if (parent != null) go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
                go.layer = ((Component)S.Unit).gameObject.layer;
                return go;
            }

            void Ensure(int n)
            {
                if (_mat == null) { _mat = MakeMat(S, Palette()); var rt = new Texture2D(2, 2); for (int i = 0; i < 4; i++) rt.SetPixel(i % 2, i / 2, new Color(0.30f, 0.25f, 0.17f)); rt.Apply(); _rope = MakeMat(S, rt); }
                float L = S.P.BoatLenM;
                _hull ??= HullMesh(9.5f); _man ??= ManMesh(); _oar ??= OarMesh(4.6f);
                while (_boats.Count < n)
                {
                    int idx = _boats.Count;
                    var root = new GameObject($"SailBoat_{S.Name}_{idx}");
                    root.layer = ((Component)S.Unit).gameObject.layer;
                    var scl = new GameObject("scale"); scl.transform.SetParent(root.transform, false);
                    scl.transform.localScale = Vector3.one * (U * L / 9.5f);
                    NewObj("hull", _hull, _mat, scl.transform);
                    var oars = new List<Transform>();
                    int pairs = Mathf.Clamp(S.P.BoatOars / 2, 2, 7);
                    for (int k = 0; k < pairs; k++)
                    {
                        float z = (-0.28f + 0.56f * k / Mathf.Max(1, pairs - 1)) * 9.5f;
                        foreach (var sd in new[] { -1f, 1f })
                        {
                            var man = NewObj("man", _man, _mat, scl.transform);
                            man.transform.localPosition = new Vector3(sd * 0.45f, 0.45f, z - 0.15f);
                            var pivot = new GameObject("oar"); pivot.transform.SetParent(scl.transform, false);
                            pivot.transform.localPosition = new Vector3(sd * 1.1f, 0.95f, z + 0.25f);
                            var oar = NewObj("blade", _oar, _mat, pivot.transform);
                            oar.transform.localRotation = Quaternion.Euler(0f, sd > 0 ? 0f : 180f, 0f);
                            oars.Add(pivot.transform);
                        }
                    }
                    var cox = NewObj("cox", _man, _mat, scl.transform); cox.transform.localPosition = new Vector3(0, 0.45f, -0.40f * 9.5f);
                    var lr = root.AddComponent<LineRenderer>();
                    lr.sharedMaterial = _rope; lr.positionCount = 8; lr.widthMultiplier = 0.08f * U; lr.useWorldSpace = true;
                    _boats.Add(root); _oars.Add(oars); _lines.Add(lr);
                }
            }

            public void Update(double now)
            {
                var job = S.Job;
                int n = S._rowers?.Length ?? 0;
                Ensure(Mathf.Max(1, n));
                var tr = ((Component)S.Unit).transform;
                Vector3 fwd = Flat(tr.forward), right = Vector3.Cross(Vector3.up, fwd);
                float lwl = S.P.Lwl, u = U;
                Vector3 bow = tr.position + fwd * (0.55f * lwl * u) + Vector3.up * (2.5f * u);
                Vector3 sea = tr.position; sea.y = tr.position.y;
                for (int i = 0; i < _boats.Count; i++)
                {
                    bool show = i < n && S._rowers != null && S._rowers[i] > 0 && job != BoatJob.Lowering && job != BoatJob.Hoisting;
                    // lowering / hoisting: the boats lie alongside
                    if (i < n && (job == BoatJob.Lowering || job == BoatJob.Hoisting)) show = true;
                    var b = _boats[i];
                    if (b.activeSelf != show) b.SetActive(show);
                    if (!show) continue;
                    Vector3 p; float yaw = tr.eulerAngles.y; bool rowing = true; Vector3 lineEnd = bow;
                    if (job == BoatJob.Lowering || job == BoatJob.Hoisting)
                    {
                        float side = (i % 2 == 0) ? 1f : -1f;
                        p = tr.position + right * (side * (0.5f * S.P.Beam + 2.0f) * u) + fwd * ((0.1f - 0.12f * (i / 2)) * lwl * u);
                        rowing = false; lineEnd = Vector3.zero;
                    }
                    else if (job == BoatJob.Kedging)
                    {
                        if (S._kedgePhase == 0) { p = S._kedgeBoat.ToUnity(); Vector3 k = S._kedgeGeo.ToUnity() - p; k.y = 0; yaw = k.sqrMagnitude > 1e-9f ? Mathf.Atan2(k.x, k.z) * Phys.Deg : yaw; }
                        else { p = tr.position + right * ((0.5f * S.P.Beam + 2f) * u) + fwd * (0.3f * lwl * u); rowing = false; }
                    }
                    else
                    {
                        // towing: in two columns ahead of her bow
                        int col = i % 2, row = i / 2;
                        float side = n == 1 ? 0f : (col == 0 ? -1f : 1f);
                        p = tr.position + fwd * ((0.5f * lwl + 30f + 14f * row) * u) + right * (side * 6f * u);
                    }
                    p.y = sea.y + Mathf.Sin((float)now * 0.9f + i) * 0.15f * u;
                    b.transform.position = p;
                    b.transform.rotation = Quaternion.Euler(Mathf.Sin((float)now * 0.7f + i) * 2f, yaw, Mathf.Sin((float)now * 0.6f + 2 * i) * 3f);
                    float stroke = rowing ? (float)(now * 2.0 * Math.PI / 2.6) : 0f;
                    foreach (var o in _oars[i])
                    {
                        float sd = o.localPosition.x > 0 ? 1f : -1f;
                        float sweep = rowing ? 28f * Mathf.Sin(stroke) : -70f;
                        float dip = rowing ? -9f * Mathf.Cos(stroke) - 5f : 0f;      // the drive (blade going aft, cos > 0) in the water, the recovery above it
                        o.localRotation = Quaternion.Euler(0f, sd * sweep, sd * dip);
                    }
                    // the line: a sagging tow line to her bow, or the kedge warp
                    var lr = _lines[i];
                    Vector3 a, c;
                    if (job == BoatJob.Towing) { a = bow; c = p - Flat(b.transform.forward) * (4.5f * u * S.P.BoatLenM / 9.5f); }
                    else if (job == BoatJob.Kedging && i == 0) { a = bow; c = S._kedgePhase == 0 ? p : S._kedgeGeo.ToUnity(); c.y = sea.y; }
                    else { lr.enabled = false; continue; }
                    lr.enabled = true;
                    float sag = Mathf.Min(3f, 0.04f * (c - a).magnitude / u) * u;
                    for (int k = 0; k < lr.positionCount; k++)
                    {
                        float t = k / (float)(lr.positionCount - 1);
                        Vector3 q = Vector3.Lerp(a, c, t); q.y -= sag * 4f * t * (1 - t);
                        lr.SetPosition(k, q);
                    }
                }
            }

            public void Destroy()
            {
                foreach (var b in _boats) if (b != null) UnityEngine.Object.Destroy(b);
                _boats.Clear(); _oars.Clear(); _lines.Clear();
            }
        }
    }
}
