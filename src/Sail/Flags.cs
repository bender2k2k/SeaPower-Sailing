using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// 0.5.14: her colours stream down the apparent wind. The picture of the flag stays as it is; the cloth is laid
    /// out anew from its hoist (the edge at the staff or the halyard), however the staff is raked: down the wind,
    /// hanging in a calm, rippling faster as it freshens. A flag at the peak of a gaff goes with the gaff.
    /// </summary>
    internal sealed partial class SailShip
    {
        class Flag
        {
            public Transform T; public Renderer R; public Mesh M;
            public Vector3[] V, N, Rest; public float[] S, U; public Vector3[] L; public float[] Side; public float Length;
            public bool Gaff; public Vector3 Pivot;                          // the gaff's pivot, in the frame of the flag
            public Vector3 Foot; public Vector3 Pos0; public Quaternion Rot0;   // for a mesh that cannot be read
        }
        readonly List<Flag> _flags = new List<Flag>();
        float _flagAngle = float.NaN, _flagPhase, _flagWind = float.NaN;

        void FindFlags(Transform[] all)
        {
            Transform gaff = null;
            foreach (var (t, _) in _booms) if (t.name.ToLowerInvariant().Contains("gaff")) gaff = t;
            foreach (var t in all)
            {
                string n = t.name.ToLowerInvariant();
                int i = n.IndexOf("flag", StringComparison.Ordinal);
                if (i < 0 || (i > 0 && n[i - 1] != '_')) continue;
                string rest = n.Substring(i + 4); if (rest.Length > 0 && !char.IsDigit(rest[0]) && rest[0] != '_' && rest[0] != '(') continue;   // flag, flag1, ..._flag_2; not "flagpole"
                var mf = t.GetComponent<MeshFilter>(); var r = t.GetComponent<Renderer>();
                if (mf == null || r == null || mf.sharedMesh == null) continue;
                try { var f = MakeFlag(t, r, mf, gaff); if (f != null) _flags.Add(f); }
                catch (Exception e) { Plugin.Log($"{Name}: flag {t.name}: {e.Message}"); }
            }
            if (_flags.Count > 0) Plugin.Log($"{Name}: {_flags.Count} flag(s){(_flags.Exists(f => f.Gaff) ? " at the gaff" : "")}{(_flags.Exists(f => f.M == null) ? ", mesh not readable: turned whole" : "")}");
        }

        Flag MakeFlag(Transform t, Renderer r, MeshFilter mf, Transform gaff)
        {
            var src = mf.sharedMesh; var f = new Flag { T = t, R = r, Pos0 = t.localPosition, Rot0 = t.localRotation };
            var b = src.bounds; Vector3 top;
            if (src.isReadable && src.vertexCount >= 4 && src.vertexCount < 20000)
            {
                var m = src.vertexCount < 24 ? Finer(src) : UnityEngine.Object.Instantiate(src); m.name = src.name; m.MarkDynamic();
                var v = m.vertices; int k = v.Length; var uv = m.uv; var tri = m.triangles; var nx = new float[k];
                for (int q = 0; q + 2 < tri.Length; q += 3) { float cx = Vector3.Cross(v[tri[q + 1]] - v[tri[q]], v[tri[q + 2]] - v[tri[q]]).x; nx[tri[q]] += cx; nx[tri[q + 1]] += cx; nx[tri[q + 2]] += cx; }     // which way each sheet of the cloth looks
                float zMax = b.max.z, zMin = b.min.z, len = Mathf.Max(1e-5f, zMax - zMin);
                // which edge is the hoist: the end of the picture that lies forward
                var hoist = new List<int>();
                if (uv != null && uv.Length == k)
                {
                    float u0 = float.MaxValue, u1 = float.MinValue; foreach (var q in uv) { u0 = Mathf.Min(u0, q.x); u1 = Mathf.Max(u1, q.x); }
                    if (u1 - u0 > 1e-3f)
                    {
                        float e = 0.01f * (u1 - u0), za = 0, zb = 0; var a = new List<int>(); var c = new List<int>();
                        for (int i = 0; i < k; i++) { if (uv[i].x < u0 + e) { a.Add(i); za += v[i].z; } else if (uv[i].x > u1 - e) { c.Add(i); zb += v[i].z; } }
                        if (a.Count >= 2 && c.Count >= 2) hoist = za / a.Count >= zb / c.Count ? a : c;
                    }
                }
                if (hoist.Count < 2) for (int i = 0; i < k; i++) if (v[i].z > zMax - 0.03f * len) hoist.Add(i);
                Vector3 lo = v[hoist[0]], hi = lo; foreach (int i in hoist) { if (v[i].y < lo.y) lo = v[i]; if (v[i].y > hi.y) hi = v[i]; }
                float h = hi.y - lo.y;
                if (h > 1e-5f)
                {
                    f.M = m; f.Rest = v; f.V = new Vector3[k]; f.N = new Vector3[k]; f.L = new Vector3[k]; f.S = new float[k]; f.U = new float[k]; f.Side = new float[k];
                    // height on the hoist: from the picture where it has one (a waving flag has its fly out of level)
                    float v0 = float.NaN, v1 = float.NaN;
                    if (uv != null && uv.Length == k)
                    {
                        v0 = v1 = 0; int c0 = 0, c1 = 0; foreach (int i in hoist) { if (v[i].y < lo.y + 0.02f * h) { v0 += uv[i].y; c0++; } if (v[i].y > hi.y - 0.02f * h) { v1 += uv[i].y; c1++; } }
                        v0 /= Mathf.Max(1, c0); v1 /= Mathf.Max(1, c1);
                    }
                    bool byUv = !float.IsNaN(v0) && Mathf.Abs(v1 - v0) > 1e-3f;
                    for (int i = 0; i < k; i++)
                    {
                        float w = byUv ? (uv[i].y - v0) / (v1 - v0) : (v[i].y - lo.y) / h;
                        f.L[i] = Vector3.LerpUnclamped(lo, hi, Mathf.Clamp01(w)); var d = v[i] - f.L[i];
                        f.S[i] = new Vector2(d.y, d.z).magnitude; f.Length = Mathf.Max(f.Length, f.S[i]);
                        f.Side[i] = nx[i] >= 0f ? 1f : -1f;
                    }
                    if (f.Length < 1e-5f) return null;
                    for (int i = 0; i < k; i++) f.U[i] = f.S[i] / f.Length;
                    var c2 = (lo + hi) * 0.5f; float ext = 2f * (f.Length + h) + (gaff != null ? 4f * (c2 - ToFrame(t, gaff)).magnitude : 0f); m.bounds = new Bounds(c2, Vector3.one * ext);
                    mf.sharedMesh = m;
                }
                else UnityEngine.Object.Destroy(m);
                f.Foot = lo; top = hi;
            }
            else { f.Foot = new Vector3(b.center.x, b.min.y, b.max.z); top = new Vector3(b.center.x, b.max.y, b.max.z); }
            if (gaff != null)
            {   // at the peak: higher than the jaws of the gaff and abaft them
                var g = ToFrame(t, gaff); if (top.y > g.y + 0.2f * (top.y - f.Foot.y) && top.z < g.z) { f.Gaff = true; f.Pivot = g; }
            }
            return f;
        }
        /// <summary>A plain rectangle cannot ripple: the same picture on a cloth of 16 by 5, both faces.</summary>
        static Mesh Finer(Mesh src)
        {
            var v = src.vertices; var uv = src.uv; if (uv == null || uv.Length != v.Length) return UnityEngine.Object.Instantiate(src);
            int Corner(bool fore, bool up) { int b = 0; float best = float.MinValue; var c = src.bounds; for (int i = 0; i < v.Length; i++) { float q = (v[i].z - c.center.z) / Mathf.Max(1e-6f, c.size.z) * (fore ? 1f : -1f) + (v[i].y - c.center.y) / Mathf.Max(1e-6f, c.size.y) * (up ? 1f : -1f); if (q > best + 1e-4f) { best = q; b = i; } } return b; }
            int fd = Corner(true, false), fu = Corner(true, true), ad = Corner(false, false), au = Corner(false, true);
            if (fd == fu || ad == au || fd == ad || fu == au) return UnityEngine.Object.Instantiate(src);
            const int NU = 16, NV = 5; int row = NV + 1, one = (NU + 1) * row; var V = new Vector3[2 * one]; var T = new Vector2[2 * one]; var F = new List<int>(NU * NV * 12);
            for (int s = 0; s < 2; s++)
                for (int i = 0; i <= NU; i++)
                    for (int j = 0; j <= NV; j++)
                    {
                        float a = i / (float)NU, b = j / (float)NV; int k = s * one + i * row + j;
                        V[k] = Vector3.Lerp(Vector3.Lerp(v[fd], v[fu], b), Vector3.Lerp(v[ad], v[au], b), a); T[k] = Vector2.Lerp(Vector2.Lerp(uv[fd], uv[fu], b), Vector2.Lerp(uv[ad], uv[au], b), a);
                        if (i == NU || j == NV) continue;
                        int p = k, q = k + 1, r = k + row, t = k + row + 1;
                        if (s == 0) F.AddRange(new[] { p, q, t, p, t, r }); else F.AddRange(new[] { p, t, q, p, r, t });
                    }
            var m = new Mesh { vertices = V, uv = T, triangles = F.ToArray() }; m.RecalculateNormals(); m.RecalculateTangents(); return m;
        }
        static Vector3 ToFrame(Transform t, Transform other) => t.InverseTransformPoint(other.position);

        void FlagLooks(float dt, Quaternion swing)
        {
            if (_flags.Count == 0) return;
            float want = AwaDeg * WindSide;                                     // she carries it aft with the wind ahead, to port with the wind on the starboard beam
            _flagAngle = float.IsNaN(_flagAngle) ? want : Mathf.LerpAngle(_flagAngle, want, 1f - Mathf.Exp(-dt / 1.2f));
            _flagWind = float.IsNaN(_flagWind) ? AwsKn : Mathf.Lerp(_flagWind, AwsKn, 1f - Mathf.Exp(-dt / 2f));
            _flagPhase = Mathf.Repeat(_flagPhase + dt * (0.35f + 0.055f * Mathf.Min(_flagWind, 40f)), 1000f);
            float k = Mathf.Clamp01((_flagWind - 1f) / 11f), droop = Mathf.Lerp(80f, 5f, Mathf.Pow(k, 0.6f)) * Mathf.Deg2Rad;
            float cd = Mathf.Cos(droop), sd = Mathf.Sin(droop);
            var turn = Quaternion.AngleAxis(_flagAngle, Vector3.up); Vector3 down = turn * Vector3.back, across = turn * Vector3.right;
            bool noMizzen = _lostMasts.Contains("mizzen");
            foreach (var f in _flags)
            {
                if (f.T == null) continue;
                if (f.Gaff) { bool on = !noMizzen; if (f.R.enabled != on) f.R.enabled = on; if (!on) continue; }
                if (f.M == null)
                {
                    var q = f.Rot0 * turn; var foot = f.Gaff ? f.Pivot + swing * (f.Foot - f.Pivot) : f.Foot;
                    f.T.localRotation = q; f.T.localPosition = f.Pos0 + f.Rot0 * Vector3.Scale(f.T.localScale, foot) - q * Vector3.Scale(f.T.localScale, f.Foot);
                    continue;
                }
                if (!f.R.isVisible) continue;
                float amp = f.Length * Mathf.Lerp(0.055f, 0.075f, k), skin = f.Length * 0.0008f;
                var along = down * cd + Vector3.down * sd; const float W1 = 8.2f, W2 = 14.9f;
                for (int i = 0; i < f.V.Length; i++)
                {
                    float u = f.U[i], h = f.L[i].y / f.Length, grow = Mathf.Pow(u, 0.8f);
                    float p1 = W1 * u - 6.2832f * _flagPhase + 1.1f * h, p2 = W2 * u - 6.2832f * 1.63f * _flagPhase - 2.3f * h;
                    float w = amp * grow * (Mathf.Sin(p1) + 0.35f * Mathf.Sin(p2));
                    float slope = amp / f.Length * (grow * (W1 * Mathf.Cos(p1) + 0.35f * W2 * Mathf.Cos(p2)) + 0.8f * (Mathf.Sin(p1) + 0.35f * Mathf.Sin(p2)) * Mathf.Pow(Mathf.Max(u, 0.05f), -0.2f));
                    var at = f.Gaff ? f.Pivot + swing * (f.L[i] - f.Pivot) : f.L[i];
                    var n = (across - along * slope).normalized * f.Side[i];
                    f.V[i] = at + along * (f.S[i] * (1f - 0.04f * u)) + across * w + n * skin; f.N[i] = n;
                }
                f.M.vertices = f.V; f.M.normals = f.N;
            }
        }
    }
}
