using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace Sail
{
    /// <summary>
    /// Wind shadow ("stealing the wind"): a ship under sail leaves a cone of disturbed, weaker air to leeward. A sailing
    /// ship inside another's cone gets less wind: up to WindShadowMax (55%) right under her lee with all plain sail set,
    /// fading to nothing at 10 mast heights downwind and at the edges of the cone (half the rig's span plus 15% of the
    /// distance on each side). The shadows of several ships combine.
    /// </summary>
    internal static class Shadow
    {
        public static float Factor(SailShip me)
        {
            float max = Mathf.Clamp01(Plugin.WindShadowMax.Value); if (max <= 0f) return 1f;
            var tb = ((Component)me.Unit).transform; Vector3 pb = tb.position;
            Vector3 down = -me.WindFrom; down.y = 0f; if (down.sqrMagnitude < 1e-6f) return 1f; down.Normalize();
            float f = 1f; string by = null; float worst = 0f;
            foreach (var kv in Runner.Ships)
            {
                var a = kv.Value; if (a == null || ReferenceEquals(a, me) || a.Unit == null || a.Unit.IsDestroyed) continue;
                float set = a.SetShare(); if (set <= 0.02f) continue;
                float H = Mathf.Max(10f, a.TopM());
                Vector3 d = (pb - ((Component)a.Unit).transform.position) * Constants.UNITY_TO_METER; d.y = 0f;
                float along = Vector3.Dot(d, down); if (along <= 0f || along > 10f * H) continue;
                float lat = (d - down * along).magnitude;
                float w = 0.6f * H + 0.15f * along;
                if (lat >= w) continue;
                float deficit = max * set * (1f - along / (10f * H)) * (1f - lat / w);
                f *= 1f - deficit;
                if (deficit > worst) { worst = deficit; by = a.Name; }
            }
            me.ShadowBy = worst > 0.05f ? by : null;
            return f;
        }
    }
}
