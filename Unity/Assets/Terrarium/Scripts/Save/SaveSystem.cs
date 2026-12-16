using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;

namespace Terrarium
{
    /// <summary>What a save file says about itself, readable without loading the world.</summary>
    [Serializable]
    public sealed class SaveHeader
    {
        public string name, savedAt, scenario;
        public int year, day, size, seed, people, civs, villages;
        public bool auto;
        [NonSerialized] public string path; [NonSerialized] public long bytes; [NonSerialized] public Texture2D thumb;
    }

    /// <summary>
    /// Saves and loads whole simulations: the engine's textures, the climate, the land summaries, every
    /// herd, person, household, settlement and civilization, and the yearly snapshots. Files are written
    /// compressed on a worker thread so the world keeps running. In the editor they go to a "Saves"
    /// folder beside the project's Assets; in a build, to the player's data folder. Autosaves every
    /// few years, keeping the last three.
    /// </summary>
    [RequireComponent(typeof(TerrariumSim))]
    public sealed class SaveSystem : MonoBehaviour
    {
        const string Magic = "TERRARIUM-SAVE";
        const int FormatVersion = 1;
        public bool autosave = true;
        public int autosaveYears = 5;
        public string status = ""; public float statusTime = -99;
        public bool Busy { get; private set; }
        public readonly List<SaveHeader> saves = new List<SaveHeader>();

        TerrariumSim sim; PeopleWorld life; int lastAutoYear = 1;

        public static string Folder
        {
            get
            {
                string f = Application.isEditor ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Saves")) : Path.Combine(Application.persistentDataPath, "Saves");
                Directory.CreateDirectory(f);
                return f;
            }
        }

        void OnEnable()
        {
            sim = GetComponent<TerrariumSim>(); life = GetComponent<PeopleWorld>();
            sim.Generated += () => lastAutoYear = sim.Climate.year;
            Refresh();
        }

        void Say(string s) { status = s; statusTime = Time.unscaledTime; }

        void Update()
        {
            if (!autosave || Busy || !life || !life.Ready) return;
            int y = sim.Climate.year;
            if (y >= lastAutoYear + autosaveYears) { lastAutoYear = y; StartCoroutine(SaveRoutine($"Autosave year {y}", true)); }
        }

        // ---------------------------------------------------------------- listing
        public void Refresh()
        {
            foreach (var s in saves) if (s.thumb) Destroy(s.thumb);
            saves.Clear();
            foreach (var p in Directory.GetFiles(Folder, "*.terra"))
            {
                try
                {
                    using var fs = File.OpenRead(p);
                    var h = ReadHeader(fs, out var thumb);
                    h.path = p; h.bytes = fs.Length;
                    if (thumb != null && thumb.Length > 0) { h.thumb = new Texture2D(2, 2) { hideFlags = HideFlags.DontSave }; h.thumb.LoadImage(thumb); }
                    saves.Add(h);
                }
                catch { }
            }
            saves.Sort((a, b) => string.CompareOrdinal(b.savedAt, a.savedAt));
        }

        static SaveHeader ReadHeader(Stream s, out byte[] thumb)
        {
            var r = new BinaryReader(s);
            if (r.ReadString() != Magic) throw new InvalidDataException("Not a terrarium save");
            r.ReadInt32();
            var h = JsonUtility.FromJson<SaveHeader>(r.ReadString());
            int tl = r.ReadInt32(); thumb = r.ReadBytes(tl);
            return h;
        }

        public void Delete(SaveHeader h)
        {
            try { File.Delete(h.path); } catch (Exception e) { Say("Could not delete: " + e.Message); }
            Refresh();
        }

        // ---------------------------------------------------------------- saving
        public void Save(string name) { if (!Busy && life && life.Ready) StartCoroutine(SaveRoutine(name, false)); }

        static string Safe(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Trim().Length == 0 ? "Untitled" : name.Trim();
        }

        IEnumerator SaveRoutine(string name, bool auto)
        {
            Busy = true; Say("Saving…");
            byte[] thumb = null;
            // A batch editor has no Game View or end-of-frame screenshot to wait for.
            if (!Application.isBatchMode)
            {
                // a small picture for the list, without the interface
                var ui = GetComponent<TerrariumUI>(); bool wasHidden = ui && ui.hidden; if (ui) ui.hidden = true;
                yield return new WaitForEndOfFrame();
                try
                {
                    var shot = ScreenCapture.CaptureScreenshotAsTexture();
                    var rt = RenderTexture.GetTemporary(320, 180, 0);
                    Graphics.Blit(shot, rt);
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var small = new Texture2D(320, 180, TextureFormat.RGB24, false);
                    small.ReadPixels(new Rect(0, 0, 320, 180), 0, 0); small.Apply();
                    RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
                    thumb = small.EncodeToJPG(80);
                    Destroy(shot); Destroy(small);
                }
                catch { }
                if (ui) ui.hidden = wasHidden;
            }

            var soc = life.Society; int villages = 0, civs = 0;
            if (soc != null) { civs = soc.tribes.Count; foreach (var b in soc.AllBands) if (b.settled) villages++; }
            var h = new SaveHeader
            {
                name = name, savedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), scenario = WorldGen.Name(sim.scenario),
                year = sim.Climate.year, day = sim.Climate.DayOfYear, size = sim.N, seed = sim.seed,
                people = soc?.Population ?? 0, civs = civs, villages = villages, auto = auto
            };
            var body = new SnapshotBuffer();
            try
            {
                var w = new BinaryWriter(body);
                var graph = new MemoryStream();
                GraphSerializer.Save(graph, life.Capture(), new object[] { sim });
                w.Write(graph.Length); graph.Position = 0; graph.CopyTo(body);
                sim.SaveState(w);
                w.Flush();
            }
            catch (Exception e) { Debug.LogException(e); Say("Save failed: " + e.Message); Busy = false; yield break; }

