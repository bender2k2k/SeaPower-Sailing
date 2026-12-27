using UnityEngine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SeaPower;

namespace Sail
{
    /// <summary>
    /// Reads a ship's [Sail] profile: first the unit's own ini (mods ship it there), then
    /// BepInEx/config/Sail/&lt;objectIniName&gt;.ini (to try the plugin on any existing ship).
    ///
    /// [Sail]
    /// Displacement=4146      LWL=69.1   Beam=15.56   Draft=7.49
    /// GM=1.51   AVS=105   GZ=5:0.134,10:0.271,...   DownfloodDeg=40   HeelLimitDeg=12
    /// EnginePowerKW=1500   EngineMaxKnots=10   EngineDefault=Off   CloseHauledDeg=65   Teams=3
    /// TelegraphKnots=0,3,6,9,12,99
    /// Group1=gabbie fisse | 434 | 26.3 | square | 1 | 65 | 240 | trinchetto:166,maestra:187,mezzana:81 | Sail_GabbieFisse
    /// Group9=studding sails | 520 | 24 | square | 9 | 22 | 300 | fore:260,main:260 | Sail_Studding | flank, tws<=14, twa>=80, sided
    ///   (name | m² | centre of effort above the waterline | square/foreaft | order | max apparent wind kn | set seconds |
    ///    area per mast | model prefix | conditions: flank = only at flank speed; tws&lt;=K = true wind at most K kn;
    ///    twa&gt;=D = true wind at least D degrees off the bow; sided = parts _port/_stbd, both set running (TWA 150+),
    ///    the weather side only when reaching)
    /// </summary>
    internal static class ProfileLoader
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static Profile Load(ObjectBase u)
        {
            var obp = u._obp; if (obp == null) return null;
            string name = obp._objectIniName ?? "";
            Func<string, string> get = null;
            try
            {
                string folder = string.IsNullOrEmpty(obp._objectIniFolder) ? "vessels" : obp._objectIniFolder;
                var ini = Utils.openIniFile("/" + folder, "/" + name + ".ini", false);
                if (ini != null && ini.doesSectionExist("Sail"))
                    get = k => ini.readValue("Sail", k, "", performLogging: false);
            }
            catch (Exception e) { Plugin.Log("ini " + name + ": " + e.Message); }
            if (get == null)
            {
                string path = Path.Combine(BepInEx.Paths.ConfigPath, "Sail", name + ".ini");
                if (!File.Exists(path)) return null;
                var kv = ParseFile(path, "Sail");
                if (kv.Count == 0) return null;
                get = k => kv.TryGetValue(k, out var v) ? v : "";
                Plugin.Log($"profile for {name} from {path}");
            }
            return Build(name, get);
        }

