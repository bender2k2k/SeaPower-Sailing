using System;
using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// One ship towing another: a dismasted friend out of the fight, a prize that has struck (and has too few hands to
    /// sail), a hulk. Ordered from the menu of the ship to be towed ("Take her in tow by ..."), the tug within 400 m and
    /// both nearly stopped. Passing the hawser takes the boats 10-20 minutes; then the tug drags her at the end of 200 m
    /// of hawser, slower (her hull is added to the tug's) and turning more slowly. Heavy seas, sharp turns or speed jerks
    /// can part the hawser. The AI tows its own dismasted ships and its prizes when no enemy is within 4 km.
    /// </summary>
    internal partial class SailShip
    {
        public ObjectBase Towing;            // the ship she tows
        public SailShip TowedBy;              // set on a sailing ship being towed
        double _hawserReady, _nextTowCheck;
        bool _towPassing;
        float _lastYawTow;
        LineRenderer _hawser;
        const float HawserM = 200f;

        public bool TowBusy => Towing != null || TowApproach != null;
        public ObjectBase TowApproach;        // the friend she is standing toward to take in tow (AI)
        double _approachStart, _nextApproachCmd; float _approachCrs = float.NaN;

        /// <summary>Begin passing a hawser to a ship (called on the tug).</summary>
        public void TakeInTow(ObjectBase other)
        {
            if (other == null || other == Unit || Towing != null) return;
            if (Anchored || Aground) { Event("She cannot tow at anchor or aground", true); return; }
            float d = DistM(other);
            if (d > 400f) { Event($"Too far to pass a hawser ({d:0} m): close her within 400 m", true); return; }
            if (Runner.Ships.TryGetValue(other, out var o) && (o.Anchored || o.Aground || o.TowedBy != null)) { Event("She cannot be towed now (at anchor, aground or already in tow)", true); return; }
            Towing = other; _towPassing = true;
            float hands = Mathf.Clamp(CrewFactor, 0.8f, 2.5f) * 0.5f + 0.5f;
            _hawserReady = GameTime.missionElapsedTime + 720.0 * hands;
            if (o != null) o.TowedBy = this;
            Event($"Passing a hawser to {NameOf(other)}: about {720f * hands / 60f:0} min", true);
        }

        public void CastOffTow(string why = null)
        {
            if (Towing == null) return;
            if (Runner.Ships.TryGetValue(Towing, out var o) && o.TowedBy == this) o.TowedBy = null;
            if (why != "") Event(why ?? $"Cast off the tow ({NameOf(Towing)})", true);
            Towing = null; _towPassing = false;
            if (_hawser != null) { UnityEngine.Object.Destroy(_hawser.gameObject); _hawser = null; }
        }

        static string NameOf(ObjectBase o) { try { return o.getUIDAndName(); } catch { return "her"; } }
        float DistM(ObjectBase o)
        {
            Vector3 d = ((Component)o).transform.position - ((Component)Unit).transform.position; d.y = 0f;
            return d.magnitude * 67.2f;
        }

        /// <summary>Resistance of the ship in tow (N per (m/s)²): her hull, and more for her yawing at the end of the hawser.</summary>
        float TowedK()
        {
            if (Towing == null || _towPassing) return 0f;
            if (Runner.Ships.TryGetValue(Towing, out var o)) return 1.35f * Mathf.Max(100f, o.P.HullK);
            return 1.35f * Mathf.Max(100f, P.HullK);
        }

        /// <summary>Her speed under sail with the tow added to her hull (R = k v²: the speed falls as the square root).</summary>
        public float TowSpeedFactor()
        {
            float kt = TowedK(); if (kt <= 0f) return 1f;
            float k = Mathf.Max(100f, P.HullK);
            return Mathf.Sqrt(k / (k + kt));
        }

        void TowTick(float dt, double now)
        {
            if (Towing == null) { if (TowedBy != null && (TowedBy.Unit == null || TowedBy.Towing != Unit)) TowedBy = null; return; }
            if (Towing.IsDestroyed || Unit.IsDestroyed) { CastOffTow("The tow is lost"); return; }
            var me = ((Component)Unit).transform; var it = ((Component)Towing).transform;
            float u = Constants.METER_TO_UNITY;
            if (_towPassing)
            {
                if (DistM(Towing) > 500f || Unit._velocityInKnots > 3f) { CastOffTow("Hawser not passed: the ships drew apart"); return; }
                if (now >= _hawserReady) { _towPassing = false; _lastYawTow = me.eulerAngles.y; Event($"The hawser is fast: {NameOf(Towing)} in tow", true); try { Towing.setTelegraph(0); } catch { } }
                return;
            }
            // the ship in tow follows at the end of the hawser, her head toward the tug's stern
            Vector3 stern = me.position - Flat(me.forward) * (0.5f * P.Lwl * u);
            float itL = Runner.Ships.TryGetValue(Towing, out var o) ? o.P.Lwl : P.Lwl;
            Vector3 bowT = it.position + Flat(it.forward) * (0.5f * itL * u);
            Vector3 d = bowT - stern; d.y = 0f;
            float L = HawserM * u;
            if (d.magnitude > L)
            {
                Vector3 newBow = stern + d.normalized * L;
                Vector3 shift = newBow - bowT; shift.y = 0f;
                it.position += shift;
            }
            Vector3 look = stern - it.position; look.y = 0f;
            if (look.sqrMagnitude > 1e-8f)
            {
                float want = Mathf.Atan2(look.x, look.z) * Phys.Deg;
                Vector3 e = it.eulerAngles; it.rotation = Quaternion.Euler(e.x, Mathf.MoveTowardsAngle(e.y, want, 1.0f * dt), e.z);
            }
            // the hawser parts in heavy weather or a sharp sheer
            if (now >= _nextTowCheck)
            {
                _nextTowCheck = now + 10.0;
                int ss = 0; try { ss = Singleton<SeaPower.Environment>.Instance.SeaState; } catch { }
                float yawRate = Mathf.Abs(Mathf.DeltaAngle(_lastYawTow, me.eulerAngles.y)) / 10f; _lastYawTow = me.eulerAngles.y;
                float p = Mathf.Max(0, ss - 5) * 0.03f + Mathf.Max(0f, yawRate - 1.2f) * 0.05f;
                if (UnityEngine.Random.value < p) { CastOffTow($"The hawser has parted! ({NameOf(Towing)} adrift)"); return; }
            }
            DrawHawser(stern, bowT);
        }

        void DrawHawser(Vector3 a, Vector3 c)
        {
            try
            {
                if (_hawser == null)
                {
                    var go = new GameObject($"SailHawser_{Name}"); go.layer = ((Component)Unit).gameObject.layer;
                    _hawser = go.AddComponent<LineRenderer>(); _hawser.positionCount = 12; _hawser.useWorldSpace = true;
                    _hawser.widthMultiplier = 0.25f * Constants.METER_TO_UNITY;
                    Material src = null;
                    foreach (var r in ((Component)Unit).GetComponentsInChildren<MeshRenderer>(true)) if (r.sharedMaterial != null && r.sharedMaterial.HasProperty("_MainTex")) { src = r.sharedMaterial; break; }
                    var m = src != null ? new Material(src) : new Material(Shader.Find("Standard"));
                    var t = new Texture2D(2, 2); for (int i = 0; i < 4; i++) t.SetPixel(i % 2, i / 2, new Color(0.30f, 0.25f, 0.17f)); t.Apply(); m.mainTexture = t;
                    _hawser.sharedMaterial = m;
                }
                float u = Constants.METER_TO_UNITY;
                a.y += 2.5f * u; c.y += 2.0f * u;
                float sag = 4.5f * u;                                     // the bight dips into the sea
                for (int k = 0; k < _hawser.positionCount; k++)
                {
                    float t = k / (float)(_hawser.positionCount - 1);
                    Vector3 q = Vector3.Lerp(a, c, t); q.y -= sag * 4f * t * (1 - t);
                    _hawser.SetPosition(k, q);
                }
            }
            catch { }
        }

        double _nextTowAi;
        /// <summary>
        /// The AI tows its dismasted ships and its prizes, never with an enemy near. Priority: no enemy within 4 km of her
        /// or of the friend; her own rig and hull sound; the nearest helpless friend first; one tug per friend. If the friend
        /// is farther than 400 m she stands toward her (up to 6 km), shortens sail as she comes up, heaves to within 400 m
        /// and passes the hawser.
        /// </summary>
        void TowAi(double now)
        {
            if (Unit._taskforce == Globals._playerTaskforce) { if (TowApproach != null) EndApproach(null); return; }
            if (TowApproach != null) { ApproachTick(now); return; }
            if (now < _nextTowAi) return;
            _nextTowAi = now + 30.0;
            float enemy = NearestEnemyM();
            if (Towing != null) { if (enemy < 2500f) CastOffTow("Enemy close: tow cast off"); return; }
            if (enemy < 4000f || Anchored || Aground || MastsLost > 0 || HullHarm() > 0.4f || Job != BoatJob.None) return;
            SailShip best = null; float bd = float.MaxValue;
            foreach (var kv in Runner.Ships)
            {
                var o = kv.Value; if (o == this || o.Unit == null || o.Unit.IsDestroyed || o.TowedBy != null) continue;
                if (o.Unit._taskforce != Unit._taskforce || o.Anchored || o.Aground) continue;
                bool helpless = o.MastsLost >= 2 || o.Hands < 0.2f;
                if (!helpless) continue;
                bool claimed = false;
                foreach (var kv2 in Runner.Ships) if (kv2.Value != this && (kv2.Value.TowApproach == o.Unit || kv2.Value.Towing == o.Unit)) { claimed = true; break; }
                if (claimed || o.NearestEnemyM() < 4000f) continue;
                float d = DistM(o.Unit);
                if (d < bd) { bd = d; best = o; }
            }
            if (best == null || bd > 6000f) return;
            if (bd <= 400f && Unit._velocityInKnots <= 2.5f) { TakeInTow(best.Unit); return; }
            TowApproach = best.Unit; _approachStart = now; _nextApproachCmd = 0; _approachCrs = float.NaN;
            Event($"Standing toward {NameOf(best.Unit)} to take her in tow ({bd:0} m)", true);
        }

        void EndApproach(string why)
        {
            if (why != null) Event(why, true);
            TowApproach = null; _approachCrs = float.NaN;
        }

        void ApproachTick(double now)
        {
            if (now < _nextApproachCmd) return;
            _nextApproachCmd = now + 5.0;
            var o = TowApproach;
            SailShip os = null;
            if (o == null || o.IsDestroyed || !Runner.Ships.TryGetValue(o, out os) || os.TowedBy != null || os.Anchored || os.Aground) { EndApproach("Tow given up: she cannot be taken in tow now"); return; }
            if (Anchored || Aground || MastsLost > 0 || Towing != null) { EndApproach(null); return; }
            if (NearestEnemyM() < 3000f || os.NearestEnemyM() < 3000f) { EndApproach("Enemy close: tow given up"); SetTel(4); return; }
            if (now - _approachStart > 2700.0) { EndApproach($"Could not come up with {NameOf(o)}: tow given up"); return; }
            float d = DistM(o);
            float v = Unit._velocityInKnots;
            if (d <= 400f)
            {
                SetTel(0);
                if (v <= 2.5f) { EndApproach(null); TakeInTow(o); }
                return;
            }
            // stand toward a point just ahead of her bow, where the hawser will be passed
            var me = ((Component)Unit).transform.position; var it = ((Component)o).transform;
            float u = Constants.METER_TO_UNITY;
            Vector3 aim = it.position + Flat(it.forward) * ((0.5f * os.P.Lwl + 150f) * u);
            Vector3 dv = aim - me; dv.y = 0f;
            if (d < 900f) { dv = it.position - me; dv.y = 0f; }
            float crs = (Mathf.Atan2(dv.x, dv.z) * Phys.Deg + 360f) % 360f;
            if (float.IsNaN(_approachCrs) || Mathf.Abs(Mathf.DeltaAngle(crs, _approachCrs)) > 3f || !(Vessel?.CourseCommand.Value is SetCourse))
            {
                _approachCrs = crs;
                try { if (Vessel != null) Vessel.CourseCommand.Value = new SetCourse(crs); } catch (Exception e) { Plugin.Log("tow approach course: " + e.Message); }
            }
            SetTel(d > 2000f ? 4 : d > 900f ? 2 : 1);
        }

        void SetTel(int t) { try { if (Unit.getTelegraph() != t) Unit.setTelegraph(t); } catch { } }

        public string TowStatus()
        {
            if (Towing != null) return _towPassing ? $"passing a hawser to {NameOf(Towing)}" : $"towing {NameOf(Towing)}";
            if (TowedBy != null) return $"in tow of {TowedBy.Name}";
            if (TowApproach != null) return $"standing toward {NameOf(TowApproach)} to take her in tow";
            return null;
        }
    }
}
