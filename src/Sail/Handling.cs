using System;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// How a ship under sail answers the wind and the helm, from her own data:
    ///  - leeway: the side force of her sails (and the windage of hull and top hamper) is met by the lateral resistance of
    ///    the hull, lift from the leeway angle at speed and plain drag when she has no way on. She slides to leeward by
    ///    the lateral speed that balances them: a few degrees running free, up to a point and more close-hauled.
    ///    Profile keys: LateralArea (m2, default 0.85 LWL x draught), HullLift (lift per radian of leeway, default 0.6;
    ///    an 18th-century hull ~0.45, a deep modern keel ~1), Windage (m2 of hull and top hamper side-on, default 6 x LWL).
    ///  - helm: her rate of turn is limited by her speed and length (TurningCircle, in ship lengths, default 4.5): a long
    ///    ship turns more slowly than a short one at the same speed. Luffing up comes a little easier than bearing away;
    ///    tacking, the hands at the braces help her round. Under engine the game's own turning is left alone.
    /// </summary>
    internal partial class SailShip
    {
        public float LeewayDeg; float _latMs;

        void Leeway(float dt)
        {
            var tr = ((Component)Unit).transform;
            float v = Mathf.Max(0f, Unit._velocityInKnots) * Phys.KN, tws = TwsKn * Phys.KN;
            Phys.Apparent(tws, Twa, v, out float aws, out float awa);
            float fy = 0f;
            if (!SailsFurled) Phys.Forces(P, On(), aws, awa, Phi, out _, out fy, out _);
            float wind = P.Windage > 0f ? P.Windage : 6f * P.Lwl;
            fy += 0.5f * Phys.RhoAir * aws * aws * wind * 0.9f * Mathf.Sin(awa * Phys.Rad);
            float alat = P.LateralArea > 0f ? P.LateralArea : 0.85f * P.Lwl * P.Draft;
            // fy = 1/2 rho A (CLa v u + Cd u^2)  ->  u
            float a = 0.5f * 1025f * alat * 1.0f, b = 0.5f * 1025f * alat * P.HullLift * v;
            float u = fy <= 0f ? 0f : (-b + Mathf.Sqrt(b * b + 4f * a * fy)) / (2f * a);
            u = Mathf.Min(u, 3f);
            _latMs += (u - _latMs) * Mathf.Clamp01(dt / 12f);           // the hull's inertia athwartships
            LeewayDeg = v > 0.3f ? Mathf.Atan2(_latMs, v) * Phys.Deg : 90f;
            if (_latMs < 1e-3f) return;
            Vector3 right = tr.right; right.y = 0f; right.Normalize();
            float toLee = WindSide > 0 ? -1f : 1f;                     // wind on the starboard side: she goes to port
            tr.position += right * (toLee * _latMs * dt * Constants.METER_TO_UNITY);
        }

        /// <summary>The fastest she turns now (degrees per second), luffing (toward the wind) or bearing away.</summary>
        public float MaxTurnRate(bool luffing)
        {
            float v = Mathf.Max(0f, Unit._velocityInKnots) * Phys.KN;
            float r = 2f / Mathf.Max(2f, P.TurningCircle) * v / Mathf.Max(10f, P.Lwl) * Phys.Deg;
            r *= luffing ? 1.1f : 0.9f;
            if (Man == Manoeuvre.Wearing) r *= 1.25f;
            if (Man == Manoeuvre.Tacking) r = Mathf.Max(r * 1.6f, 0.9f);     // tacking: the helm hard over, headsails backed and the yards swung: she comes round even with little way
            r /= Mathf.Clamp(CrewFactor, 0.8f, 2.0f) * 0.5f + 0.5f;      // a weak or green crew works her round slower
            if (Towing != null) r *= 0.55f;                               // a ship in tow astern: she turns wide and slowly
            return Mathf.Max(0.25f, r);
        }
    }

    /// <summary>Caps the game's rate of turn of a ship under sail at what her length and speed allow (Handling.cs).</summary>
    internal static class Helm
    {
        static AccessTools.FieldRef<Vessel, Vector3> _pivot;

        public static void Install(Harmony h)
        {
            try
            {
                _pivot = AccessTools.FieldRefAccess<Vessel, Vector3>("_turningPivot");
                var m = AccessTools.Method(typeof(Vessel), "applyRudderThrust");
                h.Patch(m, prefix: new HarmonyMethod(typeof(Helm), nameof(Pre)), postfix: new HarmonyMethod(typeof(Helm), nameof(Post)));
            }
            catch (Exception e) { Plugin.Log("helm patch: " + e.Message); }
        }

        static void Pre(Vessel __instance, out float __state)
        {
            __state = float.NaN;
            try { if (Runner.Ships.ContainsKey(__instance)) __state = ((Component)__instance).transform.eulerAngles.y; } catch { }
        }

        static void Post(Vessel __instance, float __state)
        {
            try
            {
                if (float.IsNaN(__state) || !Runner.Ships.TryGetValue(__instance, out var s) || s.EngineOn || s.Capsized) return;
                var tr = ((Component)__instance).transform;
                float dy = Mathf.DeltaAngle(__state, tr.eulerAngles.y), dt = GameTime.fixedDeltaTime;
                if (dt <= 0f || Mathf.Abs(dy) < 1e-5f) return;
                float windYaw = Mathf.Atan2(s.HelmWindFrom.x, s.HelmWindFrom.z) * Phys.Deg;
                float rel = Mathf.DeltaAngle(windYaw, __state);                 // where the bow is from the wind
                bool luffing = Mathf.Sign(dy) == -Mathf.Sign(rel);               // turning toward the wind
                float max = s.MaxTurnRate(luffing) * dt;
                if (Mathf.Abs(dy) <= max) return;
                float back = dy - Mathf.Sign(dy) * max;
                Vector3 point = tr.position + tr.TransformDirection(_pivot(__instance));
                tr.RotateAround(point, Vector3.up, -back);
            }
            catch { }
        }
    }
}
