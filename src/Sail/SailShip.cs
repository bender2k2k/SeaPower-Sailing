using System;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;
using UnityEngine;

namespace Sail
{
    internal enum Manoeuvre { None, Tacking, Wearing, InIrons }

    /// <summary>A ship under the Sail plugin: wind, sail handling, damage, heel, speed limit, steering and looks.</summary>
    internal partial class SailShip
    {
        public ObjectBase Unit; public Vessel Vessel; public Profile P; public string Name;
        public bool EngineOn;
        public bool SailsFurled;                       // all canvas in by order (under engine alone)
        public bool Capsized;
        /// <summary>0.5.12, galleys: the speed her rowers can give her now (crew, fatigue, broken oars), kept up to date by the Galleys plugin.</summary>
        public float OarKn = -1f;
        /// <summary>0.5.12, galleys: the masts are down, or on their way up or down: no canvas, and the Galleys plugin poses the rig.</summary>
        public bool RigDown;
        public bool IsGalley => P.Galley;
        /// <summary>0.5.12, galleys: the masts are up, with yards and sails in their places as the model has them: from here on the rig is worked here.</summary>
        public void RigUp()
        {
            for (int i = 0; i < _yards.Count; i++) if (_yards[i].Item1 != null) _yards[i] = (_yards[i].Item1, _yards[i].Item1.localRotation);
            foreach (var p in _parts) if (p.T != null) { p.Rest = p.T.localRotation; p.Scale = p.T.localScale; }
            RigDown = false;
        }
        public bool MastLost(string mast) => _lostMasts.Contains(mast);
        float _baseMaxKn, _baseBackKn;
        // wind seen this frame
        public float TwsKn, BaseKn, Twa, AwaDeg, AwsKn; public int WindSide;
        public string ShadowBy; float _shadow = 1f; double _nextShadow; string _shadowSaid;
        /// <summary>Share of her canvas set (0..1).</summary>
        public float SetShare() { float a = 0f, t = 0f; foreach (var g in P.Groups) { float e = g.EffArea; t += g.Area; a += e * g.State; } return t > 0f ? a / t : 0f; }
        /// <summary>Height of her tallest mast above the waterline (m).</summary>
        public float TopM() { float h = 0f; foreach (var kv in P.MastPos) h = Mathf.Max(h, kv.Value.y); return h > 0f ? h : 40f; }   // WindSide: +1 wind on starboard, -1 on port
        public Vector3 WindFrom;
        // the wind as the officer of the watch sees it: the shifts averaged over a couple of minutes. Course and canvas
        // follow this one; the puffs and quick shifts only heel her and change her speed.
        public Vector3 HelmWindFrom; public float HelmTwa; float _helmShift; bool _helmInit;
        double _nextWeather;
        readonly Dictionary<SailGroup, double> _wantSince = new Dictionary<SailGroup, double>();
        float _lastReq = -1f; double _orderAt = -100.0;
        // sail handling
        double _nextDecision, _nextStrike, _nextEq;
        public float ReqKn, CapKn;
        float _vMom;                                   // m/s: her way through the water while tacking (momentum)
        float _vCoast = -1f;                           // m/s: her way while slowing down under sail (0.5.6), -1 = not coasting
        public bool BearingAway;
        // heel (model) and its application
        public float Phi, DPhi, Flood;                 // rad, magnitude to leeward
        Transform _vis; Quaternion _visRest; float _visHeel; double _nextLog;
        // steering
        /// <summary>Set by Broadside for a ship following the leader's wake: the board is the wake's, no tacks of her own.</summary>
        public bool LineHold;
        public Manoeuvre Man = Manoeuvre.None; float _manTargetYaw, _manTargetRel; int _manDir; double _manStart; int _beatSide; double _legStart;
        bool _wearPassed;                              // wearing: her stern has gone through the wind
        double _commitUntil;                           // after a manoeuvre: no new one for a while unless the order is plainly on the other board
        bool _manualMan; float _holdOrder = float.NaN, _holdRel;   // Tack now / Wear now: keep the new board until a new order
        double _failedTackAt = -1e9; float _failedOrder = float.NaN; bool _noWayTold;
        // sailing assists (null: the default of the config for her side)
        public bool? BeatOverride, ManOverride;
        public bool IsPlayer => Unit != null && Unit._taskforce == Globals._playerTaskforce;
        public bool BeatAssist => BeatOverride ?? (IsPlayer ? Plugin.PlayerBeatAssist.Value : Plugin.AiSailAssist.Value);
        public bool ManAssist => ManOverride ?? (IsPlayer ? Plugin.PlayerTackWearAssist.Value : Plugin.AiSailAssist.Value);
        public string LastEvent = "";
        // looks
        // one entry per model part: "<prefix>_set[_<mast>[_n]]" / "<prefix>_furled[_<mast>[_n]]"
        class Part { public SailGroup G; public Transform T; public bool Set; public string Mast; public int Side; public Vector3 Scale; public Quaternion Rest; public bool Swing; }
        readonly List<Part> _parts = new List<Part>();
        readonly List<(Transform t, Quaternion rest)> _yards = new List<(Transform, Quaternion)>();
        readonly List<(Transform t, string mast, int n)> _yardMast = new List<(Transform, string, int)>();
        readonly List<(Transform t, string mast, bool wreck)> _mastParts = new List<(Transform, string, bool)>();
        readonly List<(Transform t, Quaternion rest)> _booms = new List<(Transform, Quaternion)>();
        bool _sailsInit;
        readonly HashSet<string> _lostMasts = new HashSet<string>();

        /// <summary>0.5.11: set by Broadside for a lit fireship - no crew penalties (she runs on her own), and all sail (flank) whatever the fighting state.</summary>
        public bool CrewExempt, ForceFlank;

        public float CrewFactor
        {
            get
            {
                if (CrewExempt) return 1f;
                var k = Unit?._crew != null ? Unit._crew.OverallSkill : ObjectBase.CrewSkill.Trained;
                float f;
                switch (k)
                {
                    case ObjectBase.CrewSkill.Green: f = 1.8f; break;
                    case ObjectBase.CrewSkill.Trained: f = 1.0f; break;
                    case ObjectBase.CrewSkill.Seasoned: f = 0.85f; break;
                    case ObjectBase.CrewSkill.Veterans: f = 0.7f; break;
                    default: f = 0.6f; break;
                }
                return f * (1f + 1.5f * HullHarm()) / Mathf.Pow(Mathf.Max(0.2f, Hands), 0.8f);   // damage and casualties slow the sail handling
            }
        }

        public static SailShip TryCreate(ObjectBase u)
        {
            if (!(u is Vessel v)) return null;
            var p = ProfileLoader.Load(u); if (p == null) return null;
            string uid = u.getUIDAndName() ?? p.Name;
            var s = new SailShip { Unit = u, Vessel = v, P = p, Name = uid };
            s._baseMaxKn = v.VP._maxForwardVelocityInKnots; s._baseBackKn = v.VP._maxBackwardVelocityInKnots;
            s.EngineOn = p.EngineDefaultOn;
            if (p.EngineMaxKn <= 0f) p.EngineMaxKn = s._baseMaxKn;
            if (p.Galley) { s.OarKn = p.EngineMaxKn; s.SailsFurled = s.EngineOn; s.RigDown = true; }      // met under oars: her canvas is in
            s.FindLooks();
            Paint.Ship(s.Unit);
            var vp = u._obp._visibleObjectsParent != null ? u._obp._visibleObjectsParent.transform : (u._obp._lod0Parent != null ? u._obp._lod0Parent.transform : null);
            if (vp != null && vp != ((Component)u).transform) { s._vis = vp; s._visRest = vp.localRotation; }
            s._legStart = GameTime.missionElapsedTime;
            // a sailing ship cannot turn on a sixpence: a waypoint passed within her turning circle counts as reached,
            // otherwise she misses it by a little and comes round to chase it
            try
            {
                float tolM = Mathf.Clamp(0.6f * p.TurningCircle * Mathf.Max(15f, p.Lwl), 120f, 450f);
                float tol = tolM * 0.0148809375f;
                if (u._obp != null && u._obp._waypointTolerance < tol) u._obp._waypointTolerance = tol;
            }
            catch { }
            return s;
        }

