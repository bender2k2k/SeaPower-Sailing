using UnityEngine;
using System;
using System.Collections.Generic;

namespace Sail
{
    /// <summary>One group of sails set and furled together (all royals, all courses...). One line of the [Sail] profile.</summary>
    public class SailGroup
    {
        public string Name;
        public float Area;                 // m²
        public float Z;                    // centre of effort above the waterline, m
        public bool Square;                // square sail (true) or fore-and-aft
        public int Order;                  // setting order
        public float MaxWindKn;            // apparent wind beyond which the canvas tears; spars give way beyond 110 %
        public float SetSec;               // time to set with a Trained crew
        public Dictionary<string, float> Masts = new Dictionary<string, float>();   // area per mast (for dismasting)
        public string ObjectPrefix;        // model objects: <prefix>_set / <prefix>_furled
        // state
        public float State;                // 0 furled .. 1 set
        public int Target;                 // 0 / 1
        public bool Active;                // manoeuvre in progress
        public float Rate;
        public bool Torn;
        public double Hold = -1;           // kept furled until this game time (squall)
        public readonly HashSet<string> Lost = new HashSet<string>();
        public readonly HashSet<string> Disabled = new HashSet<string>();   // mast wounded (its system out of action): canvas cannot be worked
        public float Holes;                // 0..1: canvas shot or burnt away (area lost)
        // conditions (studding sails): set only at flank speed, in light winds, off the wind, on the sides that draw
        public bool FlankOnly;             // only when the telegraph is at flank
        public float MaxTrueWindKn;        // only when the true wind is at most this (0: any)
        public float MinTwaDeg;            // only with the true wind at least this far aft (0: any)
        public bool Sided;                 // parts per side (_port / _stbd): both running, the weather side only reaching
        public float SideShare = 1f;       // share of the area drawing (sided: 1 running, 0.5 with one side set)

        public float EffArea
        {
            get { float a = 0f; foreach (var kv in Masts) if (!Lost.Contains(kv.Key) && !Disabled.Contains(kv.Key)) a += kv.Value; return a * (1f - Holes) * SideShare; }
        }
        public bool Usable => !Torn && EffArea > 0.01f;
    }

    /// <summary>One of the ship's boats: a submodel of hers, origin amidships on the keel, bow along +Z.</summary>
    public class BoatSpec
    {
        public string Part = "";                          // the submodel on her deck
        public float L = 8f, B = 2f, D = 0.9f, Draft = 0.3f; // metres; Draft: water she draws afloat, above her keel
        public int On;                                    // she lies in boat n of the list (1..); 0: on her own chocks or in davits
        public bool Motor;
        public float SeatZ = 0.6f, SternZ = 1f;           // height of the stern bench and of the top of the transom
        public List<Vector3> Oars = new List<Vector3>();  // the tholes: x to starboard, y forward, z above the keel
        public int Men => Motor ? 3 : Oars.Count + 1;
    }

    /// <summary>Hull, stability and rig of one sailing ship (the [Sail] profile).</summary>
    public class Profile
    {
        public string Name = "";
        public float DispT = 1000f, Lwl = 50f, Beam = 10f, Draft = 4f;
        public float GM = 1f, AvsDeg = 70f, DownfloodDeg = 40f, HeelLimitDeg = 12f;
        public List<float[]> GzTable;     // (deg, m)
        public float HullK;               // R = k v² (1 + 3 (Fn/Fn0)^6), N/(m/s)²
        public float Fn0 = 0.4f;          // Froude number of the wave-making rise (lower for a full hull)
        public float WaveK = 3f;          // weight of the wave-making rise (more for a heavy hull on her length)
        public float WettedArea, Prismatic, Roughness = 0.0004f, FormFactor = 1.3f;
        public float LateralArea, HullLift = 0.6f, Windage, TurningCircle = 4.5f;   // leeway and helm (Handling.cs)   // hull from her lines (no engine to calibrate)
        public float EnginePowerKW, EngineMaxKn;
        public bool EngineDefaultOn;
        /// <summary>0.5.12: a galley. The oars are her engine (speed and state from the Galleys plugin), the masts can be lowered.</summary>
        public bool Galley;
        public float CloseHauledDeg = 65f; // closest true wind angle the plugin will sail on
        public int Anchors = 2; public float CableM = 200f, AnchorHoldKn = 40f, WeighSec = 90f, SpringSec = 240f, GroundPoundPower = 1.6f;
        // ground tackle (Anchor.cs)
        public List<BoatSpec> BoatList = new List<BoatSpec>(); public float BoatLowerSec = 300f;   // her boats (Boats.cs); none listed: none aboard
        public int Teams = 3;
        public int Complement = 0;          // men on board (0: a quarter of the displacement in tons)
        public float SideInches = 0f;       // thickness of her side at the gun deck, inches (0: Broadside estimates it from the displacement)
        public float RollZeta = 0.08f;
        public float[] TelegraphKnots = { 0f, 3f, 6f, 9f, 12f, 99f };
        public List<SailGroup> Groups = new List<SailGroup>();
        // battle damage: mast positions (m forward of the model origin, top above the waterline), strength, deck height
        public Dictionary<string, Vector2> MastPos = new Dictionary<string, Vector2>();
        public Dictionary<string, float> WreckSide = new Dictionary<string, float>();
        public float MastStrength = 8f;    // warhead power (Harpoon ~12) that brings a mast down with a hit at its foot
        public float DeckHeight = 4f;      // m above the waterline: hits below are left to the game