            string path = Path.Combine(Folder, (auto ? "~" : "") + Safe(name) + ".terra");
            var task = Task.Run(() =>
            {
                string tmp = path + ".part";
                using (var fs = File.Create(tmp))
                {
                    var hw = new BinaryWriter(fs);
                    hw.Write(Magic); hw.Write(FormatVersion); hw.Write(JsonUtility.ToJson(h));
                    hw.Write(thumb?.Length ?? 0); if (thumb != null) hw.Write(thumb);
                    hw.Flush();
                    using var gz = new GZipStream(fs, System.IO.Compression.CompressionLevel.Fastest, true);
                    body.Rewind();
                    body.CopyTo(gz);
                }
                CommitSave(tmp, path);
            });
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) Say("Save failed: " + task.Exception?.GetBaseException().Message);
            else
            {
                Say($"Saved \"{name}\"");
                if (auto) PruneAutosaves();
            }
            Busy = false;
            Refresh();
        }

        /// <summary>Keep the previous world in place until its replacement is complete.
        /// Both files live in the same directory. A failed replacement must never delete the original.</summary>
        public static void CommitSave(string completedFile, string destination)
        {
            if (File.Exists(destination)) File.Replace(completedFile, destination, null);
            else File.Move(completedFile, destination);
        }

        void PruneAutosaves()
        {
            var autos = new List<FileInfo>();
            foreach (var p in Directory.GetFiles(Folder, "~*.terra")) autos.Add(new FileInfo(p));
            autos.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            for (int i = 3; i < autos.Count; i++) try { autos[i].Delete(); } catch { }
        }

        // ---------------------------------------------------------------- loading
        public void Load(SaveHeader h) { if (!Busy) StartCoroutine(LoadRoutine(h)); }

        IEnumerator LoadRoutine(SaveHeader h)
        {
            Busy = true; Say($"Loading \"{h.name}\"…");
            var body = new SnapshotBuffer();
            var task = Task.Run(() =>
            {
                using var fs = File.OpenRead(h.path);
                ReadHeader(fs, out _);
                using var gz = new GZipStream(fs, CompressionMode.Decompress);
                gz.CopyTo(body);
            });
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) { Say("Load failed: " + task.Exception?.GetBaseException().Message); Busy = false; yield break; }
            string report = "";
            try
            {
                body.Rewind();
                var r = new BinaryReader(body);
                long gl = r.ReadInt64();
                if (gl < 0 || gl > int.MaxValue || gl > body.Length - body.Position)
                    throw new InvalidDataException("Invalid graph size.");
                var graphBytes = r.ReadBytes((int)gl);
                var root = (SaveRoot)GraphSerializer.Load(new MemoryStream(graphBytes), new object[] { sim }, out report);
                SeasonDayClock.Restore(root); // reject invalid time before mutating the running world
                var (n, sc, sd, version) = TerrariumSim.PeekState(r);
                CopyFields(root.climate, sim.Climate);
                sim.LoadState(r, n, sc, sd, version);
                life.Restore(root);
                lastAutoYear = sim.Climate.year;
                GetComponent<TerrariumUI>()?.OnLoaded();
            }
            catch (Exception e) { Debug.LogException(e); Say("Load failed: " + e.Message); Busy = false; yield break; }
            Say($"Loaded \"{h.name}\", year {h.year}" + (report.Length > 0 ? $" ({report})" : ""));
            Busy = false;
        }

        static void CopyFields(object from, object to)
        {
            if (from == null || to == null) return;
            for (var t = to.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (!f.IsNotSerialized) f.SetValue(to, f.GetValue(from));
        }
    }

    // A full-precision 4096 world exceeds the single-array limit of MemoryStream.
    // Append once, then rewind for sequential compression or restoration.
    public sealed class SnapshotBuffer : Stream
    {
        const int BlockSize = 4 * 1024 * 1024;
        readonly List<byte[]> blocks = new List<byte[]>();
        long length, position;
        bool reading;

        public void Rewind() { reading = true; position = 0; }
        public override bool CanRead => reading;
        public override bool CanWrite => !reading;
        public override bool CanSeek => false;
        public override long Length => length;
        public override long Position { get => position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (reading) throw new NotSupportedException();
            while (count > 0)
            {
                int start = (int)(length % BlockSize);
                if (start == 0) blocks.Add(new byte[BlockSize]);
                int n = Math.Min(count, BlockSize - start);
                Buffer.BlockCopy(buffer, offset, blocks[blocks.Count - 1], start, n);
                length += n; offset += n; count -= n;
            }
            position = length;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!reading) throw new NotSupportedException();
            int total = (int)Math.Min(count, length - position);
            for (int done = 0; done < total;)
            {
                int start = (int)(position % BlockSize);
                int n = Math.Min(total - done, BlockSize - start);
                Buffer.BlockCopy(blocks[(int)(position / BlockSize)], start, buffer, offset + done, n);
                done += n; position += n;
            }
            return total;
        }
    }
}