        SailShip() { }

        System.Random Rnd => _rndLazy ??= new System.Random(Hash(Name) ^ 0x5A17);
        System.Random _rndLazy;
        Gusts Wind => _gustsLazy ??= MakeGusts();
        Gusts _gustsLazy;
        static int Hash(string s) { unchecked { int h = 17; foreach (char c in s) h = h * 31 + c; return h; } }
        Gusts MakeGusts()
        {
            var g = new Gusts(Hash(Name));
            g.OnWhiteSquall += () => Event("White squall!", true);
            return g;
        }
        public void ForceWhiteSquall() => Wind.ForceWhiteSquall();

        public List<string> MastNames()
        {
            var r = new List<string>();
            foreach (var g in P.Groups) foreach (var m in g.Masts.Keys) if (!r.Contains(m) && !g.Lost.Contains(m)) r.Add(m);
            return r;
        }

        void FindLooks()
        {
            var root = ((Component)Unit).transform;
            var all = root.GetComponentsInChildren<Transform>(true);
            var taken = new HashSet<Transform>();
            bool Inside(Transform t) { for (var p = t.parent; p != null; p = p.parent) if (taken.Contains(p)) return true; return false; }
            // position of "key" in name n, at the start or right after '_'
            int At(string n, string key) { int i = n.IndexOf(key, StringComparison.Ordinal); while (i > 0 && n[i - 1] != '_') i = n.IndexOf(key, i + 1, StringComparison.Ordinal); return i; }
            foreach (var t in all)
            {
                if (Inside(t)) continue;
                string n = t.name.ToLowerInvariant();
                if (TakeCrew(t, n, At)) { taken.Add(t); continue; }
                if (TakeBoat(t, n, At)) { taken.Add(t); continue; }
                bool hit = false;
                foreach (var g in P.Groups)
                {
                    string pre = g.ObjectPrefix.ToLowerInvariant();
                    foreach (var (tag, isSet) in new[] { ("_set", true), ("_furled", false) })
                    {
                        string head = pre + tag; int i = At(n, head);
                        if (i < 0) continue;
                        int e = i + head.Length;
                        if (e < n.Length && n[e] != '_') continue;
                        string mast = e < n.Length ? n.Substring(e + 1) : "";
                        int us = mast.IndexOf('_'); if (us >= 0) mast = mast.Substring(0, us);
                        int side = n.Contains("_port") ? -1 : n.Contains("_stbd") ? 1 : 0;
                        _parts.Add(new Part { G = g, T = t, Set = isSet, Mast = mast, Side = side, Scale = t.localScale, Rest = t.localRotation, Swing = n.Contains("_swing") });
                        hit = true; break;
                    }
                    if (hit) break;
                }
                if (!hit && At(n, "yard_") >= 0)
                {
                    _yards.Add((t, t.localRotation)); hit = true;
                    // yard_<mast>_<n>: the upper yards go with the mast when it is carried away
                    string rest = n.Substring(At(n, "yard_") + 5); var bits = rest.Split('_');
                    if (bits.Length >= 2 && int.TryParse(bits[1], out int yn)) _yardMast.Add((t, bits[0], yn));
                }
                foreach (var (key, wreck) in new[] { ("masttop_", false), ("rigtop_", false), ("wreck_", true) })
                {
                    if (hit) break;
                    int i = At(n, key); if (i < 0) continue;
                    string mast = n.Substring(i + key.Length); int us = mast.IndexOf('_'); if (us >= 0) mast = mast.Substring(0, us);
                    _mastParts.Add((t, mast, wreck)); hit = true;
                }
                if (!hit && P.Galley && n.EndsWith("_mast"))
                {   // ..._<mast>_mast: a pole mast, carried away whole
                    string mast = n.Substring(0, n.Length - 5); mast = mast.Substring(mast.LastIndexOf('_') + 1);
                    _mastParts.Add((t, mast, false)); hit = true;
                }
                if (!hit && At(n, "boom_") >= 0) { _booms.Add((t, t.localRotation)); hit = true; }
                if (hit) taken.Add(t);
            }
            Plugin.Log($"{Name}: model parts {_parts.Count} sails, {_yards.Count} yards, {_booms.Count} booms, {_mastParts.Count} mast parts, crew {_crewAloft.Count} aloft / {_crewYards.Count} yards / {_crewDeck.Count} deck{(_wheel != null ? ", wheel" : "")}");
            FindFlags(all);
            CheckBoats();
            RefreshAnchorParts();
            if (_parts.Count == 0)
            {
                var names = new List<string>(); foreach (var t in all) { string n = t.name.ToLowerInvariant(); if (n.Contains("sail") || n.Contains("yard")) names.Add(t.name); if (names.Count >= 12) break; }
                if (names.Count > 0) Plugin.Log($"{Name}: objects that look like rig parts: {string.Join(", ", names)}");
            }
        }

        // ---------------------------------------------------------------- per frame (game time)
        public void Tick(float dt)
        {
            if (Capsized) return;
            var tr = ((Component)Unit).transform;
            ReadWind(tr);
            double now = GameTime.missionElapsedTime;
            if (now >= _nextDecision) { _nextDecision = now + 2.0; Decide(now); }
            Handle(dt);
            if (Man == Manoeuvre.Tacking) { Carry(dt); TackSwing(dt); } else _lastYaw = float.NaN;
            Coast(dt);
            PayOff(dt);
            Damage(dt, now);
            BattleTick(dt, now);
            Roll(dt);
            GroundCheck(now);
            if (!_startChecked && now > 1.0) { if (!MissionAnchors.StartsAnchored(Unit) || AnchoredAtStart(now)) _startChecked = true; }
            bool kedged = BoatsTick(dt, now);
            TowAi(now); TowTick(dt, now);
            bool held = GroundTick(dt, now) || AnchorTick(dt) || (TowedBy != null && TowedBy.Towing == Unit);   // in tow: the tug moves her
            if (!held && !kedged) Leeway(dt);
            VisualHeel(dt);
            if (now >= _nextEq) { _nextEq = now + 0.5; ApplySpeed(); }
            if (now >= _nextLog && Unit._taskforce == Globals._playerTaskforce)
            {
                _nextLog = now + 60.0;
                float roll = Mathf.Atan2(tr.right.y, tr.up.y) * Phys.Deg;
                string sails = string.Join(",", P.Groups.FindAll(g => g.State > 0.5f && g.Usable).ConvertAll(g => g.Name));
                Plugin.Log($"{Name} t={now:0}s wind {BaseKn:0}->{TwsKn:0} kn TWA {Twa:0} ({(WindSide > 0 ? "stb" : "port")}) AWA {AwaDeg:0} | req {ReqKn:0.0} cap {CapKn:0.0} wanted {Unit.Compartments?.WantedVelocityInKnots:0.0} real {Unit._velocityInKnots:0.0} kn | heel model {Phi * Phys.Deg:0.0} shown {_visHeel:0.0} roll {roll:0.0} | leeway {LeewayDeg:0.0} | {Man}{(BearingAway ? " bearing away" : "")} order {_logOrder:0} aim {_logAim:0} beat {_beatSide} engine {(EngineOn ? "on" : "off")} | sails: {sails}");
            }
            Looks(dt);
            Smoke();
        }

