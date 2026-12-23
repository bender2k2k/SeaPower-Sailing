using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// Running aground. When the water under her bow or her middle is shallower than her draught, she takes the ground:
    /// she stops where she is (no way, no leeway, no anchor to ride to), is damaged by the shock (more the faster she
    /// was going), and the sea pounds her on the bottom: the heavier the sea, the faster she breaks up. In a flat calm she
    /// sits there undamaged. Profile key: GroundPoundPower (power of a pounding at sea state 6, every 15 s; default 1.6,
    /// a 12-pounder ball is 1).
    /// </summary>
    internal partial class SailShip
    {
        public bool Aground;
        GeoPosition _groundGeo; float _groundYaw; int _shoal; double _nextGroundCheck, _nextPound;

        void GroundCheck(double now)
        {
            if (Aground || now < _nextGroundCheck || now < 5.0) return;
            _nextGroundCheck = now + 1.0;
            var tr = ((Component)Unit).transform;
            float u = Constants.METER_TO_UNITY;
            Vector3 fwd = Flat(tr.forward);
            float dMid = DepthM(), dBow = 9999f;
            try { dBow = Mathf.Max(0f, -TerrainUtils.GetHeightAt(Unit.getGeoPosition().OffsetByGridVector(fwd * (0.42f * P.Lwl * u))) * 67.200066f); } catch { }
            if (dMid <= 0.01f && dBow <= 0.01f) return;                       // no depth data here
            float d = Mathf.Min(dMid, dBow);
            if (d >= P.Draft * 0.95f) { _shoal = 0; return; }
            if (++_shoal < 2) return;                                         // two soundings in a row
            _shoal = 0;
            Aground = true;
            _groundGeo = Unit.getGeoPosition(); _groundYaw = tr.eulerAngles.y;
            float v = Mathf.Max(0f, Unit._velocityInKnots);
            Event($"She has run aground in {d:0.0} m of water{(v > 1f ? $" at {v:0} kn" : "")}!", true);
            if (v > 1f) Pound(0.35f * Mathf.Pow(v, 1.5f), dBow < dMid, "running aground");
            _nextPound = now + 15.0;
        }

        /// <summary>Aground: held where she struck; the sea works her on the bottom.</summary>
        bool GroundTick(float dt, double now)
        {
            if (!Aground) return false;
            var tr = ((Component)Unit).transform;
            Vector3 pos = _groundGeo.ToUnity();
            Vector3 p = tr.position; p.x = pos.x; p.z = pos.z; tr.position = p;
            Vector3 e = tr.eulerAngles; tr.rotation = Quaternion.Euler(e.x, _groundYaw, e.z);
            if (now >= _nextPound)
            {
                _nextPound = now + 15.0;
                int ss = 0; try { ss = Singleton<SeaPower.Environment>.Instance.SeaState; } catch { }
                if (ss >= 2)
                {
                    float pw = P.GroundPoundPower * Mathf.Pow(ss / 6f, 1.6f);
                    Pound(pw, UnityEngine.Random.value < 0.5f, "pounding on the bottom");
                }
            }
            return true;
        }

        /// <summary>A blow on her bottom, through the game's own damage (flooding, systems), like a collision.</summary>
        void Pound(float power, bool forward, string what)
        {
            if (power < 0.2f || Unit == null || Unit.IsDestroyed) return;
            try
            {
                var tr = ((Component)Unit).transform;
                float u = Constants.METER_TO_UNITY;
                Vector3 at = tr.position + Flat(tr.forward) * ((forward ? 0.3f : -0.1f) * P.Lwl * u) + Vector3.down * (0.8f * P.Draft * u);
                var size = power < 1f ? AmmunitionParameters.ImpactSize.Small : power < 3f ? AmmunitionParameters.ImpactSize.SemiSmall : AmmunitionParameters.ImpactSize.Medium;
                var ap = new AmmunitionParameters
                {
                    _type = Ammunition.Type.Missile,
                    _warheadType = AmmunitionParameters.WarheadType.HighExplosive,
                    _warheadPower = power,
                    _warheadDudPower = power,
                    _damageMultiplier = 1f,
                    _impactSize = size,
                    _impactSizeUnity = 3f * u,
                    _penetration = AmmunitionParameters.Penetration.Always,
                    _addFire = 0,
                };
                try { ap._displayedName = what; } catch { }
                Vector3 dir = Vector3.up;
                var bz = new Blastzone(ap, at - dir * (3f * u), dir, Unit);
                bz._isSecondaryExplosion = true;
                bz.CreateExplosion(Unit);
                Plugin.Log($"{Name}: {what}, power {power:0.0}");
            }
            catch (Exception e) { Plugin.Log($"{Name}: pounding: {e.Message}"); }
        }
    }

    /// <summary>Anchored=True in a unit's section of the mission: she starts the mission riding to her anchor.</summary>
    internal static class MissionAnchors
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ObjectBase, object> Units = new System.Runtime.CompilerServices.ConditionalWeakTable<ObjectBase, object>();

        public static void Install(Harmony h)
        {
            try
            {
                var m = AccessTools.Method(typeof(SceneCreator), "SetAdditionalParameters");
                if (m != null) { h.Patch(m, postfix: new HarmonyMethod(typeof(MissionAnchors), nameof(Post))); Plugin.Log("mission key Anchored hooked"); }
                else Plugin.Log("mission key Anchored: SetAdditionalParameters not found");
            }
            catch (Exception e) { Plugin.Log("mission anchors: " + e.Message); }
        }

        static void Post(IniHandler ini, ObjectBase unit, SharedUnitData unitData)
        {
            try
            {
                if (ini == null || unit == null || unitData == null) return;
                string key = unitData._pvKey;
                if (!string.IsNullOrEmpty(key) && ini.readValue(key, "Anchored", defaultValue: false))
                {
                    Units.Remove(unit); Units.Add(unit, null);
                    Plugin.Log($"mission: {key} starts at anchor");
                }
            }
            catch (Exception e) { Plugin.Log("mission anchors: " + e.Message); }
        }

        public static bool StartsAnchored(ObjectBase o) => o != null && Units.TryGetValue(o, out _);
    }
}
