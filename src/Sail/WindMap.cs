using System;
using System.Collections.Generic;
using HarmonyLib;
using MapControl;
using SeaPower;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// The wind on the battle map: beside each of the player's sailing ships an arrow blowing towards her (the wind she
    /// feels, gusts and shifts included) with its speed in knots. The arrow keeps the same size on screen at any zoom.
    /// The drawings are taken off the map while the game writes a save, so a save never keeps a stale arrow.
    /// </summary>
    internal static class WindMap
    {
        class Pt : ISnapPoint { public GeoPosition P; public GeoPosition SnapPosition => P; }
        class Mark { public PolygonDrawing Arrow; public TextDrawing Label; }

        const float NmToUnity = 27.559496f;
        static readonly Dictionary<SailShip, Mark> Shown = new Dictionary<SailShip, Mark>();
        static float _next;
        static System.Reflection.PropertyInfo _viewProp;
        static bool _saving;

        static MapDrawingLayer Layer => Globals._mainGameViewModel?.Map?.DrawingLayer;

        public static void Install(Harmony h)
        {
            try
            {
                var m = AccessTools.Method(typeof(SaveLoadManager), nameof(SaveLoadManager.WriteDrawingData));
                if (m != null) h.Patch(m, prefix: new HarmonyMethod(typeof(WindMap), nameof(SavePre)), postfix: new HarmonyMethod(typeof(WindMap), nameof(SavePost)));
            }
            catch (Exception e) { Plugin.Log("wind map save patch: " + e.Message); }
        }

        static void SavePre() { _saving = true; Clear(); }
        static void SavePost() { _saving = false; _next = 0f; }

        // ------------------------------------------------------------------ geometry (nautical miles, x east, y north)
        static Vector2 ToNM(GeoPosition g)
        {
            var sc = Singleton<SceneCreator>.Instance;
            Vector3 c = Utils.longLatToLocalV3(sc.GeoCenterPosition, Globals._currentCenterTile);
            Vector3 p = Utils.longLatToLocalV3(g, Globals._currentCenterTile);
            return new Vector2((p.x - c.x) / NmToUnity, (p.z - c.z) / NmToUnity);
        }

        static GeoPosition FromNM(Vector2 v)
        {
            var sc = Singleton<SceneCreator>.Instance;
            Vector3 c = Utils.longLatToLocalV3(sc.GeoCenterPosition, Globals._currentCenterTile);
            var gp = Utils.worldPositionFromUnityToLongLat(new Vector3(v.x * NmToUnity, 0f, v.y * NmToUnity) + c, Globals._currentCenterTile);
            gp._height = 0;
            return gp;
        }

        /// <summary>Screen pixels per nautical mile on the battle map around a point (0 when the map is not laid out).</summary>
        static float PxPerNm(Vector2 at)
        {
            try
            {
                var inst = Globals._mainGameViewModel?.Map?.DisplayMap?.Instance;
                if (inst == null) return 0f;
                _viewProp ??= AccessTools.Property(typeof(MapInstance), "View");
                var view = _viewProp?.GetValue(inst) as MapBase;
                if (view == null) return 0f;
                var a = view.LocationToView(FromNM(at));
                var b = view.LocationToView(FromNM(at + new Vector2(1f, 0f)));
                float dx = b.X - a.X, dy = b.Y - a.Y;
                float px = Mathf.Sqrt(dx * dx + dy * dy);
                return float.IsNaN(px) || px < 1e-4f ? 0f : px;
            }
            catch { return 0f; }
        }

        // ------------------------------------------------------------------ drawing
        internal static void Sync()
        {
            if (_saving || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.25f;
            var layer = Layer;
            if (layer == null) { Shown.Clear(); return; }
            var keep = new HashSet<SailShip>();
            if (Plugin.WindArrow.Value)
            {
                foreach (var s in Runner.Ships.Values)
                {
                    if (s.Capsized || s.Unit == null || s.Unit.IsDestroyed || s.Unit._taskforce != Globals._playerTaskforce) continue;
                    try { if (Draw(layer, s)) keep.Add(s); } catch (Exception e) { Plugin.Log("wind map: " + e.Message); }
                }
            }
            var gone = new List<SailShip>();
            foreach (var kv in Shown) if (!keep.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (var s in gone) { Remove(layer, Shown[s]); Shown.Remove(s); }
        }

        static bool Draw(MapDrawingLayer layer, SailShip s)
        {
            Vector2 ship = ToNM(s.Unit._geoPosition);
            if (float.IsNaN(ship.x) || float.IsNaN(ship.y)) return false;
            Vector2 from = new Vector2(s.WindFrom.x, s.WindFrom.z);
            if (from.sqrMagnitude < 1e-6f) return false;
            from.Normalize();
            Vector2 side = new Vector2(from.y, -from.x);

            float ppn = PxPerNm(ship);
            float px = Plugin.WindArrowPixels.Value;
            float nmPerPx = ppn > 0f ? 1f / ppn : 1.5f / px;    // map not laid out yet: 1.5 nm arrow
            float len = px * nmPerPx, gap = 16f * nmPerPx, w = 2.2f * nmPerPx, hw = 7f * nmPerPx, hl = 13f * nmPerPx;

            // from the tail (upwind) to the tip (just short of the ship): the way the wind blows
            Vector2 tip = ship + from * gap, neck = ship + from * (gap + hl), tail = ship + from * (gap + len);
            var pts = new List<Vector2>
            {
                tail + side * w, neck + side * w, neck + side * hw, tip,
                neck - side * hw, neck - side * w, tail - side * w
            };
            string text = $"{s.BaseKn:0} kn";
            if (s.TwsKn > s.BaseKn * 1.2f + 1f) text += $" ({s.TwsKn:0})";
            Vector2 at = tail + from * (9f * nmPerPx);

            if (!Shown.TryGetValue(s, out var m) || !layer.Graphics.Contains(m.Arrow) || !layer.Graphics.Contains(m.Label))
            {
                if (m != null) Remove(layer, m);
                m = new Mark
                {
                    Arrow = new PolygonDrawing { ColorPreset = DrawingColorPreset.Cyan },
                    Label = new TextDrawing(text) { ColorPreset = DrawingColorPreset.Cyan, FontSize = 13f, Locked = true }
                };
                SetPts(m.Arrow, pts);
                m.Label.Location = FromNM(at);
                layer.Graphics.Add(m.Arrow);
                layer.Graphics.Add(m.Label);
                Shown[s] = m;
                return true;
            }
            SetPts(m.Arrow, pts);
            if (m.Label.Text != text) m.Label.Text = text;
            m.Label.Location = FromNM(at);
            return true;
        }

        static void SetPts(PolygonDrawing d, List<Vector2> pts)
        {
            d.Points.Clear();
            foreach (var p in pts) d.Points.Add(new Pt { P = FromNM(p) });
            d.Update();
        }

        static void Remove(MapDrawingLayer layer, Mark m)
        {
            try { if (m?.Arrow != null) layer?.Graphics.Remove(m.Arrow); } catch { }
            try { if (m?.Label != null) layer?.Graphics.Remove(m.Label); } catch { }
        }

        internal static void Clear()
        {
            var layer = Layer;
            foreach (var m in Shown.Values) Remove(layer, m);
            Shown.Clear();
        }
    }
}