        /// <summary>The funnel smoke of the unit's ini (FunnelSmoke) shows only while the auxiliary engine runs.</summary>
        void Smoke()
        {
            try
            {
                var ps = Vessel?.VP?._funnelSmoke; if (ps == null) return;
                bool on = EngineOn && !Unit.IsDestroyed && !(Unit.Compartments?._isSinking ?? false);
                if (on && !ps.isPlaying) ps.Play();
                else if (!on && ps.isPlaying) ps.Stop();
            }
            catch { }
        }

        void ReadWind(Transform tr)
        {
            Vector3 to = Vector3.forward; float kn = 0f;
            try { var cm = Singleton<CloudsManager>.Instance; kn = cm.GetWindSpeedInKnots(); to = cm.GetWindDirectionVector(); } catch { }
            to.y = 0f; if (to.sqrMagnitude < 1e-6f) to = Vector3.forward; to.Normalize();
            BaseKn = kn;
            double now = GameTime.missionElapsedTime;
            if (now >= _nextWeather)
            {
                _nextWeather = now + 30.0;
                try
                {
                    var env = Singleton<SeaPower.Environment>.Instance;
                    Wind.Weather = Gusts.WeatherFactor(env.CloudsCoverage, env.IsRaining, env.IsLightning, env.IsFog);
                }
                catch { }
            }
            Wind.Advance(now, kn);
            if (now >= _nextShadow)
            {
                _nextShadow = now + 0.5;
                WindFrom = Quaternion.AngleAxis(Wind.Shift, Vector3.up) * -to;
                float sh = 1f; try { sh = Shadow.Factor(this); } catch { }
                _shadow = sh;
                if (ShadowBy != _shadowSaid)
                {
                    if (ShadowBy != null) { Plugin.Log($"{Name}: in the wind shadow of {ShadowBy} ({1f - sh:P0} less wind)"); Ui.Alert(Unit, $"In the lee of {ShadowBy}: she has stolen our wind ({1f - sh:P0} less)."); }
                    else if (_shadowSaid != null) Ui.Alert(Unit, $"Clear of {_shadowSaid}'s wind shadow.");
                    _shadowSaid = ShadowBy;
                }
            }
            TwsKn = kn * Wind.Factor * _shadow;
            WindFrom = Quaternion.AngleAxis(Wind.Shift, Vector3.up) * -to;
            float lag = Mathf.Max(1f, Plugin.HelmLagSeconds.Value);
            if (!_helmInit) { _helmShift = Wind.Shift; _helmInit = true; }
            else _helmShift += (Wind.Shift - _helmShift) * Mathf.Clamp01(Time.deltaTime * Mathf.Max(0f, Time.timeScale) / lag);
            HelmWindFrom = Quaternion.AngleAxis(_helmShift, Vector3.up) * -to;
            Vector3 f = tr.forward; f.y = 0f; f.Normalize(); Vector3 r = tr.right; r.y = 0f; r.Normalize();
            Twa = Vector3.Angle(f, WindFrom);
            HelmTwa = Vector3.Angle(f, HelmWindFrom);
            WindSide = Vector3.Dot(WindFrom, r) >= 0f ? 1 : -1;
            float v = Mathf.Max(0f, Unit._velocityInKnots) * Phys.KN;
            Phys.Apparent(TwsKn * Phys.KN, Twa, v, out float aws, out float awa); AwsKn = aws / Phys.KN; AwaDeg = awa;
        }

        float RequestedKn()
        {
            try
            {
                var sc = Unit.SpeedCommand.Value;
                if (sc == null) return 0f;
                if (sc.Kind == SpeedKind.Telegraph)
                {
                    int t = Mathf.Clamp(sc.Telegraph, -1, 5);
                    return t <= 0 ? 0f : P.TelegraphKnots[t];
                }
                return Mathf.Max(0f, sc.GetDemandedSpeedInKnots(Unit));
            }
            catch { return P.TelegraphKnots[5]; }
        }

        /// <summary>0.5.11, for Broadside's fireships: steady speed (kn) with all sail on a heading (deg, true), in the wind she has now.
        /// 0 inside the no-go zone. Cached per 5 degrees of wind angle and per knot of wind.</summary>
        public float PredictKn(float headingDeg)
        {
            try
            {
                Vector3 h = Quaternion.AngleAxis(headingDeg, Vector3.up) * Vector3.forward;
                Vector3 wf = WindFrom; wf.y = 0f; if (wf.sqrMagnitude < 1e-6f) return 0f;
                float twa = Vector3.Angle(h, wf);
                return PredictKnTwa(twa, BaseKn);
            }
            catch { return 0f; }
        }
        readonly Dictionary<int, float> _predict = new Dictionary<int, float>();
        public float PredictKnTwa(float twa, float twsKn)
        {
            if (twa < P.CloseHauledDeg) return 0f;
            int key = (int)Mathf.Round(twa / 5f) * 1000 + (int)Mathf.Round(twsKn);
            if (_predict.TryGetValue(key, out float v)) return v;
            float a = Mathf.Max(P.CloseHauledDeg, Mathf.Round(twa / 5f) * 5f);
            var on = new List<KeyValuePair<SailGroup, float>>();
            foreach (var g in Phys.ChooseSails(P, twsKn * Phys.KN, a, 99f * Phys.KN, 1.3f, true)) on.Add(new KeyValuePair<SailGroup, float>(g, 1f));
            v = Phys.Equilibrium(P, on, twsKn * Phys.KN, a, 0f, out _) / Phys.KN;
            if (_predict.Count > 400) _predict.Clear();
            _predict[key] = v;
            return v;
        }
        /// <summary>Wind she feels now: from (deg true) and speed (kn), and her close-hauled angle.</summary>
        public void WindNow(out float fromDeg, out float kn, out float closeDeg)
        {
            Vector3 wf = WindFrom; fromDeg = Mathf.Atan2(wf.x, wf.z) * Phys.Deg; if (fromDeg < 0f) fromDeg += 360f;
            kn = BaseKn; closeDeg = P.CloseHauledDeg;
        }
        public float TurnDps(float vKn) => Phys.TurnRateDps(vKn, CrewFactor);

        /// <summary>Flank speed ordered: the telegraph at its last notch, or a demanded speed at her full speed.</summary>
        bool IsFlank()
        {
            try
            {
                var sc = Unit.SpeedCommand.Value;
                if (sc == null) return false;
                if (sc.Kind == SpeedKind.Telegraph) return sc.Telegraph >= 5;
                return sc.GetDemandedSpeedInKnots(Unit) >= 0.98f * Mathf.Max(1f, _baseMaxKn);
            }
            catch { return false; }
        }
        public bool Flank, Running; bool _startChecked;
        /// <summary>Set by a fighting plugin (Broadside) when she comes within range of the enemy: studding sails come in at once.</summary>
        public bool ClearForAction;
        int _studSide;

