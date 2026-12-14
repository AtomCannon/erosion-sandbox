using System;
using System.Threading.Tasks;

namespace Terrarium
{
    /// <summary>
    /// Drainage analysis and landscape pre-simulation, run once when a world is generated.
    ///
    /// A noise-made heightfield has no history: real land has been shaped by its rivers for a very
    /// long time, so valleys join into branching networks and every basin either drains or holds a
    /// lake. Before the live simulation starts, this works out where water would drain (priority
    /// flood), how much ground drains through each cell (flow accumulation), and lets rivers cut
    /// their valleys with the stream-power law (incision grows with discharge and slope), solved
    /// implicitly so it is stable with long time steps (Braun and Willett 2013).
    /// </summary>
    public static class Hydrology
    {
        static readonly int[] DX = { 1, -1, 0, 0, 1, 1, -1, -1 };
        static readonly int[] DY = { 0, 0, 1, -1, 1, -1, 1, -1 };
        static readonly float[] DL = { 1, 1, 1, 1, 1.41421f, 1.41421f, 1.41421f, 1.41421f };

        /// <summary>
        /// Priority flood. outlet[c] marks cells water can leave the map from (sea, open edges).
        /// Fills every closed basin to its spill height, and gives each cell the neighbour its
        /// water drains to (recv, -1 at outlets) and an order in which receivers come before donors.
        /// </summary>
        public static void Flood(float[] h, int n, Func<int, bool> outlet, float[] filled, int[] recv, int[] order, int salt = -1)
        {
            int count = n * n;
            var closed = new bool[count];
            var heap = new MinHeap(count / 8);
            for (int c = 0; c < count; c++)
            {
                if (outlet(c)) { closed[c] = true; filled[c] = h[c]; recv[c] = -1; heap.Push(c, h[c]); }
            }
            if (heap.Count == 0) { closed[0] = true; filled[0] = h[0]; recv[0] = -1; heap.Push(0, h[0]); }
            int k = 0;
            while (heap.Count > 0)
            {
                int c = heap.Pop(); order[k++] = c;
                int ci = c % n, cj = c / n; float fc = filled[c];
                for (int d = 0; d < 8; d++)
                {
                    int i = ci + DX[d], j = cj + DY[d];
                    if (i < 0 || j < 0 || i >= n || j >= n) continue;
                    int q = j * n + i;
                    if (closed[q]) continue;
                    closed[q] = true;
                    filled[q] = Math.Max(h[q], fc + 1e-4f);
                    recv[q] = c;
                    heap.Push(q, filled[q]);
                }
            }
            if (salt < 0) return;
            // Water does not follow the flood front: on slopes each cell drains to a lower neighbour,
            // picked at random with odds that grow steeply with the drop. Pure steepest descent (D8)
            // carves ruler-straight channels along the grid on smooth slopes; this lets channels wander
            // and branch like real ones. Any lower neighbour was settled earlier, so the order holds.
            Parallel.For(0, n, cj =>
            {
                Span<float> w = stackalloc float[8];
                for (int ci = 0; ci < n; ci++)
                {
                    int c = cj * n + ci; if (recv[c] < 0) continue;
                    float fc = filled[c], tot = 0;
                    for (int d = 0; d < 8; d++)
                    {
                        int i = ci + DX[d], j = cj + DY[d]; w[d] = 0;
                        if (i < 0 || j < 0 || i >= n || j >= n) continue;
                        float drop = (fc - filled[j * n + i]) / DL[d];
                        if (drop > 1e-5f) { w[d] = drop * drop; tot += w[d]; }
                    }
                    if (tot <= 0) continue;   // flats and lakes keep the flood's route
                    uint hsh = (uint)c * 747796405u + (uint)salt * 2891336453u; hsh ^= hsh >> 16; hsh *= 2246822519u; hsh ^= hsh >> 13;
                    float pick = (hsh & 0xffffff) / 16777216f * tot;
                    for (int d = 0; d < 8; d++) { pick -= w[d]; if (w[d] > 0 && pick <= 0) { recv[c] = (cj + DY[d]) * n + ci + DX[d]; break; } }
                }
            });
        }

        /// <summary>Cells draining through each cell (itself included).</summary>
        public static void Accumulate(int n, int[] recv, int[] order, float[] area)
        {
            int count = n * n;
            for (int c = 0; c < count; c++) area[c] = 1;
            for (int k = count - 1; k >= 0; k--) { int c = order[k], r = recv[c]; if (r >= 0) area[r] += area[c]; }
        }

