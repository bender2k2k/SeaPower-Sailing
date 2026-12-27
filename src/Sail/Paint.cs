using System;
using System.Collections.Generic;
using System.IO;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// The game loads the pictures of a mod without the smaller copies a graphics card needs for things far away (they
    /// glitter), and has no way to load a relief map as what it is. For a sailing ship whose folder holds a relief,
    /// both are put right here, once for each picture. Name of the relief: that of the material's _BumpMap with
    /// "_relief" in the place of "_nm" (gbr_bellona_nm.png -> gbr_bellona_relief.png; red: slope across, green: up).
    /// Ships without one are left alone.
    /// </summary>
    internal static class Paint
    {
        static readonly Dictionary<Texture, Texture2D> Done = new Dictionary<Texture, Texture2D>();
        static readonly Dictionary<string, Texture2D> Reliefs = new Dictionary<string, Texture2D>();
        static readonly HashSet<Material> Seen = new HashSet<Material>();
        static Dictionary<string, string> _files;

        public static void Ship(ObjectBase u)
        {
            if (!Plugin.FineTextures.Value) return;
            try
            {
                float t0 = Time.realtimeSinceStartup; int n = 0;
                foreach (var r in ((Component)u).GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || Seen.Contains(m) || !m.HasProperty("_BumpMap") || !m.HasProperty("_MainTex")) continue;
                        Seen.Add(m);
                        var bump = m.GetTexture("_BumpMap"); if (bump == null) continue;
                        string key = Path.GetFileNameWithoutExtension(bump.name.Replace('\\', '/')).ToLowerInvariant();
                        if (!key.EndsWith("_nm")) continue;
                        var rel = Relief(key.Substring(0, key.Length - 3)); if (rel == null) continue;
                        m.SetTexture("_BumpMap", rel); n++;
                        if (m.GetTexture("_MainTex") is Texture2D main) m.SetTexture("_MainTex", Fine(main));
                        if (m.HasProperty("_SpecTex") && m.GetTexture("_SpecTex") is Texture2D sp) m.SetTexture("_SpecTex", Fine(sp));
                    }
                if (n > 0) Plugin.Log($"{n} materials of {u.name} refined in {(Time.realtimeSinceStartup - t0) * 1000f:0} ms");
            }
            catch (Exception e) { Plugin.Log("Paint: " + e); }
        }

        static Texture2D Fine(Texture2D s)
        {
            if (Done.TryGetValue(s, out var d) && d != null) return d;
            d = s;
            if (s.mipmapCount <= 1 && s.isReadable)
            {
                d = new Texture2D(s.width, s.height, TextureFormat.RGBA32, true, false) { name = s.name, anisoLevel = 9, filterMode = FilterMode.Trilinear, wrapMode = s.wrapMode };
                d.SetPixels32(s.GetPixels32()); d.Apply(true, false);
                if (d.width % 4 == 0 && d.height % 4 == 0) d.Compress(false);
                d.Apply(false, true);
            }
            Done[s] = d; Done[d] = d; return d;
        }

        static Texture2D Relief(string key)
        {
            if (Reliefs.TryGetValue(key, out var t)) return t;
            Reliefs[key] = null;
            if (_files == null) Index();
            if (!_files.TryGetValue(key, out var path)) return null;
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule").GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]) }).Invoke(null, new object[] { src, File.ReadAllBytes(path) });
            var px = src.GetPixels32();
            for (int i = 0; i < px.Length; i++) { byte x = px[i].r, y = px[i].g; px[i] = new Color32(255, y, y, x); }      // the layout both kinds of unpacking in the game's shaders read
            t = new Texture2D(src.width, src.height, TextureFormat.RGBA32, true, true) { name = key + "_relief", anisoLevel = 9, filterMode = FilterMode.Trilinear };
            t.SetPixels32(px); t.Apply(true, false); t.Compress(false); t.Apply(false, true);
            UnityEngine.Object.Destroy(src);
            return Reliefs[key] = t;
        }

        /// <summary>every relief of the installed mods: the Workshop folders beside this one, then the local copies, which win</summary>
        static void Index()
        {
            _files = new Dictionary<string, string>();
            var roots = new List<string>();
            try { roots.Add(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(Paint).Assembly.Location) ?? "", ".."))); } catch { }
            roots.Add(Application.streamingAssetsPath);
            foreach (var root in roots)
                try
                {
                    foreach (var mod in Directory.GetDirectories(root))
                    {
                        string ships = Path.Combine(mod, "ships"); if (!Directory.Exists(ships)) continue;
                        foreach (var dir in Directory.GetDirectories(ships))
                            foreach (var f in Directory.GetFiles(dir, "*_relief.png"))
                            { string k = Path.GetFileNameWithoutExtension(f).ToLowerInvariant(); _files[k.Substring(0, k.Length - 7)] = f; }
                    }
                }
                catch (Exception e) { Plugin.Log("Paint: " + root + ": " + e.Message); }
            Plugin.Log($"reliefs found: {string.Join(", ", _files.Keys)}");
        }
    }
}