        public float Mass => DispT * 1000f;

        public float Gz(float phiRad)
        {
            float d = Math.Abs(phiRad) * Phys.Deg;
            float s = Math.Sign(phiRad);
            if (GzTable != null && GzTable.Count > 1)
            {
                if (d <= GzTable[GzTable.Count - 1][0])
                {
                    float x0 = 0f, y0 = 0f;
                    foreach (var p in GzTable) { if (d <= p[0]) return s * (y0 + (p[1] - y0) * (d - x0) / Math.Max(1e-4f, p[0] - x0)); x0 = p[0]; y0 = p[1]; }
                }
                var a = GzTable[GzTable.Count - 2]; var b = GzTable[GzTable.Count - 1];
                return s * (b[1] + (b[1] - a[1]) / Math.Max(1e-4f, b[0] - a[0]) * (d - b[0]));
            }
            float r = d / AvsDeg;
            if (r < 1f) return s * GM * (float)Math.Sin(Math.Abs(phiRad)) * (1f - r * r);
            return -s * 0.3f * GM * (r - 1f);
        }

        public float Resistance(float v)
        {
            float fn = Math.Abs(v) / (float)Math.Sqrt(Phys.G * Lwl);
            float x = fn / Fn0;
            return Math.Sign(v) * HullK * v * v * (1f + WaveK * x * x * x * x * x * x);
        }

        /// <summary>
        /// Hull from her lines: friction of the wetted surface (ITTC-57 at 8 knots, plus roughness, times the form factor)
        /// and the wave-making rise, earlier for a full hull (prismatic coefficient Cp): Fn0 = 0.40 - 0.6 (Cp - 0.55).
        /// </summary>
        public void HullFromLines()
        {
            if (Prismatic > 0f)
            {
                // displacement-length ratio (t per (L/10 m)^3): a heavy hull on her length makes her waves earlier and bigger,
                // the reason a frigate outsails a 74 although their lines are alike (Bellona 20, Belle-Poule 16)
                float dl = DispT / (float)Math.Pow(Lwl / 10f, 3);
                Fn0 = Math.Max(0.26f, Math.Min(0.42f, 0.40f - 0.6f * (Prismatic - 0.55f) - 0.008f * (dl - 16f)));
                WaveK = 3f * (float)Math.Pow(Math.Max(0.5f, dl / 16f), 1.5);
            }
            if (WettedArea <= 0f || HullK > 0f) return;
            float v = 8f * Phys.KN, re = v * Lwl / 1.19e-6f;
            float lg = (float)Math.Log10(re) - 2f, cf = 0.075f / (lg * lg) + Roughness;
            HullK = 0.5f * 1025f * WettedArea * cf * FormFactor;
        }

        /// <summary>Hull constant from the engine (power, top speed, propulsive efficiency 0.55).</summary>
        public void CalibrateHull()
        {
            if (HullK > 0f) return;
            float p = Math.Max(EnginePowerKW, 1f) * 1000f, v = Math.Max(EngineMaxKn, 1f) * Phys.KN;
            float x = v / (float)Math.Sqrt(Phys.G * Lwl) / Fn0;
            HullK = 0.55f * p / (v * v * v * (1f + 3f * x * x * x * x * x * x));
        }
    }

    /// <summary>The physics of the reference simulator (sailsim.py v0.2.1), unchanged.</summary>
    public static class Phys
    {
        public const float KN = 0.514444f, G = 9.81f, RhoAir = 1.225f, Deg = 57.29578f, Rad = 0.01745329f;

        static readonly float[,] SqCx = { { 0, -0.6f }, { 40, -0.25f }, { 50, 0.05f }, { 60, 0.3f }, { 70, 0.5f }, { 80, 0.68f }, { 90, 0.8f }, { 110, 1.0f }, { 135, 1.05f }, { 160, 0.95f }, { 180, 0.85f } };
        static readonly float[,] SqCy = { { 0, 0.3f }, { 45, 0.7f }, { 60, 0.9f }, { 70, 1.0f }, { 90, 0.95f }, { 110, 0.75f }, { 135, 0.45f }, { 160, 0.15f }, { 180, 0f } };
        static readonly float[,] FaCx = { { 0, -0.2f }, { 20, 0f }, { 30, 0.35f }, { 45, 0.65f }, { 60, 0.85f }, { 90, 1.0f }, { 120, 0.8f }, { 150, 0.45f }, { 180, 0.3f } };
        static readonly float[,] FaCy = { { 0, 0.2f }, { 20, 0.9f }, { 30, 1.2f }, { 45, 1.25f }, { 60, 1.15f }, { 90, 0.9f }, { 120, 0.5f }, { 150, 0.2f }, { 180, 0f } };