        static Dictionary<string, string> ParseFile(string path, string section)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); bool inside = false;
            foreach (var raw in File.ReadAllLines(path))
            {
                string l = raw; int c = l.IndexOf("//", StringComparison.Ordinal); if (c >= 0) l = l.Substring(0, c);
                c = l.IndexOf(';'); if (c >= 0) l = l.Substring(0, c);
                l = l.Trim(); if (l.Length == 0 || l.StartsWith("#")) continue;
                if (l.StartsWith("[")) { inside = l.Trim('[', ']').Trim().Equals(section, StringComparison.OrdinalIgnoreCase); continue; }
                if (!inside) continue;
                int e = l.IndexOf('='); if (e <= 0) continue;
                d[l.Substring(0, e).Trim()] = l.Substring(e + 1).Trim();
            }
            return d;
        }

        static float F(Func<string, string> get, string k, float def)
        {
            string s = get(k); if (string.IsNullOrWhiteSpace(s)) return def;
            s = s.Trim(); int c = s.IndexOf("//", StringComparison.Ordinal); if (c >= 0) s = s.Substring(0, c).Trim();
            return float.TryParse(s, NumberStyles.Float, Inv, out float f) ? f : def;
        }

        static Profile Build(string name, Func<string, string> get)
        {
            var p = new Profile { Name = name };
            p.DispT = F(get, "Displacement", p.DispT); p.Lwl = F(get, "LWL", p.Lwl); p.Beam = F(get, "Beam", p.Beam); p.Draft = F(get, "Draft", p.Draft);
            p.GM = F(get, "GM", p.GM); p.AvsDeg = F(get, "AVS", p.AvsDeg); p.DownfloodDeg = F(get, "DownfloodDeg", p.DownfloodDeg);
            p.HeelLimitDeg = F(get, "HeelLimitDeg", p.HeelLimitDeg); p.CloseHauledDeg = F(get, "CloseHauledDeg", p.CloseHauledDeg);
            p.Teams = (int)F(get, "Teams", p.Teams); p.Complement = (int)F(get, "Complement", p.Complement); p.RollZeta = F(get, "RollDamping", p.RollZeta);
            p.SideInches = F(get, "SideInches", p.SideInches);
            p.MastStrength = F(get, "MastStrength", p.MastStrength); p.DeckHeight = F(get, "DeckHeight", p.DeckHeight);
            foreach (var item in (get("MastPositions") ?? "").Split(','))
            {
                var b = item.Split(':'); if (b.Length < 3) continue;
                p.MastPos[b[0].Trim().ToLowerInvariant()] = new Vector2(Num(b[1]), Num(b[2]));
            }
            foreach (var item in (get("WreckSide") ?? "").Split(','))
            {
                var b = item.Split(':'); if (b.Length < 2) continue;
                p.WreckSide[b[0].Trim().ToLowerInvariant()] = Num(b[1]) >= 0 ? 1f : -1f;
            }
            p.EnginePowerKW = F(get, "EnginePowerKW", 0f); p.EngineMaxKn = F(get, "EngineMaxKnots", 0f); p.HullK = F(get, "HullK", 0f);
            p.WettedArea = F(get, "WettedArea", 0f); p.Prismatic = F(get, "Prismatic", 0f); p.Roughness = F(get, "HullRoughness", p.Roughness); p.FormFactor = F(get, "FormFactor", p.FormFactor);
            p.LateralArea = F(get, "LateralArea", 0f); p.HullLift = F(get, "HullLift", p.HullLift); p.Windage = F(get, "Windage", 0f); p.TurningCircle = F(get, "TurningCircle", p.TurningCircle);
            p.Anchors = (int)F(get, "Anchors", p.DispT >= 300f ? 2f : 1f); p.CableM = F(get, "CableM", p.DispT >= 500f ? 200f : 150f); p.AnchorHoldKn = F(get, "AnchorHoldKn", 40f); p.WeighSec = F(get, "WeighSec", 90f); p.SpringSec = F(get, "SpringSec", 240f); p.GroundPoundPower = F(get, "GroundPoundPower", 1.6f);
            p.BoatLowerSec = F(get, "BoatLowerSec", 300f);
            for (int i = 1; i <= 12; i++)
            {   // Boat1=<submodel> | length | beam | depth | draught | lies in boat n | oars or motor | stern bench | transom | x:y:z of each thole, ...
                string line = get("Boat" + i); if (string.IsNullOrWhiteSpace(line)) break;
                var a = line.Split('|'); if (a.Length < 9) { Plugin.Log($"{name}: Boat{i} needs at least 9 fields"); break; }
                var b = new BoatSpec { Part = a[0].Trim(), L = Num(a[1]), B = Num(a[2]), D = Num(a[3]), Draft = Num(a[4]), On = (int)Num(a[5]), Motor = a[6].Trim().Equals("motor", StringComparison.OrdinalIgnoreCase), SeatZ = Num(a[7]), SternZ = Num(a[8]) };
                if (a.Length > 9) foreach (var q in a[9].Split(',')) { var c = q.Split(':'); if (c.Length == 3) b.Oars.Add(new Vector3(Num(c[0]), Num(c[1]), Num(c[2]))); }
                p.BoatList.Add(b);
            }
            p.Galley = (get("Galley") ?? "").Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            p.EngineDefaultOn = (get("EngineDefault") ?? "").Trim().Equals("on", StringComparison.OrdinalIgnoreCase);
            string gz = get("GZ");
            if (!string.IsNullOrWhiteSpace(gz))
            {
                p.GzTable = new List<float[]>();
                foreach (var pair in gz.Split(','))
                {
                    var ab = pair.Split(':'); if (ab.Length != 2) continue;
                    if (float.TryParse(ab[0].Trim(), NumberStyles.Float, Inv, out float d) && float.TryParse(ab[1].Trim(), NumberStyles.Float, Inv, out float m)) p.GzTable.Add(new[] { d, m });
                }
                p.GzTable.Sort((a, b) => a[0].CompareTo(b[0]));
                if (p.GzTable.Count < 2) p.GzTable = null;
            }
            string tk = get("TelegraphKnots");
            if (!string.IsNullOrWhiteSpace(tk))
            {
                var parts = tk.Split(','); var arr = new float[6];
                for (int i = 0; i < 6; i++) arr[i] = i < parts.Length && float.TryParse(parts[i].Trim(), NumberStyles.Float, Inv, out float f) ? f : p.TelegraphKnots[i];
                p.TelegraphKnots = arr;
            }
            for (int i = 1; i <= 32; i++)
            {
                string line = get("Group" + i); if (string.IsNullOrWhiteSpace(line)) continue;
                var a = line.Split('|'); if (a.Length < 7) { Plugin.Log($"{name}: Group{i} needs at least 7 fields"); continue; }
                var g = new SailGroup
                {
                    Name = a[0].Trim(), Area = Num(a[1]), Z = Num(a[2]), Square = a[3].Trim().ToLowerInvariant().StartsWith("sq"),
                    Order = (int)Num(a[4]), MaxWindKn = Num(a[5]), SetSec = Math.Max(5f, Num(a[6])),
                    ObjectPrefix = a.Length > 8 && a[8].Trim().Length > 0 ? a[8].Trim() : "Sail_" + i
                };
                if (a.Length > 7 && a[7].Trim().Length > 0)
                    foreach (var m in a[7].Split(','))
                    {
                        var ab = m.Split(':'); if (ab.Length == 2) g.Masts[ab[0].Trim()] = Num(ab[1]);
                    }
                if (g.Masts.Count == 0) g.Masts["mast"] = g.Area;
                // 10th field: conditions, e.g. "flank, tws<=14, twa>=80, sided" (studding sails)
                if (a.Length > 9)
                    foreach (var c0 in a[9].Split(','))
                    {
                        string c = c0.Trim().ToLowerInvariant().Replace(" ", "");
                        if (c == "flank") g.FlankOnly = true;
                        else if (c == "sided") g.Sided = true;
                        else if (c.StartsWith("tws<=")) g.MaxTrueWindKn = Num(c.Substring(5));
                        else if (c.StartsWith("twa>=")) g.MinTwaDeg = Num(c.Substring(5));
                        else if (c.Length > 0) Plugin.Log($"{name}: Group{i}: unknown condition '{c}'");
                    }
                p.Groups.Add(g);
            }
            if (p.Groups.Count == 0) { Plugin.Log($"{name}: [Sail] has no groups"); return null; }
            if (p.EngineMaxKn <= 0f) p.EngineMaxKn = 8f;
            if (p.EnginePowerKW <= 0f) p.EnginePowerKW = 0.0f;
            p.HullFromLines();
            if (p.HullK <= 0f) { var keep = p.EnginePowerKW; if (keep <= 0f) p.EnginePowerKW = 0.01f * p.DispT * 10f; p.CalibrateHull(); p.EnginePowerKW = keep; }
            return p;
        }

        static float Num(string s) => float.TryParse(s.Trim(), NumberStyles.Float, Inv, out float f) ? f : 0f;
    }
}
