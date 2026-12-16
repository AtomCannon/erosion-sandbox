using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;

namespace Terrarium.EditorTools
{
    /// <summary>Batch only. Starts a disposable scene and exits the test editor on completion.</summary>
    public sealed class SimulationSmoke
    {
        const string Key = "Terrarium.SimulationSmoke";
        int daysRequested, startingPopulation, nextAudit;
        double firstTime, firstDebt, cpuMs, gpuMs;
        int cpuSamples, gpuSamples, pausedFrame;
        Camera camera;
        readonly FrameTiming[] timing = new FrameTiming[1];

        TerrariumSim sim;
        PeopleWorld life;
        double started, measured;
        int firstDay, firstFrame, lastFrame, errors;
        bool sampling, checkDisk, resuming, provisioning;
        int resumeDay;
        double pausedAt;
        int traced = -1, initialDeer, initialWolves;
        ulong history = 14695981039346656037UL;
        StreamWriter trace;
        string expectedHistory;
        string result;
        System.Collections.IEnumerator diskCheck;

        static int Option(string key, int fallback, int min, int max)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, key);
            if (i < 0) return fallback;
            if (i + 1 == args.Length || !int.TryParse(args[i + 1], out int result) || result < min || result > max)
                throw new ArgumentException(key);
            return result;
        }

        public static void Run()
        {
            if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("Use a fresh graphics-enabled batch editor.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetBool(Key, true);
            EditorApplication.delayCall += () => EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!Application.isBatchMode) return;
            EditorApplication.playModeStateChanged -= OnState;
            EditorApplication.playModeStateChanged += OnState;
        }

        static void OnState(PlayModeStateChange state)
        {
            if (!Application.isBatchMode || state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
            SessionState.EraseBool(Key);
            new SimulationSmoke().StartWorld();
        }

        void StartWorld()
        {
            Application.logMessageReceived += OnLog;
            started = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
            try
            {
                var world = new GameObject("Smoke world");
                world.SetActive(false);
                sim = world.AddComponent<TerrariumSim>();
                daysRequested = Option("-terrariumDays", 30, 1, 365000);
                sim.size = Option("-terrariumSize", 256, 256, 4096);
                if (!Mathf.IsPowerOfTwo(sim.size)) throw new ArgumentException("Size must be a power of two.");
                sim.seed = Option("-terrariumSeed", 31415, 1, 999999);
                sim.speed = Option("-terrariumSpeed", 100, 1, 400);
                provisioning = Option("-terrariumProvisioning", 0, 0, 1) == 1;
                checkDisk = Option("-terrariumDisk", 0, 0, 1) == 1;
                resumeDay = Option("-terrariumResumeDay", 0, 0, daysRequested - 1);
                if (resumeDay > 0 && checkDisk) throw new ArgumentException("Choose a mid-run or final disk check.");
                if ((checkDisk || resumeDay > 0) && Directory.GetFileSystemEntries(SaveSystem.Folder).Length != 0)
                    throw new InvalidOperationException("The disk test requires an empty Saves directory in a disposable host.");
                sim.maxStepsPerFrame = 12;
                // Hold physical time fixed until both asynchronous maps and the founders are ready.
                sim.paused = true;
                life = world.AddComponent<PeopleWorld>();
                life.fitFoundersToLand = Option("-terrariumCrowded", 0, 0, 1) == 0;
                life.people = Option("-terrariumPeople", 1, 0, 1) != 0;
                var args = Environment.GetCommandLineArgs();
                int expected = Array.IndexOf(args, "-terrariumExpect");
                if (expected >= 0) expectedHistory = args[expected + 1];
                trace = new StreamWriter("Library/TerrariumDays.csv");
                trace.WriteLine("day,history,time,eco,plan,societyRng,wildRng,temp,people,deer,wolves,born,hunted,predated,lost,arrived,gather,fish,meat,grain,need,shortfall,spoilage,hungerLoss,crowdLoss,wolfBorn,wolfLost,wolfArrived,starved");
                if (Option("-terrariumRender", 0, 0, 1) == 1)
                {
                    var rig = new GameObject("Smoke camera");
                    rig.SetActive(false);
                    rig.tag = "MainCamera";
                    camera = rig.AddComponent<Camera>();
                    camera.orthographic = true;
                    camera.targetTexture = new RenderTexture(1024, 576, 24);
                    rig.AddComponent<OrbitCamera>().sim = sim;
                    world.AddComponent<TerrariumView>().viewCamera = camera;
                    rig.SetActive(true);
                }
                UnityEngine.Random.InitState(sim.seed);
                world.SetActive(true);
            }
            catch (Exception e) { Fail(e); }
        }

        void OnLog(string message, string trace, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) errors++;
        }

        void Fail(Exception e)
        {
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            trace?.Dispose();
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }

        void CheckStock(float value, string name)
        {
            if (!(value >= -0.0001f) || float.IsInfinity(value))
                throw new InvalidOperationException($"Invalid {name} stock {value} on day {life.CompletedDays}.");
        }

        HashSet<int> Audit(Society society)
        {
            var ids = new HashSet<int>();
            var land = life.Land;
            for (int i = 0; i < land.plantFood.Length; i++)
            {
                CheckStock(land.plantFood[i], "plants");
                CheckStock(land.fish[i], "fish");
                CheckStock(land.forage[i], "forage");
            }
            foreach (var b in society.AllBands)
            {
                CheckStock(b.food, "food");
                CheckStock(b.wood, "wood");
                for (int i = 0; i < b.goods.Length; i++) CheckStock(b.goods[i], ((Good)i).ToString());
                foreach (var p in b.People())
                    if (!p.alive || !ids.Add(p.id)) throw new InvalidOperationException("Invalid living ID " + p.id);
            }
            if (ids.Count != startingPopulation + society.births - society.deaths || ids.Count != society.Population)
                throw new InvalidOperationException($"Population mismatch {startingPopulation} + {society.births} - {society.deaths} vs {ids.Count}.");
            return ids;
        }

        void Snapshot()
        {
            var previous = RenderTexture.active;
            var frame = new Texture2D(1024, 576, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = camera.targetTexture;
                frame.ReadPixels(new Rect(0, 0, 1024, 576), 0, 0);
                frame.Apply();
                File.WriteAllBytes("Library/TerrariumSmoke.png", frame.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(frame);
            }
        }

        static string Average(double ms, int count) => count > 0 ? (ms / count).ToString("F3") : "unavailable";

        void TraceDay()
        {
            if (traced == life.CompletedDays) return;
            int day = life.CompletedDays;
            if (day != traced + 1) throw new InvalidOperationException("Missing day in audit.");
            traced = day;
            var s = life.Society;
            var w = life.Wild;
            if (day == 0)
            {
                w.closedBorders = Option("-terrariumClosed", 0, 0, 1) != 0;
                w.excludeWolves = Option("-terrariumWolves", 1, 0, 1) == 0;
                if (w.excludeWolves) w.herds.RemoveAll(h => h.species == Species.Wolf);
                initialWolves = w.Count(Species.Wolf);
                initialDeer = w.Count(Species.Deer);
                Debug.Log($"Founding wild potential={life.Land.AnnualWildFood():F1} person-days/year fit={life.fitFoundersToLand}");
            }
            int deer = w.Count(Species.Deer), wolves = w.Count(Species.Wolf);
            if (initialDeer + w.deerBorn + w.deerArrived - w.deerHunted - w.deerPredated - w.deerLost != deer)
                throw new InvalidOperationException("Deer ledger mismatch on day " + day);
            if (initialWolves + w.wolfBorn + w.wolfArrived - w.wolfLost != wolves ||
                (w.closedBorders && w.deerArrived + w.wolfArrived != 0) ||
                (w.excludeWolves && wolves != 0) || w.deerHungry + w.deerCrowded > w.deerLost)
                throw new InvalidOperationException("Wildlife ledger mismatch on day " + day);
            // Stable ordered fingerprint of sampled outcomes. Excludes real time, visuals and frame counters.
            void Mix(int v) => history = unchecked((history ^ (uint)v) * 1099511628211UL);
            void Number(float v) => Mix(BitConverter.SingleToInt32Bits(v));
            Mix(day); Mix((int)s.RandomState); Mix((int)w.RandomState);
            Mix((int)life.LandRandomState); Mix((int)sim.Climate.WeatherState);
            Mix(life.Land.version); Mix(life.Structures.planVersion);
            Mix(w.deerBorn); Mix(w.deerHunted); Mix(w.deerPredated); Mix(w.deerLost); Mix(w.deerArrived);
            Number((float)s.gatheredFood); Number((float)s.fishFood); Number((float)s.gameFood);
            Number((float)s.grainFood); Number((float)s.requiredFood); Number((float)s.missingFood);
            Mix(s.births); Mix(s.deaths); Mix(s.starved); Number(sim.Climate.temp);
            foreach (var h in w.herds) { Mix(h.id); Mix(h.count); Number(h.energy); Number(h.pos.x); Number(h.pos.y); }
            foreach (var b in s.AllBands)
            {
                if (day % 365 == 0)
                {
                    float area = 0;
                    foreach (var f in b.fields) area += f.Ha;
                    Debug.Log($"Band audit d={day} tribe={b.tribe.id} settled={b.settled} people={b.Count} ha={area:F1} stores={b.food:F1}");
                }
                if (provisioning && day % 30 == 0)
                {
                    float need = 0, fallow = 0, crop = 0;
                    int low = 0;
                    foreach (var f in b.fields)
                    {
                        if (f.stage == FieldStage.Fallow) fallow += f.Ha;
                        if (f.stage == FieldStage.Growing || f.stage == FieldStage.Ripe) crop += f.Ha;
                    }
                    foreach (var p in b.People()) { need += p.Need; if (p.energy < .3f) low++; }
                    float cover = need > 0 ? b.food / need : 0;
                    Debug.Log(FormattableString.Invariant($"Provision d={day} tribe={b.tribe.id} residents={b.Count} low={low} daysStored={cover:F1} cropHa={crop:F2} fallowHa={fallow:F2}"));
                }
                Number(b.food); Number(b.wood); Number(b.camp.x); Number(b.camp.y);
                foreach (var p in b.People()) { Mix(p.id); Number(p.health); Number(p.energy); Mix((int)p.work); }
            }
            trace.WriteLine(FormattableString.Invariant($"{day},{history:X16},{sim.SimTime:R},{life.Land.version},{life.Structures.planVersion},{s.RandomState},{w.RandomState},{sim.Climate.temp:R},{s.Population},{deer},{wolves},{w.deerBorn},{w.deerHunted},{w.deerPredated},{w.deerLost},{w.deerArrived},{s.gatheredFood:F1},{s.fishFood:F1},{s.gameFood:F1},{s.grainFood:F1},{s.requiredFood:F1},{s.missingFood:F1},{s.spoilage:F1},{w.deerHungry},{w.deerCrowded},{w.wolfBorn},{w.wolfLost},{w.wolfArrived},{s.starved}"));
        }

        void Tick()
        {
            try
            {
                double now = EditorApplication.timeSinceStartup;
                if (errors > 0 || now - started > 600)
                    throw new InvalidOperationException($"Runtime errors={errors}, elapsed={now - started:F2}s.");
                if (diskCheck != null)
                {
                    if (!diskCheck.MoveNext())
                    {
                        diskCheck = null;
                        if (!resuming) { Success(); return; }
                        Debug.Log($"Continued from disk on day {life.CompletedDays}. IO seconds={now - pausedAt:F3}");
                        measured += now - pausedAt;
                        resuming = false;
                        sim.paused = false;
                    }
                    return;
                }
                if (!life || !life.Ready || lastFrame == Time.frameCount) return;
                lastFrame = Time.frameCount;
                TraceDay();
                if (!sampling)
                {
                    startingPopulation = life.Society.Population - life.Society.births + life.Society.deaths;
                    Audit(life.Society);
                    firstTime = sim.SimTime;
                    firstDebt = life.PendingDaySeconds;
                    firstDay = life.CompletedDays;
                    nextAudit = firstDay + 30;
                    firstFrame = Time.frameCount;
                    measured = now;
                    sampling = true;
                    sim.paused = false;
                    return;
                }
                int days = life.CompletedDays - firstDay;
                if (life.DaysProcessedThisFrame > SeasonDayClock.MaxDaysPerFrame)
                    throw new InvalidOperationException("Exceeded daily budget.");
                double owed = sim.SimTime - firstTime + firstDebt - days * (double)sim.Climate.yearLength / 365;
                if (!(Math.Abs(owed - life.PendingDaySeconds) <= .001))
                    throw new InvalidOperationException($"Clock mismatch on day {days}: {owed} vs {life.PendingDaySeconds}");
                if (life.CompletedDays >= nextAudit)
                {
                    Audit(life.Society);
                    nextAudit += 30;
                }
                if (Time.frameCount % 30 == 0 && FrameTimingManager.IsFeatureEnabled())
                {
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, timing) > 0)
                    {
                        if (timing[0].cpuFrameTime > 0) { cpuMs += timing[0].cpuFrameTime; cpuSamples++; }
                        if (timing[0].gpuFrameTime > 0) { gpuMs += timing[0].gpuFrameTime; gpuSamples++; }
                    }
                }
                if (resumeDay > 0 && days == resumeDay)
                {
                    resumeDay = 0;
                    resuming = sim.paused = true;
                    pausedAt = now;
                    diskCheck = CheckDisk(Audit(life.Society));
                    return;
                }
                if (days < daysRequested) return;
                if (pausedFrame == 0)
                {
                    pausedFrame = Time.frameCount;
                    sim.paused = true;
                    return;
                }
                if (life.DaysProcessedThisFrame != 0 || sim.StepsThisFrame != 0 || days != daysRequested)
                    throw new InvalidOperationException("Paused world advanced.");
                if (Time.frameCount - pausedFrame < 3) return;
                var ids = Audit(life.Society);

                trace.Dispose();
                if (expectedHistory != null && !string.Equals(expectedHistory, history.ToString("X16"), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"History mismatch at day {days}: expected {expectedHistory}, got {history:X16}");
                double elapsed = now - measured;
                long allocated = Profiler.GetTotalAllocatedMemoryLong();
                if (camera) Snapshot();
                using var graph = new MemoryStream();
                var refs = new object[] { sim };
                var root = life.Capture();
                GraphSerializer.Save(graph, root, refs);
                graph.Position = 0;
                var copy = (SaveRoot)GraphSerializer.Load(graph, refs, out string report);
                if (report.Length != 0 || copy.day != root.day || copy.dayAcc != root.dayAcc ||
                    copy.climate.WeatherState != root.climate.WeatherState || copy.rng.State != root.rng.State ||
                    copy.wild.RandomState != root.wild.RandomState || copy.society.RandomState != root.society.RandomState ||
                    copy.dayAccCorrection != root.dayAccCorrection || !ids.SetEquals(Audit(copy.society)))
                    throw new InvalidOperationException("Graph round trip failed. " + report);
                using var state = new SnapshotBuffer();
                sim.SaveState(new BinaryWriter(state));
                state.Rewind();
                var reader = new BinaryReader(state);
                var (size, scenario, seed, version) = TerrariumSim.PeekState(reader);
                sim.LoadState(reader, size, scenario, seed, version);
                life.Restore(copy);
                if (errors > 0 || state.Position != state.Length || life.CompletedDays != root.day ||
                    life.PendingDaySeconds != root.dayAcc || !ids.SetEquals(Audit(life.Society)))
                    throw new InvalidOperationException("GPU and living-world restore failed.");
                result = $"Terrarium smoke passed. size={sim.N} seed={sim.seed} days={days} speed={sim.speed} " +
                    $"render={(bool)camera} startSeconds={firstTime:F3} initial={startingPopulation} births={life.Society.births} deaths={life.Society.deaths} " +
                    $"starved={life.Society.starved} cpuFrameMs={Average(cpuMs, cpuSamples)} gpuFrameMs={Average(gpuMs, gpuSamples)} " +
                    $"frames={Time.frameCount - firstFrame} seconds={elapsed:F3} days/s={days / elapsed:F2} " +
                    $"people={life.Society.Population} deer={life.Wild.Count(Species.Deer)} " +
                    $"allocatedMiB={allocated / 1048576} graphBytes={graph.Length} history={history:X16}";
                if (checkDisk) diskCheck = CheckDisk(ids);
                else Success();
            }
            catch (Exception e) { Fail(e); }
        }

        string StateDigest()
        {
            using var hash = System.Security.Cryptography.SHA256.Create();
            using var stream = new System.Security.Cryptography.CryptoStream(
                Stream.Null, hash, System.Security.Cryptography.CryptoStreamMode.Write);
            using var writer = new BinaryWriter(stream);
            sim.SaveState(writer);
            writer.Flush();
            stream.FlushFinalBlock();
            return BitConverter.ToString(hash.Hash);
        }

        System.Collections.IEnumerator CheckDisk(HashSet<int> ids)
        {
            var storage = sim.gameObject.AddComponent<SaveSystem>();
            storage.autosave = false;
            string name = "Smoke-" + Guid.NewGuid().ToString("N");
            var before = life.Capture();
            string digest = StateDigest();
            float seconds = sim.SimTime;
            storage.Save(name);
            while (storage.Busy) yield return null;
            if (storage.saves.Count != 1) throw new InvalidOperationException("Save failed. " + storage.status);
            var header = storage.saves[0];
            if (header.name != name || header.seed != sim.seed || header.size != sim.N ||
                header.people != ids.Count || header.bytes <= 0)
                throw new InvalidOperationException("Disk header mismatch.");

            // Ensure an accidental no-op load cannot pass by comparing the world to itself.
            life.Society.births++;
            storage.Load(header);
            while (storage.Busy) yield return null;
            var after = life.Capture();
            if (ReferenceEquals(before.society, after.society) || sim.SimTime != seconds ||
                before.day != after.day || before.dayAcc != after.dayAcc ||
                before.dayAccCorrection != after.dayAccCorrection || !ids.SetEquals(Audit(after.society)))
                throw new InvalidOperationException("Compressed save restore failed. " + storage.status);
            if (digest != StateDigest())
                throw new InvalidOperationException("Physical snapshot differs after disk restore.");
            if (!resuming) result += $" diskBytes={header.bytes}";
        }

        void Success()
        {
            if (errors > 0) throw new InvalidOperationException("Errors during restore.");
            Debug.Log(result);
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            EditorApplication.Exit(0);
        }
    }
}
