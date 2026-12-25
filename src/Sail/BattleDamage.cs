using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// Battle damage to a sailing ship's rig. Hull, flooding, fires below deck and sinking stay with the game; here:
    /// masts and canvas hit by shells, bombs and missiles (masts carried away, holed or burning sails), the wreckage
    /// dragging alongside until it is cut away, a damaged hull that slows the sail handling and floods away the
    /// stability, an auxiliary engine put out of action.
    /// </summary>
    internal static class BattleDamage
    {
        static AccessTools.FieldRef<Blastzone, AmmunitionParameters> _ap;
        static AccessTools.FieldRef<Blastzone, float> _fuel;
        static AccessTools.FieldRef<Blastzone, Vector3> _blastPos;
        static readonly ConditionalWeakTable<Blastzone, HashSet<ObjectBase>> Seen = new ConditionalWeakTable<Blastzone, HashSet<ObjectBase>>();

        public static void Install(Harmony h)
        {
            try
            {
                _ap = AccessTools.FieldRefAccess<Blastzone, AmmunitionParameters>("_ap");
                _fuel = AccessTools.FieldRefAccess<Blastzone, float>("_remainingFuelPercent");
                _blastPos = AccessTools.FieldRefAccess<Blastzone, Vector3>("_blastPosition");
                var m = AccessTools.Method(typeof(Blastzone), "OnHitUnit");
                if (m != null) h.Patch(m, postfix: new HarmonyMethod(typeof(BattleDamage), nameof(HitPost)));
                Plugin.Log("battle damage: hooked Blastzone.OnHitUnit");
            }
            catch (Exception e) { Plugin.Log("battle damage not installed: " + e.Message); }
        }

        static void HitPost(Blastzone __instance, ObjectBase hitObject, Vector3 hitPoint)
        {
            try
            {
                if (hitObject == null || !Runner.Ships.TryGetValue(hitObject, out var s)) return;
                var seen = Seen.GetOrCreateValue(__instance);
                if (!seen.Add(hitObject)) return;                         // one blast, one hit per ship
                var ap = _ap(__instance); if (ap == null) return;
                float power = Mathf.Max(0f, ap._warheadPower * Mathf.Max(0.1f, ap._damageMultiplier));
                bool fuel = ap._fuelMassInKg > 1f && _fuel(__instance) > 0.05f;
                bool he = ap._warheadType == AmmunitionParameters.WarheadType.HighExplosive || ap._warheadType == AmmunitionParameters.WarheadType.Fragmentation
                       || ap._warheadType == AmmunitionParameters.WarheadType.Cluster || ap._warheadType == AmmunitionParameters.WarheadType.HEAT;
                Vector3 at = hitPoint.sqrMagnitude > 1e-8f ? hitPoint : _blastPos(__instance);
                float radiusM = Mathf.Max(0f, __instance._impactSizeUnity) * 67.2f;
                string an = (ap._ammunitionFileName ?? "").ToLowerInvariant();
                try { s.BoatsUnderFire(an.Contains("grape") || an.Contains("canister")); } catch { }
                s.TakeHit(at, power, he, fuel, radiusM, ap._ammunitionFileName ?? "");
            }
            catch (Exception e) { Plugin.Log("battle damage: " + e.Message); }
        }
    }

    internal partial class SailShip
    {
        readonly Dictionary<string, float> _mastDamage = new Dictionary<string, float>();
        readonly Dictionary<string, double> _wreckUntil = new Dictionary<string, double>();
        class RigFire { public string Mast; public float Z; public double Start, End; public GameObject Fx; }
        readonly List<RigFire> _fires = new List<RigFire>();
        bool _engineOut;

        const float UNIT = 67.2f;     // metres per game unit

        public void TakeHit(Vector3 world, float power, bool he, bool fuel, float radiusM, string what)
        {
            if (Capsized || RigDown || P.MastPos.Count == 0) return;
            var tr = ((Component)Unit).transform;
            Vector3 l = tr.InverseTransformPoint(world) * UNIT;            // metres: x starboard, y up from the waterline, z forward
            if (l.y < P.DeckHeight - 0.5f) return;                          // below the deck: the game's damage model
            double now = GameTime.missionElapsedTime;
            foreach (var kv in P.MastPos)
            {
                string mast = kv.Key; float mz = kv.Value.x, top = kv.Value.y;
                if (l.y > top + 2f) continue;
                float reach = 4f + radiusM;
                float dist = Mathf.Sqrt((l.z - mz) * (l.z - mz) + l.x * l.x);
                if (dist > reach) continue;
                float prox = 1f - dist / reach;
                bool standing = !_lostMasts.Contains(mast);
                // canvas holed near the hit
                foreach (var g in P.Groups)
                {
                    if (!g.Masts.ContainsKey(mast) || g.Lost.Contains(mast) || g.State < 0.3f || Mathf.Abs(g.Z - l.y) > 9f) continue;
                    g.Holes = Mathf.Min(0.95f, g.Holes + Mathf.Min(0.5f, 0.06f + 0.12f * power * prox));
                    if (g.Holes > 0.8f && !g.Torn) { g.Torn = true; g.State = 0f; g.Active = false; Event($"Sails shot away: {g.Name}", true); }
                }
                if (!standing) continue;
                float d0 = _mastDamage.TryGetValue(mast, out var dd) ? dd : 0f;
                float d1 = d0 + power * prox / Mathf.Max(0.5f, P.MastStrength);
                _mastDamage[mast] = d1;
                Plugin.Log($"{Name}: hit by {what} at {l.y:0.0} m, {dist:0.0} m from the {mast} (power {power:0.0}, mast damage {d0:0.00} -> {d1:0.00})");
                if (d1 >= 1f) Dismast(mast, $"shot away at {l.y:0} m", l.y);
                else if (d0 < 0.4f && d1 >= 0.4f) Event($"The {mast} is badly damaged", true);
                // fire in the rig
                if ((fuel || (he && power > 1.5f)) && Rnd.NextDouble() < (fuel ? 0.6 : 0.15 + 0.03 * power))
                    StartFire(mast, l.y, now);
            }
        }

        /// <summary>Carries a mast away from a height up (all of it when struck low), with the wreckage alongside.</summary>
        public void Dismast(string mast, string why, float fromZ = 0f)
        {
            foreach (var h in P.Groups)
                if (h.Masts.ContainsKey(mast) && (fromZ < P.DeckHeight + 8f || h.Z >= fromZ - 4f)) h.Lost.Add(mast);
            _lostMasts.Add(mast.ToLowerInvariant());
            _wreckUntil[mast.ToLowerInvariant()] = GameTime.missionElapsedTime + 300.0 + Rnd.NextDouble() * 300.0;
            Event($"Dismasted: {mast} carried away ({why}); wreckage alongside", true);
        }

        void StartFire(string mast, float z, double now)
        {
            if (_fires.Exists(f => f.Mast == mast)) return;
            var f = new RigFire { Mast = mast, Z = z, Start = now, End = now + 120.0 + Rnd.NextDouble() * 120.0 };
            try
            {
                var eff = Unit._obp?._moderateFireEffect ?? Unit._obp?._smallFireEffect;
                if (eff != null && P.MastPos.TryGetValue(mast, out var mp))
                {
                    var tr = ((Component)Unit).transform;
                    f.Fx = Singleton<EffectsManager>.Instance.spawnEffect(new EffectParameters(eff, tr, tr.TransformPoint(new Vector3(0f, z / UNIT, mp.x / UNIT))));
                }
            }
            catch (Exception e) { Plugin.Log("rig fire effect: " + e.Message); }
            _fires.Add(f);
            Event($"Fire in the rigging of the {mast}", true);
        }

        /// <summary>Per frame: fires climbing the rig, wreckage cut away, engine out of action.</summary>
        // ---------------------------------------------------------------- systems of the unit that stand for masts and rigging
        // A system whose SystemName ends in "Mast_<mast>" (e.g. BEL_Mast_fore) is that mast in the damage control window:
        // shot through by the game, the mast goes by the board; carried away by Sail, the system is destroyed and stays so.
        // On a ship with no engine (EnginePowerKW=0) the power system is her running rigging: its damage slows her.
        List<(BaseSystem s, string mast)> _mastSys; BaseSystem _rigSys, _crewSys; double _nextSys;
        static System.Reflection.FieldInfo _maxIntF, _maxIntF2 = HarmonyLib.AccessTools.Field(typeof(BaseSystem), "_maxIntegrity");
        readonly Dictionary<string, float> _mastSynced = new Dictionary<string, float>();

        void FindSystems()
        {
            _mastSys = new List<(BaseSystem, string)>();
            try
            {
                foreach (var s in Unit._obp._systems)
                {
                    string n = (s._systemName ?? "").ToLowerInvariant(); int i = n.LastIndexOf("mast_");
                    if (i >= 0) _mastSys.Add((s, n.Substring(i + 5)));
                    else if (n.EndsWith("crew")) _crewSys = s;
                }
                if (P.EnginePowerKW <= 0f && Unit is Vessel v) _rigSys = v._powerSystemInUse;
                if (_mastSys.Count > 0 || _rigSys != null) Plugin.Log($"{Name}: {_mastSys.Count} mast systems{(_rigSys != null ? ", running rigging = " + _rigSys.DisplayName.Value : "")}");
            }
            catch (Exception e) { Plugin.Log($"{Name}: systems: {e.Message}"); }
        }

        string _crewLabel;

        void SyncSystems(double now)
        {
            if (now < _nextSys) return;
            _nextSys = now + 1.0;
            if (_mastSys == null) FindSystems();
            // the crew: "Crew 430/650" in the damage control window, its bar showing the men fit for duty (kept by Sail:
            // shot does not damage it, damage control does not cure it)
            if (_crewSys != null)
            {
                try
                {
                    int alive = Complement - Casualties;
                    if (_crewLabel == null) _crewLabel = _crewSys.DisplayName.Value;
                    string label = $"{_crewLabel} {alive}/{Complement}";
                    if (_crewSys.DisplayName.Value != label) { _crewSys.DisplayName.Value = label; _crewSys.damageSummary.Description = label; }
                    _maxIntF ??= HarmonyLib.AccessTools.Field(typeof(BaseSystem), "_maxIntegrity");
                    float max = _maxIntF != null ? (float)_maxIntF.GetValue(_crewSys) : 100f;
                    float want = max * Mathf.Max(0.001f, Hands);
                    if (Mathf.Abs(_crewSys.CurrentIntegrity - want) > 0.01f) _crewSys.CurrentIntegrity = want;
                    if (_crewSys.Inoperable.Value && Hands > 0.05f) { _crewSys.Inoperable.Value = false; _crewSys.IsOn.Value = true; }
                }
                catch { }
            }
            foreach (var (s, m) in _mastSys)
            {
                try
                {
                    if (_lostMasts.Contains(m)) { if (!s.IsDestroyed || !s.Inoperable.Value) s.Destroy(); continue; }
                    if (s.IsDestroyed) { Dismast(m, "shot through below the deck"); continue; }
                    // one game: the mast's system and Sail's damage to that mast are the same thing. A hit on the rig wounds
                    // the system; damage control fishing the mast heals Sail's damage too.
                    float max = _maxIntF2 != null ? (float)_maxIntF2.GetValue(s) : 100f;
                    float sysHarm = Mathf.Clamp01(1f - s.CurrentIntegrity / Mathf.Max(1e-3f, max));
                    float harm = _mastDamage.TryGetValue(m, out var hd) ? hd : 0f;
                    if (_mastSynced.TryGetValue(m, out var last) && Mathf.Abs(sysHarm - last) > 0.005f && sysHarm < harm) harm = sysHarm;   // repaired
                    else if (harm > sysHarm + 0.005f) s.CurrentIntegrity = max * (1f - Mathf.Min(0.99f, harm));                      // hit in the rig
                    if (sysHarm > harm) harm = sysHarm;                                                                             // hit at the foot
                    _mastDamage[m] = Mathf.Min(0.99f, harm);
                    _mastSynced[m] = Mathf.Clamp01(1f - s.CurrentIntegrity / Mathf.Max(1e-3f, max));
                    // a mast whose system is out of action cannot carry sail until the damage control party has it fished
                    bool off = s.Inoperable.Value;
                    bool was = false; foreach (var g in P.Groups) if (g.Disabled.Contains(m)) was = true;
                    if (off != was)
                    {
                        foreach (var g in P.Groups) { if (off) g.Disabled.Add(m); else g.Disabled.Remove(m); }
                        Event(off ? $"The {m} is wounded: her canvas cannot be worked until the mast is fished" : $"The {m} is fished: sail can be set on it again", true);
                    }
                }
                catch { }
            }
        }

        /// <summary>What the damage to the running rigging leaves of her speed (1 when sound or not modelled).</summary>
        public float RigFactor
        {
            get
            {
                try
                {
                    if (_rigSys == null) return 1f;
                    if (_rigSys.Inoperable.Value) return 0.3f;
                    switch (_rigSys.CurrentDamageType)
                    {
                        case DamageValues.DamageType.Light: return 0.9f;
                        case DamageValues.DamageType.Medium: return 0.75f;
                        case DamageValues.DamageType.Severe: return 0.5f;
                        case DamageValues.DamageType.Destroyed: return 0.3f;
                        default: return 1f;
                    }
                }
                catch { return 1f; }
            }
        }

        void BattleTick(float dt, double now)
        {
            SyncSystems(now);
            for (int i = _fires.Count - 1; i >= 0; i--)
            {
                var f = _fires[i];
                float front = f.Z + 0.08f * (float)(now - f.Start);           // the fire climbs about 5 m a minute
                foreach (var g in P.Groups)
                {
                    if (!g.Masts.ContainsKey(f.Mast) || g.Torn || g.Lost.Contains(f.Mast)) continue;
                    if (g.Z < f.Z - 3f || g.Z > front) continue;
                    g.Holes = Mathf.Min(0.95f, g.Holes + 0.02f * dt);
                    if (g.Holes > 0.8f) { g.Torn = true; g.State = 0f; g.Active = false; Event($"Sails burnt: {g.Name}", true); }
                }
                if (now >= f.End)
                {
                    if (f.Fx != null) UnityEngine.Object.Destroy(f.Fx);
                    _fires.RemoveAt(i);
                    Event($"Fire in the rigging of the {f.Mast} put out", false);
                }
            }
            var done = new List<string>();
            foreach (var kv in _wreckUntil) if (now >= kv.Value) done.Add(kv.Key);
            foreach (var m in done) { _wreckUntil.Remove(m); Event($"Wreckage of the {m} cut away", false); }
            if (!_engineOut)
            {
                try
                {
                    var ps = Unit._powerSystemInUse;
                    if (ps != null && ps.CurrentDamageType >= DamageValues.DamageType.Severe)
                    {
                        _engineOut = true;
                        if (EngineOn) { EngineOn = false; ApplySpeed(); }
                        Event(P.EnginePowerKW > 0f ? "Auxiliary engine out of action" : "Running rigging cut to pieces: she can hardly work her sails", true);
                    }
                }
                catch { }
            }
        }

        bool WreckAlongside(string mast) => _wreckUntil.TryGetValue(mast, out var t) && GameTime.missionElapsedTime < t;
        float WreckDragKn() { float k = 0f; foreach (var kv in _wreckUntil) if (GameTime.missionElapsedTime < kv.Value) k += 2.5f; return k; }
        float WreckYaw()
        {
            float y = 0f;
            foreach (var kv in _wreckUntil)
                if (GameTime.missionElapsedTime < kv.Value) y += 6f * (P.WreckSide.TryGetValue(kv.Key, out var sd) ? sd : 1f);
            return y;
        }
        // ---------------------------------------------------------------- the crew
        public int Casualties; int _crewNote;
        public int Complement => P.Complement > 0 ? P.Complement : Mathf.Max(20, (int)(P.DispT * 0.25f));
        /// <summary>1 = the whole crew fit for duty, 0 = nobody left.</summary>
        /// <summary>Share of her complement aboard and fit to work her and her guns (not the dead and wounded, not the boats' crews away).</summary>
        public float Hands => Mathf.Clamp01(1f - (Casualties + MenAway + Abandoned) / (float)Complement);
        /// <summary>0.5.11: men who have left the ship for good (a fireship whose train is lit): not casualties, not aboard.</summary>
        public int Abandoned;
        public void CrewAway(string why)
        {
            Abandoned = Mathf.Max(0, Complement - Casualties - MenAway);
            Event($"Her crew has left her ({why})", true);
            Plugin.Log($"{Name}: crew away ({why}), {Abandoned} men");
        }
        /// <summary>Share of her complement killed and wounded (or taken off her): what weighs on her will to fight.</summary>
        public float Losses => Mathf.Clamp01(Casualties / (float)Complement);

        public int MastsLost => _lostMasts.Count;
        public int Alive => Complement - Casualties;
        /// <summary>Men leaving the ship alive (boarders crossing over, a prize crew): no longer aboard to work her.</summary>
        public void Detach(int men) { Casualties = Mathf.Clamp(Casualties + Mathf.Max(0, men), 0, Complement); }
        /// <summary>Men coming back aboard (boarders returning).</summary>
        public void Rejoin(int men) { Casualties = Mathf.Clamp(Casualties - Mathf.Max(0, men), 0, Complement); }

        /// <summary>
        /// She has changed hands (struck her colours, or boarded and taken): her own people are prisoners, and only the
        /// men put aboard her work her - none at all when she has just struck. With fewer than a fifth of her complement she
        /// cannot carry sail; with none she drifts with her canvas in.
        /// </summary>
        public void SetPrizeCrew(int men, string why)
        {
            men = Mathf.Clamp(men, 0, Complement);
            Casualties = Complement - men; _crewNote = 3;
            bool few = men < Mathf.Max(1, Complement / 5);
            if (few != SailsFurled) ToggleSails();
            Event(men > 0 ? $"Prize crew of {men} aboard ({why})" : $"Colours struck ({why}): her crew are prisoners", true);
        }

        /// <summary>Men killed and wounded by a hit (grape and canister above all, splinters from round shot).</summary>
        public void CrewHit(int men, string what)
        {
            if (men <= 0) return;
            Casualties = Mathf.Min(Complement, Casualties + men);
            float lost = Losses;
            int step = lost >= 0.5f ? 3 : lost >= 0.25f ? 2 : lost >= 0.1f ? 1 : 0;
            if (step > _crewNote)
            {
                _crewNote = step;
                Event(step == 3 ? $"Half the crew is down: {Casualties} killed and wounded" : step == 2 ? $"Heavy casualties: {Casualties} killed and wounded" : $"Casualties on deck: {Casualties} killed and wounded", true);
            }
            Plugin.Log($"{Name}: {men} men down ({what}), {Casualties}/{Complement}");
        }

        /// <summary>0 (sound) .. 1 (wrecked): the hull's integrity as the game reports it.</summary>
        float HullHarm()
        {
            try { var c = Unit.Compartments; return c == null ? 0f : Mathf.Clamp01(1f - c.IntegrityPercentage / 100f); } catch { return 0f; }
        }
        float GameFlood()
        {
            try { var c = Unit.Compartments; return c == null ? 0f : Mathf.Clamp01(c.FloodingPercentage / 100f); } catch { return 0f; }
        }
    }
}