        /// <summary>
        /// Lets rivers carve the land for a while. Works on a grid of at most 1024 cells a side and
        /// adds the change back to the full grid smoothly. cellSize is metres per full-grid cell;
        /// cells at or below sea level are base level and are not cut.
        /// </summary>
        public static void Carve(float[] H, int N, float cellSize, float sea, Func<int, int, bool> openEdge, int iterations, float kdt)
        {
            int f = Math.Max(1, N / 1024), M = N / f;
            float dx = cellSize * f, cellArea = dx * dx;
            var h = new float[M * M];
            Parallel.For(0, M, j =>
            {
                for (int i = 0; i < M; i++)
                {
                    float s = 0;
                    for (int b = 0; b < f; b++) for (int a = 0; a < f; a++) s += H[(j * f + b) * N + i * f + a];
                    h[j * M + i] = s / (f * f);
                }
            });
            var h0 = (float[])h.Clone();
            var filled = new float[M * M]; var recv = new int[M * M]; var order = new int[M * M]; var area = new float[M * M];
            bool Outlet(int c) { int i = c % M, j = c / M; return h[c] <= sea || openEdge(i * f, j * f); }
            for (int it = 0; it < iterations; it++)
            {
                Flood(h, M, Outlet, filled, recv, order, it + 1);
                Accumulate(M, recv, order, area);
                // implicit stream-power step, receivers first: h = (h + F h_r) / (1 + F)
                for (int k = 0; k < M * M; k++)
                {
                    int c = order[k], r = recv[c];
                    if (r < 0 || h[c] <= sea) continue;
                    int ci = c % M, cj = c / M, ri = r % M, rj = r / M;
                    float dist = (ci != ri && cj != rj ? 1.41421f : 1f) * dx;
                    float F = kdt * (float)Math.Sqrt(area[c] * cellArea) / dist;
                    float hr = Math.Max(h[r], sea);
                    float nh = (h[c] + F * hr) / (1 + F);
                    if (nh < h[c]) h[c] = Math.Max(nh, hr + 1e-3f);
                }
                // a little soil creep so valley walls stay rounded
                var t = (float[])h.Clone();
                Parallel.For(1, M - 1, j =>
                {
                    for (int i = 1; i < M - 1; i++)
                    {
                        int c = j * M + i; if (h[c] <= sea) continue;
                        float lap = h[c - 1] + h[c + 1] + h[c - M] + h[c + M] - 4 * h[c];
                        t[c] = h[c] + 0.06f * lap;
                    }
                });
                Array.Copy(t, h, h.Length);
            }
            // add the change back at full resolution (bilinear), only ever lowering the land
            Parallel.For(0, N, j =>
            {
                for (int i = 0; i < N; i++)
                {
                    float x = Math.Min(M - 1.001f, Math.Max(0, (i + .5f) / f - .5f)), y = Math.Min(M - 1.001f, Math.Max(0, (j + .5f) / f - .5f));
                    int x0 = (int)x, y0 = (int)y; float tx = x - x0, ty = y - y0;
                    float D(int a, int b) { int c = Math.Min(M - 1, b) * M + Math.Min(M - 1, a); return h[c] - h0[c]; }
                    float dd = (D(x0, y0) * (1 - tx) + D(x0 + 1, y0) * tx) * (1 - ty) + (D(x0, y0 + 1) * (1 - tx) + D(x0 + 1, y0 + 1) * tx) * ty;
                    int q = j * N + i;
                    if (H[q] > sea) H[q] = Math.Max(sea + .2f, H[q] + Math.Min(0, dd));
                }
            });
        }

        /// <summary>Binary min-heap of cell indices keyed by height.</summary>
        sealed class MinHeap
        {
            int[] ids; float[] keys; public int Count;
            public MinHeap(int cap) { ids = new int[Math.Max(16, cap)]; keys = new float[ids.Length]; }
            public void Push(int id, float key)
            {
                if (Count == ids.Length) { Array.Resize(ref ids, Count * 2); Array.Resize(ref keys, Count * 2); }
                int i = Count++;
                while (i > 0) { int p = (i - 1) >> 1; if (keys[p] <= key) break; ids[i] = ids[p]; keys[i] = keys[p]; i = p; }
                ids[i] = id; keys[i] = key;
            }
            public int Pop()
            {
                int top = ids[0]; Count--;
                if (Count > 0)
                {
                    int id = ids[Count]; float key = keys[Count]; int i = 0;
                    while (true)
                    {
                        int l = 2 * i + 1; if (l >= Count) break;
                        int r = l + 1, m = r < Count && keys[r] < keys[l] ? r : l;
                        if (keys[m] >= key) break;
                        ids[i] = ids[m]; keys[i] = keys[m]; i = m;
                    }
                    ids[i] = id; keys[i] = key;
                }
                return top;
            }
        }
    }
}