        static float Interp(float[,] t, float x)
        {
            int n = t.GetLength(0);
            if (x <= t[0, 0]) return t[0, 1];
            for (int i = 1; i < n; i++)
                if (x <= t[i, 0]) return t[i - 1, 1] + (t[i, 1] - t[i - 1, 1]) * (x - t[i - 1, 0]) / (t[i, 0] - t[i - 1, 0]);
            return t[n - 1, 1];
        }
        public static float Cx(bool square, float awa) => Interp(square ? SqCx : FaCx, awa);
        public static float Cy(bool square, float awa) => Interp(square ? SqCy : FaCy, awa);

        /// <summary>tws m/s, twa degrees from the bow (0 = head to wind), v m/s → apparent speed m/s and angle from the bow (0..180).</summary>
        public static void Apparent(float tws, float twaDeg, float v, out float aws, out float awa)
        {
            float t = twaDeg * Rad;
            float wx = tws * (float)Math.Cos(t) + v, wy = tws * (float)Math.Sin(t);
            aws = (float)Math.Sqrt(wx * wx + wy * wy);
            awa = (float)Math.Atan2(Math.Abs(wy), wx) * Deg;
        }

        /// <summary>Drive, side force and heeling moment of the sails in the list (group, fraction set).</summary>
        public static void Forces(Profile p, List<KeyValuePair<SailGroup, float>> on, float aws, float awa, float phi, out float fx, out float fy, out float mz)
        {
            float c = (float)Math.Cos(phi);
            float q = 0.5f * RhoAir * aws * aws * c * c;
            fx = fy = mz = 0f;
            foreach (var kv in on)
            {
                var g = kv.Key; float a = g.EffArea * kv.Value;
                float x = q * a * Cx(g.Square, awa), y = q * a * Cy(g.Square, awa);
                fx += x; fy += y; mz += y * (g.Z + 0.45f * p.Draft);
            }
        }

        /// <summary>Static heel for a heeling moment; NaN = she capsizes.</summary>
        public static float StaticHeel(Profile p, float mz)
        {
            if (mz <= 0f) return 0f;
            float w = p.Mass * G, lim = p.AvsDeg * Rad, step = 0.5f * Rad;
            for (float phi = 0f; phi < lim; phi += step)
                if (w * p.Gz(phi) >= mz * (float)Math.Cos(phi)) return phi;
            return float.NaN;
        }

        public static float Drag(Profile p, float v, float phi, float propDrag = 1.1f)
        {
            float h = phi * Deg / 25f;
            return p.Resistance(v) * (1f + 0.3f * h * h) * propDrag;
        }

        /// <summary>Equilibrium speed (m/s) and static heel (rad, NaN = capsize), with optional engine thrust (W of delivered power).</summary>
        public static float Equilibrium(Profile p, List<KeyValuePair<SailGroup, float>> on, float tws, float twa, float enginePowerW, out float phi)
        {
            float lo = 0f, hi = 16f; phi = 0f;
            for (int i = 0; i < 32; i++)
            {
                float v = 0.5f * (lo + hi);
                Apparent(tws, twa, v, out float aws, out float awa);
                Forces(p, on, aws, awa, phi, out float fx, out _, out float mz);
                float ph = StaticHeel(p, mz);
                if (float.IsNaN(ph)) { phi = float.NaN; return v; }
                phi = ph;
                if (enginePowerW > 0f) fx += 0.55f * enginePowerW / Math.Max(v, 1f);
                float drag = Drag(p, v, phi, enginePowerW > 0f ? 1f : 1.1f);
                if (fx > drag) lo = v; else hi = v;
            }
            return 0.5f * (lo + hi);
        }