        // ---------------------------------------------------------------- which sails
        void Decide(double now)
        {
            ReqKn = RequestedKn();
            Flank = ForceFlank || (IsFlank() && !ClearForAction);
            // studding sails: both sides running free, the weather side only with the wind on the quarter or abeam
            Running = Running ? HelmTwa >= 140f : HelmTwa >= 150f;
            foreach (var g in P.Groups)
            {
                if (!g.Sided) continue;
                g.SideShare = Running ? 1f : 0.5f;
                // the wind has come over to the other side: the weather studding sails must be taken in and set anew
                if (!Running && _studSide != 0 && _studSide != WindSide && g.State > 0f) { g.State = 0f; g.Active = false; }
            }
            _studSide = WindSide;
            if (Man == Manoeuvre.Tacking) return;      // going about: the canvas stays as it is until she is round
            var want = new HashSet<SailGroup>();
            if (ReqKn > 0.1f && !SailsFurled && !RigDown)
                foreach (var g in Phys.ChooseSails(P, BaseKn * Phys.KN, HelmTwa, ReqKn * Phys.KN, 1.3f, Flank)) want.Add(g);
            bool crippled = HullHarm() > 0.65f;                 // a wrecked ship sets no more canvas: what is aloft stays
            float patience = Mathf.Max(0f, Plugin.SailPatienceSeconds.Value);
            if (Mathf.Abs(ReqKn - _lastReq) > 0.05f) { _orderAt = now; _lastReq = ReqKn; }
            bool ordered = now - _orderAt < 10.0;            // a new speed order (or a menu order) is obeyed at once
            foreach (var g in P.Groups)
            {
                int t = want.Contains(g) && g.Usable && g.Hold <= now && (!crippled || g.State > 0.5f) ? 1 : 0;
                bool mustStrike = t == 0 && (!g.Usable || g.Hold > now || (g.FlankOnly && ClearForAction));
                if (!_sailsInit || mustStrike || t == g.Target || ReqKn <= 0.1f || SailsFurled || ordered) { g.Target = t; _wantSince.Remove(g); continue; }
                // a change of canvas only when the wish has held for a while: no setting and furling with every shift
                if (!_wantSince.TryGetValue(g, out double since)) { _wantSince[g] = now; continue; }
                if (now - since >= patience) { g.Target = t; _wantSince.Remove(g); }
            }
            if (!_sailsInit && BaseKn > 0.5f)
            {
                // a ship met at sea already carries the canvas that suits the weather
                _sailsInit = true;
                foreach (var g in P.Groups) { g.State = g.Target; g.Active = false; }
            }
            // gusts: canvas about to blow out comes in at once; over the heel limit, the weakest (then highest) every 20 s,
            // never the last; struck canvas stays in while the squall lasts and 2 minutes after
            var up = P.Groups.FindAll(g => g.Target == 1);
            var tooWindy = up.FindAll(g => AwsKn > 0.95f * g.MaxWindKn);
            bool over = Phi * Phys.Deg > P.HeelLimitDeg * 1.1f;
            var strike = new List<SailGroup>(tooWindy);
            var rest = up.FindAll(g => !tooWindy.Contains(g));
            if (over && rest.Count > 1 && now >= _nextStrike)
            {
                SailGroup w = rest[0];
                foreach (var g in rest) if (g.MaxWindKn < w.MaxWindKn || (g.MaxWindKn == w.MaxWindKn && g.Z > w.Z)) w = g;
                strike.Add(w); _nextStrike = now + 20.0;
            }
            foreach (var g in strike) { g.Target = 0; g.Hold = now + 120.0; }
            if (Wind.Squall || Wind.WhiteSquall) foreach (var g in P.Groups) if (g.Hold > now) g.Hold = now + 120.0;   // only a real squall, not ordinary gusts
            if (strike.Count > 0) Event("Shortening sail: " + string.Join(", ", strike.ConvertAll(g => g.Name)), false);
            // bear away when only one sail is left and she still heels too much
            bool mayBear = !EngineOn && Man == Manoeuvre.None;
            if (mayBear && over && rest.Count <= 1 && Phi * Phys.Deg > P.HeelLimitDeg * 1.3f && HelmTwa < 140f)
            { if (!BearingAway) Event("Bearing away in the squall", true); BearingAway = true; }
            else if (BearingAway && TwsKn < BaseKn * 1.1f && !over) { BearingAway = false; Event("Back on course", false); }
        }

        void Handle(float dt)
        {
            // the whole watch works all the canvas at once: from bare poles to every sail drawing in SetSeconds
            // (furling in FurlSeconds) with a trained crew; green or depleted crews are slower
            float crew = CrewFactor;
            float up = Mathf.Max(5f, Plugin.SetSeconds.Value) * crew, down = Mathf.Max(5f, Plugin.FurlSeconds.Value) * crew;
            foreach (var g in P.Groups)
                if (!g.Active && !g.Torn && ((g.Target == 1 && g.State < 0.999f) || (g.Target == 0 && g.State > 0.001f))) g.Active = true;
            foreach (var g in P.Groups)
            {
                if (!g.Active) continue;
                g.Rate = g.Target == 1 ? 1f / up : -1f / down;
                g.State = Mathf.Clamp01(g.State + g.Rate * dt);
                if (g.State <= 0f || g.State >= 1f) g.Active = false;
            }
        }

        List<KeyValuePair<SailGroup, float>> On()
        {
            var on = new List<KeyValuePair<SailGroup, float>>();
            foreach (var g in P.Groups) if (g.State > 0.001f && g.Usable) on.Add(new KeyValuePair<SailGroup, float>(g, g.State));
            return on;
        }

        // ---------------------------------------------------------------- damage
        void Damage(float dt, double now)
        {
            foreach (var g in P.Groups)
            {
                if (g.State < 0.5f || !g.Usable) continue;
                float r = AwsKn / g.MaxWindKn;
                if (r > 1.1f && Rnd.NextDouble() < 0.012 * (r - 1.1f) * 10f * dt)
                {
                    var masts = new List<string>(); foreach (var m in g.Masts.Keys) if (!g.Lost.Contains(m)) masts.Add(m);
                    if (masts.Count > 0)
                    {
                        float tot = 0f; foreach (var m in masts) tot += g.Masts[m];
                        float pick = (float)Rnd.NextDouble() * tot; string mast = masts[masts.Count - 1];
                        foreach (var m in masts) { pick -= g.Masts[m]; if (pick <= 0f) { mast = m; break; } }
                        Dismast(mast, $"from the {g.Name} up, in {AwsKn:0} kn of wind", g.Z + 3.5f);
                    }
                }
                if (r > 1.0f && !g.Torn && Rnd.NextDouble() < 0.03 * (r - 1f) * 10f * dt)
                { g.Torn = true; g.State = 0f; g.Active = false; Event($"Sails blown out: {g.Name}", true); }
            }
        }

        // ---------------------------------------------------------------- heel (model)
        void Roll(float dt)
        {
            float tws = TwsKn * Phys.KN, v = Mathf.Max(0f, Unit._velocityInKnots) * Phys.KN;
            float k = 0.38f * P.Beam, I = P.Mass * k * k, om = Mathf.Sqrt(Phys.G * Mathf.Max(P.GM, 0.05f)) / k;
            var on = On(); float gFlood = GameFlood();
            int n = Mathf.Max(1, Mathf.CeilToInt(dt / 0.05f)); float h = dt / n;
            for (int i = 0; i < n; i++)
            {
                Phys.Apparent(tws, Twa, v, out float aws, out float awa);
                Phys.Forces(P, on, aws, awa, Phi, out _, out _, out float mz);
                float deg = Mathf.Abs(Phi) * Phys.Deg;
                if (deg > P.DownfloodDeg) Flood = Mathf.Min(1f, Flood + h * 0.04f * (deg - P.DownfloodDeg) / 10f);
                float right = P.Mass * Phys.G * P.Gz(Phi) * (1f - 0.85f * Flood) * (1f - 0.5f * gFlood) - Mathf.Sign(Phi == 0f ? 1f : Phi) * Flood * 0.25f * P.Mass * Phys.G * P.GM;
                float acc = (mz * Mathf.Cos(Phi) - right) / I - 2f * P.RollZeta * om * DPhi;
                DPhi += acc * h; Phi += DPhi * h;
            }
            if (Mathf.Abs(Phi) * Phys.Deg > P.AvsDeg) Capsize();
        }

        /// <summary>The heel is shown on the visible model only (the game's physics and wave roll stay untouched):
        /// the visible-objects parent is rotated about the ship's fore-and-aft axis.</summary>
        void VisualHeel(float dt)
        {
            if (_vis == null) return;
            float target = Capsized ? 0f : WindSide * Mathf.Abs(Phi) * Phys.Deg * Plugin.HeelScale.Value;   // + = port side down
            target = Mathf.Clamp(target, -85f, 85f);
            _visHeel = Mathf.Lerp(_visHeel, target, Mathf.Clamp01(dt * 2f));
            _vis.localRotation = _visRest * Quaternion.AngleAxis(_visHeel, Vector3.forward);
        }

