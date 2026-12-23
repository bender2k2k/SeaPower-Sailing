using System;

namespace Sail
{
    /// <summary>
    /// The game's wind is steady (8 directions, speed from the sea state). The plugin adds gusts, shifts, squalls and the
    /// rare white squall around it. Advanced in fixed 0.5 s steps of game time from a per-ship seed, so every client in
    /// multiplayer sees the same sequence.
    /// </summary>
    internal class Gusts
    {
        const float Step = 0.5f;
        readonly Random _r;
        double _t;                 // game time already simulated
        float _g, _dir;            // gust factor, direction shift (deg)
        float _sqT, _sqLen, _sqPeak, _sq;
        float _wT = -1f, _wOn, _wPk, _wLen, _white;
        public float Factor { get; private set; } = 1f;     // multiplies the game's wind speed
        public float Shift => _dir;
        public bool WhiteSquall => _wT >= 0f;
        public bool Squall => _sqT > 0f;
        public event Action OnWhiteSquall;

        /// <summary>0 = clear sky .. 1 = overcast with rain and thunder (see <see cref="WeatherFactor"/>).</summary>
        public float Weather { get; set; } = 0.5f;
        public float ShiftSd => 1.5f + 6.5f * Weather;      // typical size of the wind shifts, degrees

        public Gusts(int seed) { _r = new Random(seed); }

        /// <summary>How unsettled the sky is: cloud cover, rain, thunder (the same on every client).</summary>
        public static float WeatherFactor(string cover, bool rain, bool thunder, bool fog)
        {
            string c = (cover ?? "").ToLowerInvariant();
            float w = c.StartsWith("clear") ? 0f : c.StartsWith("scattered") ? 0.25f : c.StartsWith("broken") ? 0.5f : c.StartsWith("overcast") ? 0.7f : 0.35f;
            if (fog) w = Math.Max(0f, w - 0.15f);           // fog: still air, steady wind
            if (rain) w += 0.2f;
            if (thunder) w += 0.3f;
            return Math.Min(1f, w);
        }

        double Gauss() { double u1 = 1.0 - _r.NextDouble(), u2 = _r.NextDouble(); return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2); }

        /// <summary>Advance to game time <paramref name="now"/>; baseKn is the game's wind.</summary>
        public void Advance(double now, float baseKn)
        {
            if (now < _t) _t = now;                 // mission reload
            if (now - _t > 600.0) _t = now - 600.0; // long jump (time compression): do not replay hours
            // the sky sets the mood of the wind: steady under a clear sky, gusty and shifty under a front, squally in a thunderstorm
            float w = Weather;
            float sigma = Plugin.GustStrength.Value * (0.45f + 1.1f * w);
            double sqRate = Plugin.SquallsPerHour.Value * (0.15 + 1.85 * w * w) / 3600.0;
            double whiteRate = baseKn >= 13f ? Plugin.WhiteSquallsPer100Hours.Value * (0.2 + 2.8 * w * w) / 360000.0 : 0.0;
            const float shiftTau = 240f;                      // shifts come and go over a few minutes, not every puff
            float shiftK = ShiftSd * (float)Math.Sqrt(2.0 * Step / shiftTau);
            while (_t + Step <= now)
            {
                _t += Step;
                const float th = 1f / 20f;
                _g += (float)(-th * _g * Step + sigma * Math.Sqrt(2.0 * th * Step) * Gauss());
                _dir += (float)(-Step / shiftTau * _dir + shiftK * Gauss());
                if (_sqT <= 0f && _r.NextDouble() < sqRate * Step)
                { _sqT = (float)(40 + 80 * _r.NextDouble()); _sqLen = _sqT; _sqPeak = (0.3f + 0.25f * w) * (float)(0.6 + 0.4 * _r.NextDouble()); }
                if (_sqT > 0f)
                {
                    _sqT -= Step; float p = 1f - _sqT / _sqLen;
                    _sq = _sqPeak * (p < 0.5f ? Math.Min(1f, p * 6f) : Math.Min(1f, (1f - p) * 3f));
                }
                else _sq = 0f;
                if (_wT < 0f && whiteRate > 0 && _r.NextDouble() < whiteRate * Step)
                {
                    _wT = 0f; _wOn = (float)(3 + 3 * _r.NextDouble()); _wPk = (float)(1.0 + 0.6 * _r.NextDouble()); _wLen = (float)(60 + 60 * _r.NextDouble());
                    OnWhiteSquall?.Invoke();
                }
                _white = 0f;
                if (_wT >= 0f)
                {
                    _wT += Step; _white = _wPk * Math.Min(1f, _wT / _wOn) * Math.Min(1f, (_wLen - _wT) / 30f);
                    if (_wT > _wLen) { _wT = -1f; _white = 0f; }
                }
                Factor = Math.Max(0.2f, 1f + _g + _sq + Math.Max(0f, _white));
            }
        }

        /// <summary>Debug: start a white squall now.</summary>
        public void ForceWhiteSquall() { _wT = 0f; _wOn = 4f; _wPk = 1.5f; _wLen = 90f; OnWhiteSquall?.Invoke(); }
    }
}
