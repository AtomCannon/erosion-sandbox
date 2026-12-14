using UnityEngine;

namespace Terrarium
{
    public enum Weather { Clear, Cloudy, Rain, Storm }

    /// <summary>Seasons, temperature and a simple weather chain (clear, cloudy, rain, storm).</summary>
    public sealed class Climate
    {
        public float yearLength = 2400f;      // simulated seconds per year
        public bool auto = true;
        [Tooltip("Yearly mean temperature at sea level, in Celsius. Winters at the shore reach about mean - 10.")]
        public float meanTemp = 9f;
        [Tooltip("Lightning flashes in storms (off for now: they were jarring).")]
        public bool lightning = false;
        public float temp = 12, precip, cloud, wave, flash, light = 1, grow = 1;
        public Weather state = Weather.Clear;
        public Color grass = new Color(.42f, .52f, .24f);
        float tOff, stTimer = 20;
        public float simTime;

        public void Reset() { precip = cloud = wave = flash = tOff = 0; state = Weather.Clear; stTimer = 20; light = 1; }

        public float Phase => Mathf.Repeat(simTime / yearLength + .1f, 1f);
        public int Year => Mathf.FloorToInt(simTime / yearLength + .1f) + 1;
        public int SeasonIndex => Mathf.FloorToInt(Phase * 4) % 4;
        public string SeasonName
        {
            get
            {
                float p = Phase * 4; int si = Mathf.FloorToInt(p) % 4; int sub = Mathf.Min(2, Mathf.FloorToInt((p - Mathf.Floor(p)) * 3));
                return new[] { "Early", "Mid", "Late" }[sub] + " " + new[] { "spring", "summer", "autumn", "winter" }[si];
            }
        }
        public bool Snowing => temp < 0 && precip > .0002f;
        public string WeatherName
        {
            get
            {
                if (Snowing) return state == Weather.Storm ? "Blizzard" : "Snow";
                if (state == Weather.Rain && precip < .0002f) return "Rain clouds";
                return state.ToString();
            }
        }

        /// <summary>Advance by dts simulated seconds.</summary>
        public void Step(float dts, float now)
        {
            simTime = now;
            int si = SeasonIndex;
            if (auto)
            {
                stTimer -= dts;
                if (stTimer <= 0)
                {
                    stTimer = 35 + Random.value * 60;
                    float wet = new[] { .55f, .35f, .6f, .45f }[si], r = Random.value;
                    if (Random.value > .35f)
                        state = r < .06f + .1f * wet * (si == 1 ? 1.7f : 1) ? Weather.Storm : r < .1f + .6f * wet ? Weather.Rain : r < .7f ? Weather.Cloudy : Weather.Clear;
                }
            }
            else state = Weather.Clear;
            int s = (int)state;
            float tp = new[] { 0, 0, .0004f, .0011f }[s], tc = new[] { 0, .5f, .8f, 1 }[s], tw = new[] { 0, .03f, .1f, .38f }[s], tt = new[] { 0, -1, -2.5f, -4 }[s];
            float k = 1 - Mathf.Exp(-dts / 10);
            precip += (tp - precip) * k; cloud += (tc - cloud) * k; wave += (tw - wave) * k; tOff += (tt - tOff) * k;
            temp = meanTemp + 10 * Mathf.Cos(2 * Mathf.PI * (Phase - .375f)) + tOff;
            light = 1 - .42f * cloud;
            grow = Noise.Sm(2, 14, temp);
            if (lightning && state == Weather.Storm && precip > .0006f && Random.value < dts * .05f) flash = 1;
            grass = LerpKeys(Phase, new[] { new Color(.40f, .56f, .24f), new Color(.42f, .50f, .23f), new Color(.58f, .50f, .25f), new Color(.47f, .44f, .33f) });
        }

        /// <summary>Per rendered frame: fade lightning.</summary>
        public void Animate(float dt) { flash = Mathf.Max(0, flash - dt * 4); }

        static Color LerpKeys(float ph, Color[] keys)
        {
            float p = Mathf.Repeat(ph + 1 - .125f, 1) * 4; int i = Mathf.FloorToInt(p); float t = p - i;
            return Color.Lerp(keys[i % 4], keys[(i + 1) % 4], t);
        }
    }
}