        // ---------------------------------------------------------------- speed
        /// <summary>Going about she carries her way: the sails as set (backed when head to wind) against the hull's
        /// drag, over her mass. Without this the game would stop her dead as soon as the canvas stops drawing.</summary>
        void Carry(float dt)
        {
            Phys.Apparent(TwsKn * Phys.KN, Twa, _vMom, out float aws, out float awa);
            Phys.Forces(P, On(), aws, awa, 0f, out float fx, out _, out _);
            if (Twa < 25f) fx -= 0.3f * Mathf.Abs(fx);          // head to wind the canvas is aback: it checks her, but she carries her way through
            _vMom = Mathf.Max(0f, _vMom + (fx - Phys.Drag(P, _vMom, Phi)) / (P.Mass * 1.1f) * dt);
        }

        /// <summary>0.5.6: under sail her speed is integrated from the forces: what the canvas gives (backed when head to
        /// wind) against the hull's drag (more with the helm over, much more with a wreck of spars alongside), over her mass
        /// with the water she carries along. Gaining way and losing it alike: no more motor-ship stops.</summary>
        void Coast(float dt)
        {
            float real = Mathf.Max(0f, Unit._velocityInKnots) * Phys.KN;
            if (!PhysOn()) { _vCoast = -1f; return; }
            if (_vCoast < 0f || Mathf.Abs(real - _vSet) > 0.4f * Phys.KN) _vCoast = real;   // starting, or something else moved her (a collision)
            Phys.Apparent(TwsKn * Phys.KN, Twa, _vCoast, out float aws, out float awa);
            Phys.Forces(P, On(), aws, awa, Phi, out float fx, out _, out _);
            if (Twa < 25f) fx -= 0.3f * Mathf.Abs(fx);                       // aback
            fx *= RigFactor;
            float rud = 0f; try { rud = Vessel.getCurrentRudderAngle() / 25f; } catch { }
            float drag = Phys.Drag(P, _vCoast, Phi) * (1f + 0.6f * rud * rud) * (WreckDragKn() > 0f ? 2f : 1f);
            _vCoast = Mathf.Max(0f, _vCoast + (fx - drag) / (P.Mass * 1.1f * Plugin.CarryWay.Value) * dt);
            // in irons, or wearing from a standstill: backed headsails make her pay off and gather a little way
            if ((Man == Manoeuvre.InIrons || (Man == Manoeuvre.Wearing && Twa < 70f)) && _vCoast < 1.5f * Phys.KN) _vCoast += 0.02f * dt;
        }
        float _vSet = -1f;
        bool _hitField; static System.Reflection.FieldInfo _hitTerrain;
        bool PhysOn()
        {
            if (Plugin.CarryWay.Value <= 0f || Capsized || EngineOn || Anchored || Aground || Towing != null || Job == BoatJob.Towing || Job == BoatJob.Kedging
                || (TowedBy != null && TowedBy.Towing == Unit)) return false;
            try { if (Unit.IsDestroyed) return false; } catch { }
            try
            {
                _hitTerrain ??= HarmonyLib.AccessTools.Field(typeof(Vessel), "_hasHitTerrain");
                if (_hitTerrain != null && (bool)_hitTerrain.GetValue(Vessel)) return false;
            } catch { }
            return true;
        }
        /// <summary>Called by the game just before it moves her (Vessel.applyMainThrust).</summary>
        public void WriteSpeed()
        {
            if (_vCoast < 0f || !PhysOn()) { _vSet = -1f; return; }
            Unit._velocityInKnots = _vCoast / Phys.KN; _vSet = _vCoast;
        }
        float CoastKn => _vCoast > 0f ? _vCoast / Phys.KN : 0f;

        void ApplySpeed()
        {
            float tws = TwsKn * Phys.KN;
            float eng = EngineOn ? P.EnginePowerKW * 1000f / (HasSweeps ? Mathf.Clamp(CrewFactor, 0.7f, 2.5f) : 1f) : 0f;   // sweeps: men, not horses
            float oars = Mathf.Max(0f, OarKn);
            if (P.Galley && EngineOn) eng = P.EnginePowerKW * 1000f * Mathf.Pow(Mathf.Min(1.2f, oars / Mathf.Max(1f, P.EngineMaxKn)), 3f);   // the Galleys plugin has counted the crew
            float veq = Phys.Equilibrium(P, On(), tws, Twa, eng, out _) / Phys.KN;
            if (P.Galley && EngineOn) veq = SetShare() < 0.02f ? oars : Mathf.Max(veq, oars);
            else if (EngineOn) veq = Mathf.Max(veq, P.EngineMaxKn / (HasSweeps ? Mathf.Clamp(CrewFactor, 0.7f, 2.5f) : 1f));
            if (Man == Manoeuvre.Tacking) veq = Mathf.Max(veq, _vMom / Phys.KN);
            // in irons, or wearing from a standstill: backed headsails make her pay off and gather a little way
            if (Man == Manoeuvre.InIrons || (Man == Manoeuvre.Wearing && Twa < 70f)) veq = Mathf.Max(veq, 1.5f);
            CapKn = Anchored || Aground ? 0f : Mathf.Max(0f, veq - WreckDragKn());
            if (Job == BoatJob.Towing && !Anchored && !Aground) CapKn = Mathf.Max(CapKn, TowKn(GameTime.missionElapsedTime));
            if (Towing != null) CapKn *= TowSpeedFactor();
            if (TowedBy != null && TowedBy.Towing == Unit) CapKn = 0f;
            // the game takes (SeaState-3) x DisplacementCoeff off the top speed and, when the wanted speed is above that,
            // never goes below 5 kn: keep the top speed high enough that this never bites, and set the wanted speed ourselves
            float pen = 0f;
            try { int ss = Singleton<SeaPower.Environment>.Instance.SeaState; if (ss > 3) pen = (ss - 3) * Vessel.VP._displacementCoeff; } catch { }
            Vessel.VP._maxForwardVelocityInKnots = Mathf.Max(_baseMaxKn, Mathf.Max(CapKn, CoastKn) + pen + 1f);
            Vessel.VP._maxBackwardVelocityInKnots = EngineOn ? _baseBackKn : 0.5f;
        }

        static System.Reflection.MethodInfo _setWanted;
        /// <summary>Postfix of Compartments.UpdateWantedVelocityInKnots: the speed she can make under this canvas.</summary>
        public void ClampWanted(Compartments c)
        {
            if (Capsized) return;
            float w = c.WantedVelocityInKnots;
            if (Anchored || (Aground && !(P.Galley && EngineOn && w < 0f)) || (Job == BoatJob.Kedging && _kedgePhase >= 1) || (TowedBy != null && TowedBy.Towing == Unit))
            {
                if (Mathf.Abs(w) < 0.01f) return;                              // riding to her anchor, or aground: no way on her
                _setWanted ??= HarmonyLib.AccessTools.PropertySetter(typeof(Compartments), nameof(Compartments.WantedVelocityInKnots));
                _setWanted?.Invoke(c, new object[] { 0f });
                return;
            }
            if (w <= 0.01f && w >= -0.01f)
            {
                // the game stops a ship whose propulsion or power systems are all out of action; under sail those stand for
                // masts and rigging, whose damage the sail plan already counts: go on with the ordered speed
                bool sinking = false; try { sinking = c._isSinking || Unit.IsDestroyed; } catch { }
                float dem = 0f; try { dem = Unit.SpeedCommand.Value.GetDemandedSpeedInKnots(Unit); } catch { }
                if (EngineOn || sinking) return;                                    // sinking, destroyed: leave it
                if (Mathf.Abs(dem) <= 0.01f)
                {
                    if (CoastKn < 0.2f || !PhysOn()) return;                        // stopped by order and no way left on her
                    _setWanted ??= HarmonyLib.AccessTools.PropertySetter(typeof(Compartments), nameof(Compartments.WantedVelocityInKnots));
                    _setWanted?.Invoke(c, new object[] { CoastKn });                // all stop under sail: she runs her way out
                    return;
                }
                w = dem;
            }
            float target = w < 0f ? (EngineOn ? w : Mathf.Max(w, -0.5f)) : Mathf.Min(ReqKn > 0.1f ? ReqKn : w, CapKn) * (EngineOn ? 1f : RigFactor);
            if (_vCoast >= 0f && PhysOn() && w > 0f) target = CoastKn + 0.01f;      // 0.5.6: she goes as the forces say; the order sets the canvas
            if (Mathf.Abs(target - w) < 0.01f) return;
            _setWanted ??= HarmonyLib.AccessTools.PropertySetter(typeof(Compartments), nameof(Compartments.WantedVelocityInKnots));
            _setWanted?.Invoke(c, new object[] { target });
        }

