using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    public enum Weather { Clear, Cloudy, Rain, Storm }

    /// <summary>
    /// Seasons, the weather chain (clear, cloudy, rain, storm) and the large-scale conditions it sets
    /// for the atmosphere: wind, the humidity of incoming air, fronts and convection. Also the slow
    /// variability between years (droughts, warm and cold years) and rare events: bark-beetle
    /// outbreaks and earthquakes. Where rain actually falls is decided by the atmosphere model.
    /// </summary>
    public sealed class Climate
    {
        public float yearLength = 2400f;      // simulated seconds per year (the season clock)
        public bool auto = true;
        [Tooltip("Yearly mean temperature at sea level, in Celsius. Winters at the shore reach about mean - 10.")]
        public float meanTemp = 9f;
        [Tooltip("Lightning flashes in storms (off: they were jarring). Strikes still start fires.")]
        public bool lightning = false;
        public float temp = 12, precip, cloud, wave, flash, light = 1, grow = 1;
        public Weather state = Weather.Clear;
        public Color grass = new Color(.42f, .52f, .24f);
        public float simTime;

        // ---- conditions for the atmosphere
        /// <summary>Direction the wind blows toward, in map cells (unit), and its speed in m/s.</summary>
        public Vector2 windDir = new Vector2(1, 0);
        public float windSpeed = 6, rh = .6f, front, conv, stormWind, inversion;
        public float prevailing;              // angle of the prevailing wind (radians)
        // ---- variability between years
        public float dryYear, warmYear;
        public int year = 1;
        // ---- rare events
        public Vector4 insect;                // x, z, radius (cells), strength
        int insectYears;
        public float quake, quakeMagnitude, pendingSlip;
        public string lastEvent = ""; public float lastEventTime = -999;

        float tOff, stTimer = 20, windTarget = 6, angTarget, angOff;
        float tc, tw, tt, trh, tfront, tconv;

        // Private stream keeps camera/UI randomness out of weather and lightning.
        internal Rng weather = new Rng(23);
        public uint WeatherState => weather.State;
        float Range(float lo, float hi) => lo + (hi - lo) * weather.Next();

        public void Reset(int seed)
        {
            weather = new Rng(seed * 47 + 23);
            temp = 12; grow = 1; simTime = 0; angTarget = inversion = 0;
            precip = cloud = wave = flash = tOff = front = conv = stormWind = 0; state = Weather.Clear; stTimer = 20; light = 1;
            var r = new System.Random(seed * 13 + 5);
            prevailing = (float)r.NextDouble() * Mathf.PI * 2;
            angOff = 0; windSpeed = windTarget = 6; rh = .6f;
            dryYear = warmYear = 0; year = 1; insect = Vector4.zero; insectYears = 0;
            quake = 0; pendingSlip = 0; lastEvent = ""; lastEventTime = -999; notices.Clear();
            windDir = new Vector2(Mathf.Cos(prevailing), Mathf.Sin(prevailing));
        }

        // Use the timestamp of the event, even if a later frame is processing it.
        public float PhaseAt(double seconds)
        {
            double years = seconds / yearLength + .1;
            return System.Math.Min(.99999994f, (float)(years - System.Math.Floor(years)));
        }

        public int YearAt(double seconds) => (int)System.Math.Floor(seconds / yearLength + .1) + 1;
        public float Phase => PhaseAt(simTime);
        public int Year => YearAt(simTime);
        public int SeasonIndex => Mathf.FloorToInt(Phase * 4) % 4;
        public string SeasonName
        {
            get
            {
                float p = Phase * 4; int si = Mathf.FloorToInt(p) % 4; int sub = Mathf.Min(2, Mathf.FloorToInt((p - Mathf.Floor(p)) * 3));
                return new[] { "Early", "Mid", "Late" }[sub] + " " + new[] { "spring", "summer", "autumn", "winter" }[si];
            }
        }
        public bool Snowing => temp < 0 && precip > .2f;
        public string WeatherName
        {
            get
            {
                if (Snowing) return state == Weather.Storm ? "Blizzard" : "Snow";
                if (state == Weather.Clear && conv > .3f) return "Thunderheads";
                return state.ToString();
            }
        }

        /// <summary>Something that happened, for the notices under the status bar and the chronicle. Notices
        /// with a place can be clicked to fly the camera there.</summary>
        public sealed class Notice { public string text; public float simTime, realTime; public int year, day; public bool hasPlace; public Vector2 cell; }
        public readonly List<Notice> notices = new List<Notice>();
        public int DayOfYear => Mathf.FloorToInt(Phase * 365f) + 1;

        public void Event(string what, double now, Vector2? at = null)
        {
            lastEvent = what; lastEventTime = (float)now;
            notices.Add(new Notice { text = what, simTime = (float)now, realTime = Time.unscaledTime,
                year = YearAt(now), day = Mathf.FloorToInt(PhaseAt(now) * 365f) + 1, hasPlace = at.HasValue, cell = at ?? default });
            if (notices.Count > 400) notices.RemoveAt(0);
        }

        static readonly float[] SeasonWet = { .55f, .35f, .6f, .45f };
        static readonly float[] WindByWeather = { 4f, 7f, 10f, 19f };
        static readonly float[] CloudByWeather = { 0, .5f, .8f, 1 };
        static readonly float[] WaveByWeather = { 0, .03f, .1f, .38f };
        static readonly float[] OffsetByWeather = { 0, -1, -2.5f, -4 };
        static readonly float[] HumidityByWeather = { .55f, .84f, .93f, .97f };
        static readonly float[] FrontByWeather = { 0, .25f, .75f, 1 };
        static readonly float[] ConvectionByWeather = { .25f, .35f, .35f, .9f };
        static readonly Color[] GrassBySeason = { new Color(.40f, .56f, .24f), new Color(.42f, .50f, .23f), new Color(.58f, .50f, .25f), new Color(.47f, .44f, .33f) };

        /// <summary>Advance by dts simulated seconds. morph = landscape years per calendar year.</summary>
        public void Step(float dts, float now, int N, float morph)
        {
            simTime = now;
            int si = SeasonIndex;
            float summer = Mathf.Clamp01(Mathf.Cos(2 * Mathf.PI * (Phase - .375f)));
            // a new year: is it a drought year, a wet one, warm or cold? (with some memory of the last)
            if (Year != year)
            {
                year = Year;
                dryYear = Mathf.Clamp(dryYear * .4f + (weather.Next() - .5f) * 1.6f, -1, 1);
                warmYear = Mathf.Clamp(warmYear * .3f + (weather.Next() - .5f) * 2.4f, -2, 2);
                if (insectYears > 0 && --insectYears == 0) insect = Vector4.zero;
                else if (insectYears == 0 && dryYear + warmYear * .3f > .35f && weather.Next() < .5f)
                {
                    insectYears = 2 + (int)(weather.Next() * 3);
                    insect = new Vector4(Range(.15f, .85f) * N, Range(.15f, .85f) * N, Range(.12f, .3f) * N, Range(.5f, 1f));
                    Event("Bark beetles are spreading through the conifers", now);
                }
                if (dryYear > .6f) Event("A drought year", now);
            }
            if (auto)
            {
                stTimer -= dts;
                if (stTimer <= 0)
                {
                    stTimer = 60 + weather.Next() * 120;
                    float wet = SeasonWet[si] * (1 - .45f * dryYear), r = weather.Next();
                    if (weather.Next() > .3f)
                        state = r < .06f + .1f * wet * (si == 1 ? 1.7f : 1) ? Weather.Storm : r < .1f + .6f * wet ? Weather.Rain : r < .72f ? Weather.Cloudy : Weather.Clear;
                    windTarget = WindByWeather[(int)state] * (.7f + .6f * weather.Next());
                    angTarget = (weather.Next() - .5f) * (state == Weather.Clear ? 2.2f : 1.0f);
                }
            }
            else state = Weather.Clear;
            int s = (int)state;
            float k = 1 - Mathf.Exp(-dts / 20);
            tc = CloudByWeather[s]; tw = WaveByWeather[s]; tt = OffsetByWeather[s];
            trh = HumidityByWeather[s] - .1f * dryYear;
            tfront = FrontByWeather[s];
            // convection: warm-season showers and thunderstorms, strongest in storms and on hot afternoons
            tconv = ConvectionByWeather[s] * Mathf.Clamp01((temp - 10) / 12) * (.4f + .6f * summer);
            cloud += (tc - cloud) * k; wave += (tw - wave) * k; tOff += (tt - tOff) * k;
            rh += (trh - rh) * k; front += (tfront - front) * k; conv += (tconv - conv) * k;
            windSpeed += (windTarget - windSpeed) * k; angOff += (angTarget - angOff) * k * .5f;
            float ang = prevailing + angOff;
            windDir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            stormWind = state == Weather.Storm ? Mathf.Clamp01((windSpeed - 14) / 10) : 0;
            inversion = Mathf.Clamp01(1 - windSpeed / 7) * (1 - cloud);
            temp = meanTemp + warmYear + 10 * Mathf.Cos(2 * Mathf.PI * (Phase - .375f)) + tOff;
            precip = Mathf.Clamp01(front * rh * 1.2f - .3f + conv * .5f);   // nominal, for names; the atmosphere decides
            light = 1 - .25f * cloud;
            grow = Noise.Sm(2, 14, temp);
            grass = LerpKeys(Phase, GrassBySeason);
            // rare earthquakes on the fault, about one strong one every 400 landscape years
            if (weather.Next() < dts / yearLength * morph / 400f) Quake(5.5f + weather.Next() * 1.5f, now);
        }

        /// <summary>Start an earthquake of a given magnitude: shaking, and a slip on the fault.</summary>
        public void Quake(float magnitude, float now)
        {
            quakeMagnitude = magnitude;
            quake = 4 + (magnitude - 5) * 3;                      // seconds of strong shaking
            pendingSlip += Mathf.Pow(10, (magnitude - 6.5f) * .5f) * 1.2f;   // metres of offset, ~1 m at M6.5
            Event($"Magnitude {magnitude:0.0} earthquake", now);
        }

        /// <summary>Per rendered frame: fade shaking and lightning.</summary>
        public void Animate(float dt) { flash = Mathf.Max(0, flash - dt * 4); quake = Mathf.Max(0, quake - dt); }

        public float Shaking => Mathf.Clamp01(quake / 3) * Mathf.Clamp01((quakeMagnitude - 4.5f) / 2.5f);

        static Color LerpKeys(float ph, Color[] keys)
        {
            float p = Mathf.Repeat(ph + 1 - .125f, 1) * 4; int i = Mathf.FloorToInt(p); float t = p - i;
            return Color.Lerp(keys[i % 4], keys[(i + 1) % 4], t);
        }
    }
}
