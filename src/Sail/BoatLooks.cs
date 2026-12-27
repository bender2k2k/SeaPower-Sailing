using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// What is seen of the boats (0.5.15). Submodels of the ship:
    ///   Boat_&lt;n&gt;, Boat_gear_&lt;n&gt;   the boat in her place aboard, and what lies in her there (oars, mast, breakers)
    ///   Boatman_0 .. Boatman_7     one oarsman of the starboard side at eight instants of the stroke; Boatman_8: resting on his oar
    ///   Boatman_cox                the coxswain; Boat_oar: an oar, thole at the origin, blade along +X (1 m, stretched to her size);
    ///   Boat_rudder                rudder and tiller, for a boat 1 m deep, origin at the top of the transom
    /// The men, the oar and the rudder are patterns: never shown themselves. A boat's crew is built from them once as a round
    /// of sixteen meshes, one for each instant of the stroke, shared by all the boats of the same build.
    /// </summary>
    internal sealed partial class SailShip
    {
        readonly Dictionary<int, List<Transform>> _deckBoats = new Dictionary<int, List<Transform>>(), _deckGear = new Dictionary<int, List<Transform>>();
        readonly Dictionary<Transform, Vector3> _boatRest = new Dictionary<Transform, Vector3>();
        readonly Dictionary<string, Transform> _patterns = new Dictionary<string, Transform>();
        readonly Dictionary<int, Afloat> _afloat = new Dictionary<int, Afloat>();
        double _boatLookT = -1; float _strokePhase; Vector3 _boatShipPos; bool _boatShipInit;

        const float BU = 1f / 67.2f;                        // metres to the game's units
        const int Frames = 16, Phases = 8;
        // the stroke: the numbers the figures were bent to (boat/rower.py)
        const float Catch = 26f, Finish = 20f, Lift = 9f, Drive = 0.45f, LoomDown = 13f, SeatOut = 0.74f, SeatAft = 0.50f, SeatDown = 0.27f;

        /// <summary>Called from FindLooks for each transform not taken yet; true if it belongs to the boats.</summary>
        bool TakeBoat(Transform t, string n, Func<string, string, int> at)
        {
            if (P.BoatList.Count == 0) return false;
            int i = at(n, "boatman_");
            if (i >= 0) { Pattern("man_" + Bit(n, i + 8), t); return true; }
            if (at(n, "boat_oar") >= 0) { Pattern("oar", t); return true; }
            if (at(n, "boat_rudder") >= 0) { Pattern("rudder", t); return true; }
            if (at(n, "boat_chocks") >= 0) return true;
            i = at(n, "boat_gear_"); bool gear = i >= 0; if (!gear) i = at(n, "boat_"); if (i < 0) return false;
            if (!int.TryParse(Bit(n, i + (gear ? 10 : 5)), out int k)) return false;
            k = P.BoatList.FindIndex(b => b.Part.Equals("Boat_" + k, StringComparison.OrdinalIgnoreCase)); if (k < 0) return false;
            var d = gear ? _deckGear : _deckBoats; if (!d.TryGetValue(k, out var l)) d[k] = l = new List<Transform>();
            l.Add(t); _boatRest[t] = t.localPosition; return true;
        }
        static string Bit(string n, int i) { int e = i; while (e < n.Length && char.IsLetterOrDigit(n[e])) e++; return n.Substring(i, e - i); }
        void Pattern(string key, Transform t) { if (!_patterns.ContainsKey(key)) _patterns[key] = t; t.gameObject.SetActive(false); }

        void CheckBoats()
        {
            if (P.BoatList.Count == 0) return;
            for (int i = 0; i < P.BoatList.Count; i++) if (!_deckBoats.ContainsKey(i)) Plugin.Log($"{Name}: {P.BoatList[i].Part} is listed but not in the model");
            Plugin.Log($"{Name}: {_deckBoats.Count} boats, {_patterns.Count} patterns");
        }

        // ---------------------------------------------------------------- where each boat is
        /// <summary>Aboard, or in the water? While they are hoisted out and in, one after the other: those that lie in another boat go first and come back last.</summary>
        bool InWater(int boat, double now)
        {
            if (_boatsLost.Contains(boat) || _rowers == null) return false;
            int at = Array.IndexOf(_out, boat); if (at < 0 || _rowers[at] <= 0) return false;
            if (Job != BoatJob.Lowering && Job != BoatJob.Hoisting) return Job != BoatJob.None;
            int rank = 0; bool Top(int b) => P.BoatList[b].On > 0;
            foreach (int o in _out) if (o != boat && (Top(o) && !Top(boat) || Top(o) == Top(boat) && o < boat)) rank++;
            float done = (float)(now - _jobT0) / Mathf.Max(1f, Job == BoatJob.Lowering ? _lowerSec : _lowerSec * 0.8f), step = 1f / (_out.Length + 1);
            return Job == BoatJob.Lowering ? done >= (rank + 1) * step : done < 1f - (rank + 1) * step;
        }

        void BoatLooks(double now)
        {
            if (P.BoatList.Count == 0) return;
            float dt = _boatLookT < 0 ? 0f : Mathf.Clamp((float)(now - _boatLookT), 0f, 5f); _boatLookT = now;
            if (Job == BoatJob.None && _afloat.Count == 0 && _boatsLost.Count == 0) return;      // all of them aboard, as nearly always
            var tr = ((Component)Unit).transform;
            for (int i = 0; i < P.BoatList.Count; i++)
            {
                bool away = InWater(i, now), gone = away || _boatsLost.Contains(i);
                Aboard(_deckBoats, i, !gone); Aboard(_deckGear, i, !gone);
                if (!away) { if (_afloat.TryGetValue(i, out var old)) { old.Destroy(); _afloat.Remove(i); } }
                else if (!_afloat.ContainsKey(i)) { var a = Launch(i); if (a != null) _afloat[i] = a; }
            }
            if (_afloat.Count == 0) return;
            Vector3 moved = _boatShipInit ? tr.position - _boatShipPos : Vector3.zero; if (moved.sqrMagnitude > 1f) moved = Vector3.zero;
            _boatShipPos = tr.position; _boatShipInit = true;
            _strokePhase = Mathf.Repeat(_strokePhase + dt / 2.6f, 1f);
            foreach (var kv in _afloat) PlaceBoat(kv.Key, kv.Value, tr, moved, dt, now);
        }

        void Aboard(Dictionary<int, List<Transform>> d, int i, bool on)
        {
            if (!d.TryGetValue(i, out var l)) return;
            int under = P.BoatList[i].On - 1; float drop = 0f;
            if (on && under >= 0 && _deckBoats.TryGetValue(under, out var u) && u.Count > 0 && u[0] != null && !u[0].gameObject.activeSelf && _deckBoats.TryGetValue(i, out var me) && me.Count > 0)
                drop = _boatRest[me[0]].y - _boatRest[u[0]].y;                                   // the boat she lay in is away: she stands on the chocks herself
            foreach (var t in l)
            {
                if (t == null) continue; Show(t, on); if (!on) continue;
                var p = _boatRest[t] - Vector3.up * drop; if ((t.localPosition - p).sqrMagnitude > 1e-10f) t.localPosition = p;
            }
        }

        void PlaceBoat(int boat, Afloat a, Transform tr, Vector3 moved, float dt, double now)
        {
            var b = P.BoatList[boat]; int k = Array.IndexOf(_out, boat), n = _out.Length; float u = BU, lwl = P.Lwl;
            Vector3 fwd = Flat(tr.forward), right = Vector3.Cross(Vector3.up, fwd), sea = tr.position;
            float side = (k % 2 == 0) ? 1f : -1f, yaw = tr.eulerAngles.y;
            Vector3 beside = tr.position + right * (side * (0.5f * P.Beam + 0.5f * b.B + 1.6f) * u) + fwd * ((0.12f - 0.22f * (k / 2)) * lwl * u), to = beside; bool rowing = false;
            if (Job == BoatJob.Towing)
            {   // two columns ahead of her bow
                float s = n == 1 ? 0f : (k == n - 1 && n % 2 == 1) ? 0f : side;
                to = tr.position + fwd * ((0.5f * lwl + 30f + 15f * (k / 2)) * u) + right * (s * 6.5f * u); rowing = true;
            }
            else if (Job == BoatJob.Kedging && k == 0 && _kedgePhase == 0)
            {
                to = _kedgeBoat.ToUnity(); Vector3 d = _kedgeGeo.ToUnity() - to; d.y = 0; if (d.sqrMagnitude > 1e-9f) yaw = Mathf.Atan2(d.x, d.z) * Phys.Deg; rowing = true;
            }
            if (!a.Placed) { a.Pos = beside; a.Yaw = yaw; a.Placed = true; }
            // she pulls to her place, no faster than her men can row; made fast to the ship she goes with her
            if (Job != BoatJob.Kedging || k != 0 || _kedgePhase != 0) a.Pos += moved;
            Vector3 way = to - a.Pos; way.y = 0f; float max = 2.2f * u * dt, off = way.magnitude;
            if (off > 600f * u) a.Pos = to; else if (off > 0f) a.Pos += way * Mathf.Min(1f, max / off);
            if (off > 6f * u && max > 0f) { yaw = Mathf.Atan2(way.x, way.z) * Phys.Deg; rowing = true; }
            a.Yaw = Mathf.MoveTowardsAngle(a.Yaw, yaw, 14f * dt);
            Vector3 p = a.Pos; p.y = sea.y + (Mathf.Sin((float)now * 0.9f + boat) * 0.05f - b.Draft) * u;
            a.Root.transform.position = p;
            a.Root.transform.rotation = Quaternion.Euler(Mathf.Sin((float)now * 0.7f + boat) * 1.2f, a.Yaw, Mathf.Sin((float)now * 0.6f + 2 * boat) * 1.6f);
            a.Crew(_rowers[k], rowing && !b.Motor ? (int)(Mathf.Repeat(_strokePhase + 0.03f * (boat % 3), 1f) * Frames) % Frames : Frames);
            // the line: a sagging tow line to her bow, or the kedge warp
            Vector3 bow = tr.position + fwd * (0.55f * lwl * u) + Vector3.up * (2.5f * u), end; var lr = a.Line;
            if (Job == BoatJob.Towing && off < 25f * u) end = p + a.Root.transform.rotation * new Vector3(0f, (b.SternZ - 0.1f) * u, -0.5f * b.L * u);
            else if (Job == BoatJob.Kedging && k == 0) { end = _kedgePhase == 0 ? p + a.Root.transform.rotation * new Vector3(0f, b.SternZ * u, -0.5f * b.L * u) : _kedgeGeo.ToUnity(); if (_kedgePhase != 0) end.y = sea.y; }
            else { lr.enabled = false; return; }
            lr.enabled = true; float sag = Mathf.Min(3f, 0.04f * (end - bow).magnitude / u) * u; int c = lr.positionCount;
            for (int i = 0; i < c; i++) { float t = i / (float)(c - 1); Vector3 q = Vector3.Lerp(bow, end, t); q.y -= sag * 4f * t * (1 - t); lr.SetPosition(i, q); }
        }

        public void DestroyBoats() { try { foreach (var a in _afloat.Values) a.Destroy(); } catch { } _afloat.Clear(); }

        // ---------------------------------------------------------------- a boat in the water
        static Material _ropeMat;
        static readonly Dictionary<string, Mesh[]> Rounds = new Dictionary<string, Mesh[]>();

        sealed class Afloat
        {
            public GameObject Root; public LineRenderer Line; public MeshFilter Men; public Vector3 Pos; public float Yaw; public bool Placed;
            public Func<int, Mesh[]> Build; Mesh[] _round; int _men = -1, _frame = -1;
            public void Crew(int men, int frame)
            {
                if (Men == null) return;
                if (men != _men) { _men = men; _round = Build(men); _frame = -1; }
                if (_round == null || frame == _frame) return; _frame = frame; Men.sharedMesh = _round[frame];
            }
            public void Destroy() { if (Root != null) UnityEngine.Object.Destroy(Root); }
        }

        Afloat Launch(int i)
        {
            if (!_deckBoats.TryGetValue(i, out var l) || l.Count == 0 || l[0] == null) return null;
            var b = P.BoatList[i]; var src = l[0].GetComponentInChildren<MeshFilter>(true); var sr = src != null ? src.GetComponent<MeshRenderer>() : null; if (sr == null) return null;
            var a = new Afloat { Root = new GameObject($"SailBoat_{Name}_{i + 1}") }; a.Root.layer = src.gameObject.layer;
            GameObject Part(string name, Mesh mesh, Material[] mats) { var go = new GameObject(name) { layer = src.gameObject.layer }; go.transform.SetParent(a.Root.transform, false); go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterials = mats; return go; }
            Part("hull", src.sharedMesh, sr.sharedMaterials);
            if (MeshOf("rudder", out var rm, out var rr)) { var g = Part("rudder", rm, rr); g.transform.localPosition = new Vector3(0f, b.SternZ, -0.5f * b.L) * BU; g.transform.localScale = new Vector3(1f, b.D, 1f); }
            if (MeshOf("man_cox", out var _, out var mr) && MeshOf("oar", out var _, out var om))
            {
                var g = Part("crew", null, new[] { mr[0], om[0] }); a.Men = g.GetComponent<MeshFilter>(); string unit = P.Name;
                a.Build = men => { string key = unit + "|" + b.Part + "|" + men; if (!Rounds.TryGetValue(key, out var r) || r[0] == null) Rounds[key] = r = Round(b, men); return r; };
            }
            var lr = a.Line = a.Root.AddComponent<LineRenderer>();
            if (_ropeMat == null) { var t = new Texture2D(2, 2); for (int q = 0; q < 4; q++) t.SetPixel(q % 2, q / 2, new Color(0.30f, 0.25f, 0.17f)); t.Apply(); _ropeMat = new Material(sr.sharedMaterial) { mainTexture = t }; if (_ropeMat.HasProperty("_SpecTex")) _ropeMat.SetTexture("_SpecTex", null); if (_ropeMat.HasProperty("_BumpMap")) _ropeMat.SetTexture("_BumpMap", null); }
            lr.sharedMaterial = _ropeMat; lr.positionCount = 10; lr.widthMultiplier = 0.08f * BU; lr.useWorldSpace = true;
            return a;
        }
        bool MeshOf(string key, out Mesh m, out Material[] mats)
        {
            m = null; mats = null; if (!_patterns.TryGetValue(key, out var t) || t == null) return false;
            var f = t.GetComponentInChildren<MeshFilter>(true); var r = t.GetComponentInChildren<MeshRenderer>(true); if (f == null || r == null || f.sharedMesh == null || r.sharedMaterials.Length == 0) return false;
            m = f.sharedMesh; mats = r.sharedMaterials; return m.isReadable;
        }

        /// <summary>The blade's swing (+ forward) and lift, in degrees, at a share of the cycle.</summary>
        static void Stroke(float ph, out float yaw, out float lift)
        {
            float mid = (Catch - Finish) / 2f, half = (Catch + Finish) / 2f;
            if (ph < Drive) { yaw = mid + half * Mathf.Cos(Mathf.PI * ph / Drive); lift = -2f; return; }
            float t = (ph - Drive) / (1f - Drive); yaw = mid - half * Mathf.Cos(Mathf.PI * t); lift = Lift * Mathf.Sin(Mathf.PI * Mathf.Min(1f, t * 1.15f));
        }

        struct Shape { public Vector3[] V, N; public Vector2[] T; public int[] F; public Shape(Mesh m) { V = m.vertices; N = m.normals; T = m.uv; F = m.triangles; if (N == null || N.Length != V.Length) { var c = UnityEngine.Object.Instantiate(m); c.RecalculateNormals(); N = c.normals; UnityEngine.Object.Destroy(c); } } }

        /// <summary>The crew of a boat with so many men left, at each instant of the stroke; the last mesh: lying on their oars. Submesh 0 the men, 1 the oars.</summary>
        Mesh[] Round(BoatSpec b, int men)
        {
            var man = new Shape[Phases + 1];
            for (int i = 0; i <= Phases; i++) { if (!MeshOf("man_" + i, out var m, out _)) return new Mesh[Frames + 1]; man[i] = new Shape(m); if (man[i].V.Length != man[0].V.Length) { Plugin.Log($"{Name}: the oarsmen differ, {man[i].V.Length} and {man[0].V.Length} points"); return new Mesh[Frames + 1]; } }
            if (!MeshOf("man_cox", out var cm, out _) || !MeshOf("oar", out var om, out _)) return new Mesh[Frames + 1];
            var cox = new Shape(cm); var oar = new Shape(om); var round = new Mesh[Frames + 1]; int pull = b.Motor ? 0 : Mathf.Clamp(men - 1, 0, b.Oars.Count);
            for (int f = 0; f <= Frames; f++)
            {
                if (b.Motor && f < Frames) continue;
                var V = new List<Vector3>(); var N = new List<Vector3>(); var T = new List<Vector2>(); var A = new List<int>(); var B = new List<int>();
                float ph = f / (float)Frames, x = ph * Phases; int p0 = f == Frames ? Phases : (int)x % Phases, p1 = f == Frames ? Phases : (p0 + 1) % Phases; float w = f == Frames ? 0f : x - Mathf.Floor(x);
                void Add(Shape s, Func<int, Vector3> v, Func<int, Vector3> nn, List<int> to, bool flip, float du)
                {
                    int k = V.Count; for (int i = 0; i < s.V.Length; i++) { V.Add(v(i) * BU); N.Add(nn(i)); T.Add(new Vector2(s.T[i].x + du, s.T[i].y)); }
                    for (int i = 0; i + 2 < s.F.Length; i += 3) { to.Add(k + s.F[i]); to.Add(k + s.F[i + (flip ? 2 : 1)]); to.Add(k + s.F[i + (flip ? 1 : 2)]); }
                }
                var M0 = man[p0]; var M1 = man[p1];
                float yaw = 0f, lift = 8f; if (f < Frames) Stroke(ph, out yaw, out lift);
                float al = (LoomDown - lift) * Mathf.Deg2Rad, ya = yaw * Mathf.Deg2Rad;
                Vector3 loom = new Vector3(Mathf.Cos(al) * Mathf.Cos(ya), -Mathf.Sin(al), Mathf.Cos(al) * Mathf.Sin(ya)), up = (Vector3.up - loom * loom.y).normalized;
                float feather = f == Frames ? 80f : ph < Drive ? 0f : 80f * Mathf.Sin(Mathf.PI * (ph - Drive) / (1f - Drive)); up = Quaternion.AngleAxis(feather, loom) * up; Vector3 along = Vector3.Cross(loom, up);
                for (int i = 0; i < pull; i++)
                {
                    var o = b.Oars[i]; float s = o.x >= 0f ? 1f : -1f; var pivot = new Vector3(Mathf.Abs(o.x), o.z, o.y); var seat = new Vector3(pivot.x - SeatOut, pivot.y - SeatDown, pivot.z + SeatAft);
                    Vector3 Side(Vector3 q) => new Vector3(q.x * s, q.y, q.z);
                    Vector3 At(int j) { var q = Vector3.Lerp(M0.V[j], M1.V[j], w) / BU; return Side(new Vector3(seat.x - q.x, seat.y + q.y, seat.z - q.z)); }                 // he looks aft
                    Vector3 No(int j) { var q = Vector3.Lerp(M0.N[j], M1.N[j], w); return Side(new Vector3(-q.x, q.y, -q.z)).normalized; }
                    Add(M0, At, No, A, s < 0f, (i * 2 + i / 3) % 3 * 0.25f);
                    float free = pivot.y - b.Draft, len = Mathf.Clamp(free / Mathf.Sin(LoomDown * Mathf.Deg2Rad) + 0.25f, 2.2f, 3.6f);
                    Add(oar, j => { var q = oar.V[j] / BU; float qx = q.x > 0f ? q.x * len : q.x; return Side(pivot + loom * qx + up * q.y + along * q.z); }, j => { var q = oar.N[j]; return Side(loom * q.x + up * q.y + along * q.z).normalized; }, B, s < 0f, 0f);
                }
                void Sitting(Vector3 at) => Add(cox, j => cox.V[j] / BU + at, j => cox.N[j], A, false, 0f);
                if (men > 0) Sitting(new Vector3(-0.22f, b.SeatZ, -0.40f * b.L));
                if (b.Motor) for (int i = 1; i < men; i++) Sitting(new Vector3(i % 2 == 0 ? -0.35f : 0.30f, b.SeatZ, 0.20f * b.L));
                var m = new Mesh { name = $"crew_{b.Part}_{men}_{f}" }; if (V.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(V); m.SetNormals(N); m.SetUVs(0, T); m.subMeshCount = 2; m.SetTriangles(A, 0); m.SetTriangles(B, 1); m.RecalculateBounds(); m.RecalculateTangents(); round[f] = m;
            }
            return round;
        }
    }
}