        public void Restore()
        {
            DestroyBoats(); try { CastOffTow(""); } catch { } TowApproach = null;
            try { if (Vessel != null) { Vessel.VP._maxForwardVelocityInKnots = _baseMaxKn; Vessel.VP._maxBackwardVelocityInKnots = _baseBackKn; } } catch { }
            try { if (_vis != null) _vis.localRotation = _visRest; } catch { }
        }

        public void ToggleSails()
        {
            if (RigDown && SailsFurled) { Event("Her masts are down: step them first", true); return; }
            SailsFurled = !SailsFurled;
            if (!SailsFurled) ManYards = false;
            _wantSince.Clear(); _orderAt = GameTime.missionElapsedTime; _nextDecision = 0;
            if (SailsFurled) Event(EngineOn ? "All sails in: under engine alone" : "All sails in: she will lie and drift (the engine is stopped)", true);
            else Event("Making sail", true);
        }

        public void ToggleEngine()
        {
            if (_engineOut && !EngineOn) { Event("The auxiliary engine is out of action", true); return; }
            EngineOn = !EngineOn;
            Event(HasSweeps ? (EngineOn ? "Out sweeps: the hands are at the oars" : "In sweeps: under sail alone") : (EngineOn ? "Auxiliary engine started" : "Auxiliary engine stopped: under sail alone"), false);
        }

        // ---------------------------------------------------------------- looks
        void Looks(float dt)
        {
            if (RigDown) { FlagLooks(dt, Quaternion.identity); CrewLooks(Quaternion.identity); return; }
            // yards braced to the apparent wind: square to it running, sharp up (35°) close-hauled; lee yardarms aft
            float brace = Mathf.Clamp((180f - AwaDeg) * 0.35f, 0f, 35f) * -WindSide;
            var turn = Quaternion.AngleAxis(brace, Vector3.up);
            // boom and gaff off to leeward by about half the apparent wind angle
            var swing = Quaternion.AngleAxis(Mathf.Clamp(AwaDeg * 0.45f, 4f, 75f) * WindSide, Vector3.up);
            float lee = -WindSide;                          // fore-and-aft canvas bellies to leeward (+X = starboard)
            foreach (var p in _parts)
            {
                var g = p.G;
                bool mastLost = p.Mast.Length > 0 && g.Lost.Contains(p.Mast);
                float s = g.Usable && !mastLost ? g.State : 0f;
                bool on = p.Set ? s > 0.02f : (g.Usable && !mastLost && s < 0.98f);
                if (g.Sided && p.Side != 0 && !Running && p.Side != WindSide) on = false;   // reaching: the weather side only
                if (p.T.gameObject.activeSelf != on) p.T.gameObject.SetActive(on);
                if (!on) continue;
                float sx = !g.Square && p.Set ? p.Scale.x * lee : p.Scale.x;
                float sy = p.Set ? p.Scale.y * Mathf.Lerp(0.1f, 1f, s) : p.Scale.y;
                p.T.localScale = new Vector3(sx, sy, p.Scale.z);
                if (g.Square) p.T.localRotation = p.Rest * turn;
                else if (p.Swing) p.T.localRotation = p.Rest * swing;
            }
            foreach (var (t, rest) in _yards) t.localRotation = rest * turn;
            foreach (var (t, rest) in _booms) t.localRotation = rest * swing;
            // masts carried away: upper mast, its rigging and upper yards gone, wreckage shown
            _lostMasts.Clear();
            foreach (var g in P.Groups) foreach (var m in g.Lost) _lostMasts.Add(m.ToLowerInvariant());
            foreach (var (t, mast, wreck) in _mastParts)
            {
                bool lost = _lostMasts.Contains(mast);
                bool on = wreck ? lost && WreckAlongside(mast) : !lost;
                if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
            }
            foreach (var (t, mast, n) in _yardMast) { bool on = !((n >= 2 || P.Galley) && _lostMasts.Contains(mast)); if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on); }
            FlagLooks(dt, swing);
            CrewLooks(turn);
        }