        /// <summary>The sails to set: add groups in order until the requested speed is reached, without going over the
        /// heel limit with a +30 % gust, over 85 % of a group's wind limit, or setting canvas that does not draw.</summary>
        public static List<SailGroup> ChooseSails(Profile p, float tws, float twa, float vReq, float gust = 1.3f, bool flank = false)
        {
            var chosen = new List<SailGroup>();
            var ordered = new List<SailGroup>(p.Groups); ordered.Sort((a, b) => a.Order.CompareTo(b.Order));
            var on = new List<KeyValuePair<SailGroup, float>>();
            foreach (var g in ordered)
            {
                if (!g.Usable || !Allowed(g, tws, twa, flank)) continue;
                on.Clear(); foreach (var x in chosen) on.Add(new KeyValuePair<SailGroup, float>(x, 1f));
                if (on.Count > 0 && Equilibrium(p, on, tws, twa, 0f, out _) >= vReq) break;
                on.Add(new KeyValuePair<SailGroup, float>(g, 1f));
                float v2 = Equilibrium(p, on, tws, twa, 0f, out _);
                Apparent(tws * gust, twa, v2, out float aws, out float awa);
                if (aws / KN > 0.85f * g.MaxWindKn) continue;
                if (Cx(g.Square, awa) < 0.15f) continue;
                Forces(p, on, aws, awa, 0f, out _, out _, out float mz);
                float ph = StaticHeel(p, mz);
                if (float.IsNaN(ph) || ph * Deg > p.HeelLimitDeg) continue;
                chosen.Add(g);
            }
            if (chosen.Count == 0)   // storm: only the canvas that heels her least (heaving-to), if it draws
            {
                SailGroup best = null; float bestPh = float.MaxValue;
                foreach (var g in p.Groups)
                {
                    if (!g.Usable || g.FlankOnly || g.MaxTrueWindKn > 0f || g.MinTwaDeg > 0f) continue;
                    on.Clear(); on.Add(new KeyValuePair<SailGroup, float>(g, 1f));
                    float v2 = Equilibrium(p, on, tws, twa, 0f, out float ph);
                    Apparent(tws, twa, v2, out float aws, out float awa);
                    if (float.IsNaN(ph) || Cx(g.Square, awa) < 0.15f || aws / KN > g.MaxWindKn) continue;
                    if (ph < bestPh) { bestPh = ph; best = g; }
                }
                if (best != null) chosen.Add(best);
            }
            return chosen;
        }

        /// <summary>The conditions of a group (studding sails): flank speed, light wind, off the wind.</summary>
        public static bool Allowed(SailGroup g, float tws, float twa, bool flank)
        {
            if (g.FlankOnly && !flank) return false;
            if (g.MaxTrueWindKn > 0f && tws / KN > g.MaxTrueWindKn) return false;
            if (g.MinTwaDeg > 0f && Math.Abs(twa) < g.MinTwaDeg) return false;
            return true;
        }

        public static float TurnRateDps(float vKn, float crew) => Math.Min(2f, 0.2f * Math.Max(vKn, 0.5f)) / (float)Math.Sqrt(crew);

        /// <summary>Predictive manoeuvre: tack (bow through the wind) or wear (stern through the wind). Returns success, time and minimum speed.</summary>
        public static bool SimulateChange(Profile p, float twsKn, float twa0, bool tack, float crew, out float time, out float vminKn)
        {
            var on = new List<KeyValuePair<SailGroup, float>>();
            foreach (var g in ChooseSails(p, twsKn * KN, twa0, 99f)) on.Add(new KeyValuePair<SailGroup, float>(g, 1f));
            float v = Equilibrium(p, on, twsKn * KN, twa0, 0f, out _);
            float total = tack ? 2f * twa0 : 360f - 2f * twa0, done = 0f, dt = 0.2f, vmin = v; time = 0f;
            while (done < total && time < 900f)
            {
                done += (tack ? Math.Max(1.6f * TurnRateDps(v / KN, crew), 0.9f / (float)Math.Sqrt(crew)) : TurnRateDps(v / KN, crew)) * dt;
                float ang = tack ? twa0 - done : twa0 + done;
                float eff = tack ? Math.Abs(ang) : (ang <= 180f ? ang : 360f - ang);
                Apparent(twsKn * KN, eff, v, out float aws, out float awa);
                Forces(p, on, aws, awa, 0f, out float fx, out _, out _);
                if (tack && eff < 25f) fx -= 0.3f * Math.Abs(fx);
                v = Math.Max(0f, v + (fx - Drag(p, v, 0f)) / (p.Mass * 1.1f) * dt);
                vmin = Math.Min(vmin, v); time += dt;
                if (tack && v < 0.6f * KN && ang > -5f) { vminKn = vmin / KN; return false; }
            }
            vminKn = vmin / KN; return true;
        }

        /// <summary>Tack if it succeeds with margin, wind ≤ 30 kn and it takes ≤ 150 % of wearing; otherwise wear.</summary>
        public static bool ChooseTack(Profile p, float twsKn, float twa0, float crew)
        {
            SimulateChange(p, twsKn, twa0, false, crew, out float tw, out _);
            if (twsKn > 30f) return false;
            bool ok = SimulateChange(p, twsKn, twa0, true, crew, out float tt, out float vmin);
            return ok && vmin > 1.0f && tt <= 1.5f * tw;
        }
    }
}
