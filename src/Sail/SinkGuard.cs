using System;
using System.Diagnostics;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// 0.5.8 (26/11/2026, Leander sunk at 100 % integrity and 0.1 % flooding when the time compression was raised):
    /// the game's own per-frame check in Compartments sinks a ship when the hull pitches past 8 degrees with any compartment
    /// flooded beyond "minor", or rolls past 70 degrees. At high time compression its buoyancy springs integrate over long
    /// steps and the hull can spike for a frame (the game itself zeroes the roll and pitch above 100x, but not below).
    /// For a sailing ship that is sound (integrity >= 90 %, flooding below 5 %, not capsized by Sail) that one-frame spike is
    /// not a sinking: the call from the game's check is refused, the hull is set upright and the case is logged.
    /// Sinkings ordered by anyone else (Sail's capsize, a magazine, Sinking Variety, ramming) go through unchanged; and if
    /// the check keeps firing for 20 s of game time the ship really is in trouble and is let go.
    /// </summary>
    internal static class SinkGuard
    {
        static double _firstBlock = -1; static ObjectBase _firstUnit; static int _count;

        public static void Install(Harmony h)
        {
            var m = AccessTools.Method(typeof(Compartments), "Sink");
            if (m == null) { Plugin.Log("SinkGuard: Compartments.Sink not found"); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(SinkGuard), nameof(Pre)));
        }

        static bool FromGameCheck()
        {
            var st = new StackTrace(false);
            for (int i = 1; i < st.FrameCount; i++)
            {
                var mb = st.GetFrame(i)?.GetMethod(); if (mb == null) continue;
                var t = mb.DeclaringType;
                if (t == typeof(SinkGuard)) continue;
                if (mb.Name == "Sink" || mb.Name.Contains("Sink_Patch") || (t == null && mb.Name.Contains("Sink"))) continue;
                return t == typeof(Compartments);
            }
            return false;
        }

        static bool Pre(Compartments __instance, bool maxFlood)
        {
            try
            {
                if (!Plugin.SinkGuardOn.Value || maxFlood || __instance == null || __instance._isSinking) return true;
                var u = __instance._baseObject;
                if (u == null || u.IsDestroyed || !Runner.Ships.TryGetValue(u, out var s) || s.Capsized) return true;
                float flood = __instance.FloodingPercentage, integ = __instance.IntegrityPercentage;
                if (!FromGameCheck()) return true;
                float roll0 = Mathf.DeltaAngle(0f, ((Component)u).transform.localEulerAngles.z);
                // 0.5.10 (27/11, the Confiance sunk by the Kent's 18-pounders at 4.5 % flooding and 97 % integrity): the game's
                // other check sinks any ship pitching past 8 deg with one compartment flooded beyond "minor" - a couple of shot
                // holes in the bow. A wooden sailing ship did not go down like that: for the pitch case she is held up until the
                // flooding is really heavy (the game's own 40 % rule and Sail's capsize still sink her).
                bool rollCase = Mathf.Abs(roll0) > 70f;
                if (rollCase) { if (flood >= 5f || integ < 90f) return true; }
                else if (flood >= Plugin.SinkGuardPitchFlood.Value || integ < 25f) return true;
                double now = GameTime.missionElapsedTime;
                if (!ReferenceEquals(_firstUnit, u) || now - _firstBlock > 60.0) { _firstUnit = u; _firstBlock = now; _count = 0; }
                _count++;
                var tr = ((Component)u).transform; Vector3 e = tr.localEulerAngles;
                float pitch = Mathf.DeltaAngle(0f, e.x), roll = Mathf.DeltaAngle(0f, e.z);
                if (now - _firstBlock > 20.0 && (rollCase || flood >= 0.5f * Plugin.SinkGuardPitchFlood.Value))
                {
                    Plugin.Log($"SinkGuard: {s.Name} - the game's sinking check has fired for {now - _firstBlock:0} s ({_count} times): let go (pitch {pitch:0.0}, roll {roll:0.0}, flooding {flood:0.0}%, integrity {integ:0}%)");
                    return true;
                }
                if (_count <= 3 || _count % 50 == 0)
                {
                    string fl = "";
                    try { for (int i = 0; i < __instance._compartmentsCount; i++) fl += $" {__instance._portCompartments[i]._currentFlooding:0.#}/{__instance._starboardCompartments[i]._currentFlooding:0.#}"; } catch { }
                    Plugin.Log($"SinkGuard: {s.Name} - game sinking refused (sound ship): pitch {pitch:0.0} roll {roll:0.0}, flooding {flood:0.00}% integrity {integ:0}%, time x{GameTime.TimeCompression:0}, {u._velocityInKnots:0.0} kn; compartments p/s:{fl}  [#{_count}]");
                }
                tr.localEulerAngles = new Vector3(0f, e.y, 0f);
                try { var rb = ((Component)u).GetComponent<Rigidbody>(); if (rb != null) rb.angularVelocity = Vector3.zero; } catch { }
                return false;
            }
            catch (Exception ex) { Plugin.Log("SinkGuard: " + ex.Message); return true; }
        }
    }
}