        // ---------------------------------------------------------------- capsize
        void Capsize()
        {
            if (Capsized) return;
            Capsized = true;
            Event("CAPSIZED", true);
            Plugin.Log($"{Name} capsized: wind {TwsKn:0} kn, heel {Phi * Phys.Deg:0}°, flooding {Flood:P0}");
            var c = Unit.Compartments; if (c == null || c._isSinking) return;
            object svEntry = null, old = null;
            try
            {
                var t = Type.GetType("SinkingVariety.Plugin, SinkingVariety");
                var f = t?.GetField("ForceScenario", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                svEntry = f?.GetValue(null);
                if (svEntry != null)
                {
                    var pv = svEntry.GetType().GetProperty("Value"); old = pv.GetValue(svEntry);
                    pv.SetValue(svEntry, Enum.Parse(pv.PropertyType, "Capsize"));
                }
            }
            catch (Exception e) { Plugin.Log("Sinking Variety link: " + e.Message); svEntry = null; }
            try { c.Sink(Compartments.SinkFocus.All); }
            catch (Exception e) { Plugin.Log("sink: " + e.Message); }
            finally { try { if (svEntry != null) svEntry.GetType().GetProperty("Value").SetValue(svEntry, old); } catch { } }
        }

        // ---------------------------------------------------------------- messages
        public void Event(string text, bool important)
        {
            LastEvent = text;
            Plugin.Log($"{Name}: {text}  (wind {TwsKn:0} kn at {Twa:0}°, {Unit._velocityInKnots:0.0} kn, heel {Phi * Phys.Deg:0}°)");
            if (important || Plugin.AllMessages.Value) Ui.Alert(Unit, "Sail: " + text);
        }

        public string Status()
        {
            int set = 0; foreach (var g in P.Groups) if (g.State > 0.5f && g.Usable) set++;
            string side = WindSide > 0 ? "starboard" : "port";
            string an = Aground ? "AGROUND" + (BoatStatus() is string bs0 ? ", " + bs0 : "") : AnchorStatus() ?? TowStatus() ?? BoatStatus();
            if (an != null) return $"{char.ToUpper(an[0])}{an.Substring(1)}, wind {TwsKn:0} kn{(SailsFurled ? "" : ", sails set")}";
            if (RigDown) return $"Masts down{(EngineOn ? ", under oars" : ", oars in")}, wind {TwsKn:0} kn {Twa:0}° {(WindSide > 0 ? "starboard" : "port")}";
            if (SailsFurled) return $"Sails furled{(EngineOn ? (HasSweeps ? ", under oars" : ", under engine") : ", drifting")}, wind {TwsKn:0} kn {Twa:0}° {(WindSide > 0 ? "starboard" : "port")}";
            string man = Man == Manoeuvre.Tacking ? ", tacking" : Man == Manoeuvre.Wearing ? ", wearing" : Man == Manoeuvre.InIrons ? ", IN IRONS" : BearingAway ? ", bearing away" : "";
            return $"Sail {set}/{P.Groups.Count} set, up to {CapKn:0.0} kn, heel {Phi * Phys.Deg:0}°, wind {TwsKn:0} kn {Twa:0}° {side}{man}";
        }

        // ---------------------------------------------------------------- steering (called from the SetRudderToHeading patch)
        static float Wrap(float a) { a %= 360f; if (a > 180f) a -= 360f; if (a < -180f) a += 360f; return a; }

        public float Steer(float delta)
        {
            if (Capsized) { Man = Manoeuvre.None; return delta; }
            delta += WreckYaw();                                   // wreckage alongside drags her head round
            if (EngineOn || SailsFurled) { Man = Manoeuvre.None; return delta; }   // under engine, or bare poles: no sailing manoeuvres
            var tr = ((Component)Unit).transform;
            float yaw = tr.eulerAngles.y;
            float windYaw = Mathf.Atan2(HelmWindFrom.x, HelmWindFrom.z) * Phys.Deg;  // where the wind comes from (as the watch reads it)
            float rel = Wrap(yaw - windYaw);                                            // + : wind on one bow, - : the other
            int side = rel >= 0f ? 1 : -1;
            double now = GameTime.missionElapsedTime;
            float vKn = Mathf.Max(0f, Unit._velocityInKnots);
            float desired = yaw + delta; _lastDesired = desired;
            float ch = P.CloseHauledDeg + Plugin.CloseHauledMargin.Value;   // a little off the wind: a header does not stop her

            // a manoeuvre in progress: carried through to the end, whatever the orders meanwhile (no changing her mind)
            if (Man != Manoeuvre.None)
            {
                // the target is kept relative to the wind: a shift while she goes about does not send her round again
                _manTargetYaw = windYaw + _manTargetRel;
                float rem = Wrap(_manTargetYaw - yaw);
                int newSide = _manTargetRel >= 0f ? 1 : -1;
                bool across = side == newSide && Mathf.Abs(rel) > 30f;          // the bow is through the wind and paying off
                if (Man == Manoeuvre.Tacking)
                {
                    if (across) { EndManoeuvre(now, "Tack made"); goto Normal; }
                    // missed stays: the bow has not passed the wind and she has lost her way, or 7 minutes without getting round
                    if ((vKn < 0.6f && now - _manStart > 30.0) || now - _manStart > 420.0)
                    {
                        Man = Manoeuvre.InIrons; _manStart = now; _failedTackAt = now; _failedOrder = desired;
                        Event("Missed stays: in irons", true);
                    }
                    else return Long(yaw);
                }
                if (Man == Manoeuvre.InIrons)
                {
                    // the headsails backed make her pay off: if she falls off on the new board keep it; otherwise she falls
                    // off on the old board - and only if the officers choose (assist), wears round to the new one
                    if (across && Mathf.Abs(rel) > P.CloseHauledDeg - 15f) { _failedOrder = float.NaN; _beatSideOld = side; EndManoeuvre(now, "Out of irons on the new board"); goto Normal; }   // 0.5.9: the new board is hers: do not pull her back across
                    float back = windYaw + _beatSideOld * 100f;
                    if (Mathf.Abs(Wrap(back - yaw)) < 15f || now - _manStart > 300.0)
                    {
                        if (ManAssist) { StartManoeuvre(false, _manTargetRel, yaw, windYaw, _manualMan); return Long(yaw); }
                        EndManoeuvre(now, "Paid off on the old board"); goto Normal;
                    }
                    return Mathf.Clamp(Wrap(back - yaw), -170f, 170f);
                }
                if (Man == Manoeuvre.Wearing)
                {
                    if (!_wearPassed && (Mathf.Abs(rel) > 165f || (side == newSide && Mathf.Abs(rel) > 95f))) _wearPassed = true;
                    if (_wearPassed)
                    {
                        // stern through the wind: luff up to the new board and she is done; never round again
                        if (side == newSide && (Mathf.Abs(rel) <= Mathf.Abs(_manTargetRel) + 12f || Mathf.Abs(rem) < 12f)) { EndManoeuvre(now, "Wore round"); goto Normal; }
                        if (now - _manStart > 480.0) { EndManoeuvre(now, null); goto Normal; }
                        return side == newSide ? Mathf.Clamp(rem, -170f, 170f) : Long(yaw);
                    }
                    if (now - _manStart > 480.0) { EndManoeuvre(now, null); goto Normal; }
                    return Long(yaw);
                }
            }

            Normal:
            // bearing away in a squall
            if (BearingAway) return Wrap(windYaw + side * 140f - yaw);

            // after Tack now / Wear now the new board stands until a new order is given
            if (!float.IsNaN(_holdOrder))
            {
                if (Mathf.Abs(Wrap(desired - _holdOrder)) < 6f) desired = windYaw + _holdRel;
                else _holdOrder = float.NaN;
            }
            // after a missed tack (no assist) she keeps the old board until the order changes or two minutes pass
            if (!ManAssist && !float.IsNaN(_failedOrder))
            {
                if (Mathf.Abs(Wrap(desired - _failedOrder)) < 6f && now - _failedTackAt < 120.0) desired = windYaw + _beatSideOld * Mathf.Max(ch, Mathf.Abs(rel));
                else _failedOrder = float.NaN;
            }
            float dRel = Wrap(desired - windYaw);
            _logOrder = dRel;
            float target = desired;
            bool beating = _beatSide != 0;
            if (Mathf.Abs(dRel) < ch || (beating && Mathf.Abs(dRel) < ch + 6f))
            {
                int want;
                if (LineHold)
                {
                    // in a line: the order is the leader's wake, already on a board. Keep that board (she tacks where the
                    // wake turns, not when her own leg is done), as close as she will lie
                    want = dRel >= 0f ? 1 : -1;
                    _beatSide = want;
                    target = windYaw + want * Mathf.Max(ch - Plugin.CloseHauledMargin.Value, Mathf.Abs(dRel));
                    goto Aimed;
                }
                if (!BeatAssist)
                {
                    // no beating assist: she lies as close as she can on the board of the order (dead into the wind: the
                    // board she is on). The zig-zag is the captain's.
                    int cur = _beatSide != 0 ? _beatSide : side;
                    int ordered = dRel >= 0f ? 1 : -1;
                    want = (ordered != cur && Mathf.Abs(dRel) > 12f) ? ordered : cur;   // a shift of wind does not put her about
                    _beatSide = want;
                    target = windYaw + want * ch;
                    goto Aimed;
                }
                // the officers beat to windward: one board at a time, a long leg each, a change of board only when the
                // other is clearly better
                want = _beatSide == 0 ? side : _beatSide;
                bool legDone = now - _legStart > Plugin.TackLegMinutes.Value * 60.0;
                int better = dRel >= 0f ? 1 : -1;
                if (Mathf.Abs(dRel) > 15f && better != want && now - _legStart > 240.0) { want = better; _legStart = now; }
                else if (legDone && Mathf.Abs(dRel) <= 15f) { want = -want; _legStart = now; }   // the new leg is timed from the decision
                _beatSide = want;
                target = windYaw + want * ch;
            }
            else _beatSide = 0;

            Aimed:
            _logAim = Wrap(target - windYaw);
            // does the turn take her through the wind?
            int tSide = Wrap(target - windYaw) >= 0f ? 1 : -1;
            // dead before the wind (both the heading and the order within 10 degrees of it): the stern is already in the
            // wind, the change of board is a touch of the helm, not a manoeuvre (0.5.5: no wear/wore loop when running)
            bool deadRun = Mathf.Abs(rel) > 170f && Mathf.Abs(Wrap(target - windYaw)) > 170f;
            if (tSide != side && Mathf.Abs(rel) < 179f && !deadRun)
            {
                float shortTurn = Wrap(target - yaw);
                bool bowThrough = Mathf.Sign(shortTurn) == -side;          // the short way round passes the bow through the wind
                // an order through the wind must stand a few seconds before she goes about: a passing order does not start a manoeuvre
                if (double.IsNaN(_twSince)) _twSince = now;
                if (now - _twSince < Plugin.TackConfirmSeconds.Value) return bowThrough ? 0f : shortTurn;
                // just come round: the officers do not go about again at once unless the order is plainly on the other board
                if (ManAssist && now < _commitUntil && Mathf.Abs(Wrap(target - windYaw)) < ch + 25f)
                    return Wrap(windYaw + side * ch - yaw);
                // 0.5.9: no way on her, no going about: she would only miss stays again. Close-hauled on this board until she
                // has gathered way (Essex, 26/11: missed stays, paid off, went about again at half a knot, round and round)
                if (bowThrough && vKn < Plugin.MinTackKn.Value)
                {
                    if (!_noWayTold) { _noWayTold = true; Event("Not enough way on her to go about: gathering way first", false); }
                    return Wrap(windYaw + side * ch - yaw);
                }
                _noWayTold = false;
                bool tack;
                if (ManAssist) tack = bowThrough && vKn >= 2.5f && Phys.ChooseTack(P, TwsKn, Mathf.Clamp(Twa, ch, 120f), CrewFactor);
                else tack = bowThrough;                                      // as the helm is put
                if (!tack && !bowThrough && !ManAssist)
                {
                    // the stern goes through the wind the short way: she simply wears round as ordered
                    _beatSideOld = side;
                    StartManoeuvre(false, Wrap(target - windYaw), yaw, windYaw, false);
                    return Long(yaw);
                }
                if (bowThrough || ManAssist)
                {
                    _beatSideOld = side;
                    StartManoeuvre(tack, Wrap(target - windYaw), yaw, windYaw, false);
                    return tack ? shortTurn : Long(yaw);
                }
            }
            _twSince = double.NaN;
            return Wrap(target - yaw);
        }

        void EndManoeuvre(double now, string msg)
        {
            Man = Manoeuvre.None; _legStart = now; _wearPassed = false;
            _commitUntil = now + 90.0;
            if (_manualMan) { _holdOrder = _holdOrderPending; _holdRel = _manTargetRel; _manualMan = false; }
            if (msg != null) Event(msg, false);
        }
        float _holdOrderPending = float.NaN;

        /// <summary>Tack now / Wear now (menu): to the other board, as close-hauled as she lies or at the same angle off the wind.</summary>
        public void GoAbout(bool tack)
        {
            if (EngineOn || SailsFurled || Capsized || Anchored || Aground) { Event("She cannot go about now", true); return; }
            if (Man != Manoeuvre.None) { Event("She is already going about", true); return; }
            var tr = ((Component)Unit).transform;
            float yaw = tr.eulerAngles.y;
            float windYaw = Mathf.Atan2(HelmWindFrom.x, HelmWindFrom.z) * Phys.Deg;
            float rel = Wrap(yaw - windYaw); int side = rel >= 0f ? 1 : -1;
            float ch = P.CloseHauledDeg + Plugin.CloseHauledMargin.Value;
            float newRel = -side * Mathf.Clamp(Mathf.Abs(rel), ch, 150f);
            _beatSideOld = side; _beatSide = -side;
            _holdOrderPending = _lastDesired;
            StartManoeuvre(tack, newRel, yaw, windYaw, true);
        }
        float _lastDesired = float.NaN;

        float _lastYaw = float.NaN;
        /// <summary>Tacking with little way on: the game turns a ship only as fast as her speed allows, but head to wind the
        /// backed headsails and the yards swung round push her bow through. Adds the turn the game does not give, up to
        /// about 0.7 deg/s (less with a weak crew), only while her head is within 50 degrees of the wind.</summary>
        void TackSwing(float dt)
        {
            var tr = ((Component)Unit).transform;
            float yaw = tr.eulerAngles.y;
            if (float.IsNaN(_lastYaw) || dt <= 0f) { _lastYaw = yaw; return; }
            float rate = Wrap(yaw - _lastYaw) / dt * _manDir;               // deg/s the way she is going round
            float windYaw = Mathf.Atan2(HelmWindFrom.x, HelmWindFrom.z) * Phys.Deg;
            float rel = Wrap(yaw - windYaw);
            float want = 0.7f / Mathf.Clamp(CrewFactor, 0.7f, 2.0f);
            if (Mathf.Abs(rel) < 50f && rate < want)
                tr.RotateAround(tr.position, Vector3.up, _manDir * (want - Mathf.Max(0f, rate)) * dt);
            _lastYaw = tr.eulerAngles.y;
        }

        double _twSince = double.NaN;
        float _ironsT; bool _payingOff;

        /// <summary>
        /// Head to wind with no way on her the rudder is useless: the headsails are backed and the mizzen brailed up, and
        /// her bow pays off - toward the board she has been ordered to, otherwise the side it already lies on - until the
        /// sails fill and she gathers way again. The game turns a ship only with way on, so the yaw is applied here.
        /// </summary>
        void PayOff(float dt)
        {
            if (EngineOn || SailsFurled || Man == Manoeuvre.Tacking || Man == Manoeuvre.Wearing) { _ironsT = 0f; _payingOff = false; return; }
            var tr = ((Component)Unit).transform;
            float yaw = tr.eulerAngles.y;
            float windYaw = Mathf.Atan2(HelmWindFrom.x, HelmWindFrom.z) * Phys.Deg;
            float rel = Wrap(yaw - windYaw);
            float vKn = Mathf.Max(0f, Unit._velocityInKnots);
            float lim = P.CloseHauledDeg - 6f;
            if (Mathf.Abs(rel) < lim && vKn < 2.0f)
            {
                _ironsT += dt;
                if (_ironsT < 6f) return;
                int s = rel >= 0f ? 1 : -1;
                if (!float.IsNaN(_logOrder) && Mathf.Abs(_logOrder) > lim) s = _logOrder >= 0f ? 1 : -1;
                if (!_payingOff) { _payingOff = true; Event("In irons: backing the headsails, paying off", true); }
                float rate = Mathf.Lerp(3.0f, 1.2f, vKn / 2f) * Mathf.Clamp(TwsKn / 12f, 0.5f, 1.4f) / Mathf.Clamp(CrewFactor, 0.6f, 2.5f);
                tr.RotateAround(tr.position, Vector3.up, s * rate * dt);
            }
            else
            {
                if (_payingOff) { _payingOff = false; _legStart = GameTime.missionElapsedTime; Event("Paid off: the sails fill, gathering way", false); }
                _ironsT = 0f;
            }
        }

        int _beatSideOld;
        float _logOrder = float.NaN, _logAim = float.NaN;   // last order and chosen heading, relative to the wind (log)

        void StartManoeuvre(bool tack, float targetRel, float yaw, float windYaw, bool manual)
        {
            Man = tack ? Manoeuvre.Tacking : Manoeuvre.Wearing;
            _vMom = Mathf.Max(0f, Unit._velocityInKnots) * Phys.KN;
            ApplySpeed();
            _manTargetRel = targetRel; _manTargetYaw = windYaw + targetRel; _manStart = GameTime.missionElapsedTime; _wearPassed = false; _manualMan = manual;
            float rel = Wrap(yaw - windYaw);
            // the way round: a tack turns the bow through the wind, wearing turns the stern through it
            _manDir = tack ? (rel >= 0f ? -1 : 1) : (rel >= 0f ? 1 : -1);
            Event(tack ? "Tacking (bow through the wind)" : "Wearing ship (stern through the wind)", false);
        }

        float Long(float yaw)
        {
            float rem = Wrap(_manTargetYaw - yaw);
            float along = _manDir > 0 ? (rem >= 0f ? rem : rem + 360f) : (rem <= 0f ? rem : rem - 360f);
            if (Mathf.Abs(along) > 330f) along = rem;                     // overshot by a few degrees: come back, not round again
            return Mathf.Clamp(along, -170f, 170f);
        }
    }
}
