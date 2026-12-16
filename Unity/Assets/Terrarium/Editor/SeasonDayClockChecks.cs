using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Terrarium.EditorTools
{
    /// <summary>Runs in the editor or with -executeMethod Terrarium.EditorTools.SeasonDayClockChecks.Run.</summary>
    public static class SeasonDayClockChecks
    {
        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static int Drain(ref SeasonDayClock clock, double elapsed, double year = 365)
        {
            clock.BeginFrame(elapsed);
            int days = 0;
            while (clock.TryConsume(year))
                Require(++days <= 40, "Frame limit exceeded.");
            Require(days == clock.ProcessedThisFrame, "Incorrect frame diagnostics.");
            return days;
        }

        [MenuItem("Terrarium/Diagnostics/Check Season Day Clock")]
        public static void Run()
        {
            SeasonDayClock c = default;
            Require(Drain(ref c, .5) == 0 && c.PendingSeconds == .5, "Fraction lost.");
            Require(Drain(ref c, .5) == 1 && c.PendingSeconds == 0, "Boundary counted incorrectly.");
            Require(Drain(ref c, 40.5) == 40 && c.PendingSeconds == .5, "Remainder lost at cap.");
            c = default;
            Require(Drain(ref c, 105.25) == 40 && c.PendingSeconds == 65.25, "Debt lost at cap.");
            Require(Drain(ref c, 0) == 40 && c.PendingSeconds == 25.25, "Second frame debt.");
            Require(Drain(ref c, 0) == 25 && c.PendingSeconds == .25, "Third frame debt.");
            Require(Drain(ref c, .75) == 1 && c.PendingSeconds == 0, "New elapsed time lost.");
            foreach (double invalid in new[] { 0, -1, double.NaN, double.PositiveInfinity })
                Require(Drain(ref c, 1, invalid) == 0, "Invalid year advanced the clock.");
            Require(c.PendingSeconds == 4, "Invalid year discarded elapsed seconds.");
            foreach (double invalid in new[] { -1, double.NaN, double.PositiveInfinity })
            {
                try { c.BeginFrame(invalid); throw new InvalidOperationException("Bad elapsed time accepted."); }
                catch (ArgumentOutOfRangeException) { }
                Require(c.PendingSeconds == 4, "Bad elapsed time poisoned queue.");
            }

            // 1,000 years of scheduler arithmetic, independent of machine frame rate.
            c = default;
            int total = 0;
            for (int i = 0; i < 1000; i++)
            {
                total += Drain(ref c, 2400, 2400);
                while (c.ProcessedThisFrame == 40) total += Drain(ref c, 0, 2400);
                Require(total == (i + 1) * 365 && c.PendingSeconds == 0, "Year drift.");
            }

            var climate = new Climate { yearLength = 365, simTime = 340 };
            c = default;
            c.BeginFrame(340);
            Require(c.TryConsume(365), "Queue should start on day one.");
            double first = climate.simTime - c.PendingSeconds;
            Require(first == 1 && climate.PhaseAt(first) < .25f, "Backlog did not start in spring.");
            climate.Event("test", first);
            Require(climate.notices[0].year == 1 && climate.notices[0].day == 38 &&
                climate.Year == 2 && climate.simTime == 340, "Notice lost historical date.");
            Require(climate.YearAt(328.5) == 2 && climate.PhaseAt(328.5) == 0, "Year rollover.");

            c = SeasonDayClock.Restore(new SaveRoot { dayAcc = 105.25f });
            Require(Drain(ref c, 0) == 40 && c.PendingSeconds == 65.25, "Legacy clock read failed.");
            c.BeginFrame(.00000001);
            var root = new SaveRoot { day = 40 };
            c.Capture(root);
            using var graph = new MemoryStream();
            GraphSerializer.Save(graph, root, Array.Empty<object>());
            graph.Position = 0;
            var copy = (SaveRoot)GraphSerializer.Load(graph, Array.Empty<object>(), out string report);
            var restored = SeasonDayClock.Restore(copy);
            Require(report.Length == 0 && copy.day == 40 && restored.PendingSeconds == c.PendingSeconds,
                "Save lost sub-float queue precision.");
            Require(Drain(ref restored, 0) == 40 && Drain(ref restored, 0) == 25, "Restored debt.");
            try { SeasonDayClock.Restore(new SaveRoot { dayAcc = float.NaN }); throw new InvalidOperationException("Bad save accepted."); }
            catch (InvalidDataException) { }
            CheckWeather();
            CheckReplacement();
            using var snapshot = new SnapshotBuffer();
            byte[] source = new byte[5 * 1024 * 1024 + 13];
            new System.Random(701).NextBytes(source);
            snapshot.WriteByte(42);
            snapshot.Write(source, 0, source.Length);
            snapshot.Rewind();
            Require(snapshot.ReadByte() == 42, "Snapshot prefix mismatch.");
            var target = new byte[source.Length];
            Require(snapshot.Read(target, 0, target.Length) == target.Length && snapshot.ReadByte() == -1,
                "Snapshot boundary mismatch.");
            Require(System.Linq.Enumerable.SequenceEqual(source, target), "Snapshot block corruption.");
            Debug.Log("Terrarium season-day clock, calendar, graph and save replacement checks passed.");
        }

        static void CheckWeather()
        {
            var a = new Climate();
            var b = new Climate();
            a.Reset(31415);
            b.Reset(31415);
            var saved = UnityEngine.Random.state;
            try
            {
                for (int i = 0; i < 1000; i++)
                {
                    a.Step(TerrariumSim.DT, i * TerrariumSim.DT, 256, 20);
                    _ = UnityEngine.Random.value;
                    b.Step(TerrariumSim.DT, i * TerrariumSim.DT, 256, 20);
                    Require(a.WeatherState == b.WeatherState && a.state == b.state && a.temp == b.temp,
                        "Global random draws affected weather.");
                }
            }
            finally { UnityEngine.Random.state = saved; }
        }

        static void CheckReplacement()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".terra");
            string tmp = path + ".part";
            try
            {
                File.WriteAllText(tmp, "original");
                SaveSystem.CommitSave(tmp, path);
                try { SaveSystem.CommitSave(tmp, path); throw new InvalidOperationException("Missing replacement accepted."); }
                catch (IOException) { }
                Require(File.ReadAllText(path) == "original", "Interrupted commit lost prior save.");
                File.WriteAllText(tmp, "updated");
                SaveSystem.CommitSave(tmp, path);
                Require(File.ReadAllText(path) == "updated" && !File.Exists(tmp), "Replacement failed.");
            }
            finally { File.Delete(tmp); File.Delete(path); }
        }
    }
}
