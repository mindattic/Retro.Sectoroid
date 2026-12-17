using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sectoroid
{
    /// <summary>What one cell of the field holds.</summary>
    public enum Cell : byte
    {
        Empty = 0,
        Ring = 1,   // the claimed frame the stage starts with
        Fast = 2,   // claimed by a fast cut
        Slow = 3,   // claimed by a slow cut
        Trail = 4   // the unfinished line of the cut in progress
    }

    public enum DrawMode { Border, Fast, Slow }

    /// <summary>
    /// The field and the cursor: walking the claimed edges, cutting lines across open space,
    /// claiming every pocket a closed cut leaves without a Wisp in it, and the Fuse that burns
    /// along a stalled cut. Pure simulation; it draws nothing.
    /// </summary>
    public sealed class SectoroidBoard
    {
        public const int Cols = 160;
        public const int Rows = 100;

        public const float BorderCellsPerSecond = 48f;
        public const float FastDrawCellsPerSecond = 48f;
        public const float SlowDrawCellsPerSecond = 22f;
        public const int PointsPerCellFast = 10;
        public const int PointsPerCellSlow = 20;
        public const float FuseIgnitionDelay = 0.45f;
        public const float FuseCellsPerSecond = 34f;

        public readonly Cell[] Grid = new Cell[Cols * Rows];
        public readonly List<Vector2Int> Trail = new List<Vector2Int>();
        public readonly List<SectoroidRibbon> Wisps = new List<SectoroidRibbon>();

        /// <summary>Goes up whenever claimed cells change, so the art can rebuild its cached layer.</summary>
        public int Version { get; private set; }
        public Vector2Int Player { get; private set; }
        public Vector2Int CutOrigin { get; private set; }
        public bool IsDrawing { get; private set; }
        public DrawMode Mode { get; private set; } = DrawMode.Border;
        public int Score { get; private set; }
        public float ClaimedPercentage { get; private set; }
        public int WispRooms { get; private set; } = 1;
        public bool ControlsLocked;

        public bool IsFuseBurning => IsDrawing && fuseActive;
        public int FuseIndex => fuseIndex;
        public float FuseFraction => fuseAcc;
        public bool Stalled => IsDrawing && stallTimer > 0.05f;

        /// <summary>(cells claimed, mode, centre of the claimed cells in cell units)</summary>
        public event Action<int, DrawMode, Vector2> OnCapture;
        /// <summary>(rooms the Wisps now sit in)</summary>
        public event Action<int> OnSplit;
        public event Action OnCutStarted;
        public event Action OnFuseIgnited;
        /// <summary>The Fuse reached the cursor.</summary>
        public event Action OnFuseHit;

        float moveAcc;
        float stallTimer;
        bool fuseActive;
        int fuseIndex;
        float fuseAcc;
        int claimedInterior;
        readonly int interiorCells = (Cols - 2) * (Rows - 2);
        readonly int[] labels = new int[Cols * Rows];
        readonly Queue<int> queue = new Queue<int>();

        public SectoroidBoard() => ResetBoard(true);

        // ---- queries ----------------------------------------------------------------------

        public static bool InBounds(int x, int y) => (uint)x < Cols && (uint)y < Rows;
        public static bool InBounds(Vector2Int c) => InBounds(c.x, c.y);
        public Cell Get(int x, int y) => InBounds(x, y) ? Grid[y * Cols + x] : Cell.Ring;
        public Cell Get(Vector2Int c) => Get(c.x, c.y);
        void Set(Vector2Int c, Cell v) => Grid[c.y * Cols + c.x] = v;

        public static bool IsClaimed(Cell c) => c == Cell.Ring || c == Cell.Fast || c == Cell.Slow;
        public static bool IsOpen(Cell c) => c == Cell.Empty || c == Cell.Trail;

        /// <summary>Open to a Wisp: empty space or an unfinished line (which kills).</summary>
        public bool IsWispOpen(int x, int y) => InBounds(x, y) && IsOpen(Grid[y * Cols + x]);

        /// <summary>A claimed cell that touches open space (8 ways): the lines the cursor and Crawlers walk.</summary>
        public bool IsEdge(int x, int y)
        {
            if (!InBounds(x, y) || !IsClaimed(Grid[y * Cols + x])) return false;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if (InBounds(nx, ny) && IsOpen(Grid[ny * Cols + nx])) return true;
                }
            return false;
        }

        public bool IsEdge(Vector2Int c) => IsEdge(c.x, c.y);

        // ---- stage set-up -----------------------------------------------------------------

        public void ResetBoard(bool resetScore)
        {
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Cols; x++)
                    Grid[y * Cols + x] = x == 0 || y == 0 || x == Cols - 1 || y == Rows - 1 ? Cell.Ring : Cell.Empty;
            Trail.Clear();
            IsDrawing = false;
            Mode = DrawMode.Border;
            ResetFuse();
            moveAcc = 0f;
            Player = new Vector2Int(Cols / 2, Rows - 1);
            CutOrigin = Player;
            WispRooms = 1;
            ControlsLocked = false;
            if (resetScore) Score = 0;
            RecalculateClaimedPercentage();
            Version++;
        }

        public void AddBonusScore(int points)
        {
            if (points > 0) Score += points;
        }

        public void PlaceCursor(Vector2Int near) => Player = NearestEdge(near);

        void ResetFuse()
        {
            fuseActive = false;
            fuseIndex = 0;
            fuseAcc = 0f;
            stallTimer = 0f;
        }

        // ---- the cursor -------------------------------------------------------------------

        /// <summary>
        /// One frame of cursor input. Holding a draw key while pushing into open space starts a cut.
        /// While cutting, the cursor only moves with a draw key held; standing still lights the Fuse.
        /// </summary>
        public void Step(float dt, Vector2Int dir, bool fastHeld, bool slowHeld)
        {
            if (ControlsLocked) return;
            if (IsDrawing && fastHeld && Mode == DrawMode.Slow) Mode = DrawMode.Fast;

            bool drawHeld = fastHeld || slowHeld;
            bool wantsMove = dir != Vector2Int.zero && (!IsDrawing || drawHeld);
            bool moved = false;
            if (wantsMove)
            {
                moveAcc += CurrentSpeed() * dt;
                int guard = 0;
                while (moveAcc >= 1f && guard++ < 8)
                {
                    moveAcc -= 1f;
                    if (!TryMove(dir, fastHeld, slowHeld)) { moveAcc = 0f; break; }
                    moved = true;
                    moveAcc = Mathf.Min(moveAcc, 1f);
                }
            }
            else moveAcc = 0f;

            if (IsDrawing) UpdateFuse(dt, moved);
        }

        float CurrentSpeed() => !IsDrawing ? BorderCellsPerSecond
            : Mode == DrawMode.Slow ? SlowDrawCellsPerSecond : FastDrawCellsPerSecond;

        bool TryMove(Vector2Int dir, bool fastHeld, bool slowHeld)
        {
            Vector2Int n = Player + dir;
            if (!InBounds(n)) return false;
            Cell c = Get(n);

            if (!IsDrawing)
            {
                if (IsClaimed(c))
                {
                    if (!IsEdge(n)) return false;
                    Player = n;
                    return true;
                }
                if (c == Cell.Empty && (fastHeld || slowHeld))
                {
                    IsDrawing = true;
                    Mode = fastHeld ? DrawMode.Fast : DrawMode.Slow;
                    CutOrigin = Player;
                    Trail.Clear();
                    ResetFuse();
                    Set(n, Cell.Trail);
                    Trail.Add(n);
                    Player = n;
                    OnCutStarted?.Invoke();
                    return true;
                }
                return false;
            }

            if (c == Cell.Empty)
            {
                Set(n, Cell.Trail);
                Trail.Add(n);
                Player = n;
                return true;
            }
            if (IsClaimed(c))
            {
                if (Trail.Count == 1 && n == CutOrigin) return false; // no stepping straight back out
                Player = n;
                CloseCut();
                return true;
            }
            return false; // can't cross your own line
        }

        void UpdateFuse(float dt, bool moved)
        {
            if (moved)
            {
                stallTimer = 0f;
                return; // a lit Fuse waits where it is while you move
            }
            stallTimer += dt;
            if (stallTimer < FuseIgnitionDelay) return;
            if (!fuseActive)
            {
                fuseActive = true;
                fuseIndex = 0;
                fuseAcc = 0f;
                OnFuseIgnited?.Invoke();
            }
            fuseAcc += FuseCellsPerSecond * dt;
            while (fuseAcc >= 1f)
            {
                fuseAcc -= 1f;
                fuseIndex++;
                if (fuseIndex >= Trail.Count - 1)
                {
                    fuseIndex = Trail.Count - 1;
                    fuseAcc = 0f;
                    OnFuseHit?.Invoke();
                    return;
                }
            }
        }

        /// <summary>A death mid-cut: the line vanishes and the cursor goes back where the cut began.</summary>
        public void AbortCut()
        {
            if (IsDrawing)
            {
                foreach (Vector2Int t in Trail)
                    if (Get(t) == Cell.Trail) Set(t, Cell.Empty);
                Trail.Clear();
                IsDrawing = false;
                Player = CutOrigin;
            }
            Mode = DrawMode.Border;
            ResetFuse();
            moveAcc = 0f;
            if (!IsEdge(Player)) Player = NearestEdge(Player);
        }

        // ---- claiming ---------------------------------------------------------------------

        /// <summary>Labels every 4-connected pocket of empty cells; returns how many there are.</summary>
        int LabelPockets()
        {
            Array.Fill(labels, -1);
            int next = 0;
            for (int i = 0; i < Grid.Length; i++)
            {
                if (Grid[i] != Cell.Empty || labels[i] >= 0) continue;
                labels[i] = next;
                queue.Enqueue(i);
                while (queue.Count > 0)
                {
                    int j = queue.Dequeue();
                    int x = j % Cols, y = j / Cols;
                    Visit(x - 1, y, next);
                    Visit(x + 1, y, next);
                    Visit(x, y - 1, next);
                    Visit(x, y + 1, next);
                }
                next++;
            }
            return next;
        }

        void Visit(int x, int y, int label)
        {
            if (!InBounds(x, y)) return;
            int k = y * Cols + x;
            if (Grid[k] != Cell.Empty || labels[k] >= 0) return;
            labels[k] = label;
            queue.Enqueue(k);
        }

        void CloseCut()
        {
            int pockets = LabelPockets();
            var keep = new HashSet<int>();
            foreach (SectoroidRibbon w in Wisps)
            {
                Vector2Int h = w.HeadCell;
                // A Wisp can sit on the unfinished line (during the respawn grace): its pocket is the one beside it.
                if (!InBounds(h) || labels[h.y * Cols + h.x] < 0) h = NearestEmpty(h);
                if (InBounds(h) && labels[h.y * Cols + h.x] >= 0) keep.Add(labels[h.y * Cols + h.x]);
            }
            if (keep.Count == 0 && pockets > 0)
            {
                // No Wisp found a pocket (it sat on the line); keep the largest so a stage can't vanish.
                var sizes = new int[pockets];
                foreach (int l in labels) if (l >= 0) sizes[l]++;
                int best = 0;
                for (int i = 1; i < pockets; i++) if (sizes[i] > sizes[best]) best = i;
                keep.Add(best);
            }

            Cell fill = Mode == DrawMode.Slow ? Cell.Slow : Cell.Fast;
            int claimed = 0;
            long sx = 0, sy = 0;
            for (int i = 0; i < Grid.Length; i++)
            {
                bool take = Grid[i] == Cell.Trail || (Grid[i] == Cell.Empty && !keep.Contains(labels[i]));
                if (!take) continue;
                Grid[i] = fill;
                claimed++;
                sx += i % Cols;
                sy += i / Cols;
            }

            int points = claimed * (Mode == DrawMode.Slow ? PointsPerCellSlow : PointsPerCellFast);
            Score += points;
            DrawMode mode = Mode;
            Trail.Clear();
            IsDrawing = false;
            Mode = DrawMode.Border;
            ResetFuse();
            RecalculateClaimedPercentage();
            Version++;

            foreach (SectoroidRibbon w in Wisps) w.Rehome(this);
            if (!IsEdge(Player)) Player = NearestEdge(Player);

            Vector2 centre = claimed > 0 ? new Vector2(sx / (float)claimed + 0.5f, sy / (float)claimed + 0.5f) : (Vector2)Player;
            OnCapture?.Invoke(claimed, mode, centre);

            int rooms = keep.Count;
            if (rooms > WispRooms) OnSplit?.Invoke(rooms);
            WispRooms = Mathf.Max(1, rooms);
        }

        void RecalculateClaimedPercentage()
        {
            claimedInterior = 0;
            for (int y = 1; y < Rows - 1; y++)
                for (int x = 1; x < Cols - 1; x++)
                    if (IsClaimed(Grid[y * Cols + x])) claimedInterior++;
            ClaimedPercentage = claimedInterior * 100f / interiorCells;
        }

        // ---- searches ---------------------------------------------------------------------

        /// <summary>The nearest edge cell to a cell (breadth-first over the whole field).</summary>
        public Vector2Int NearestEdge(Vector2Int from)
        {
            from = new Vector2Int(Mathf.Clamp(from.x, 0, Cols - 1), Mathf.Clamp(from.y, 0, Rows - 1));
            if (IsEdge(from)) return from;
            var seen = new bool[Grid.Length];
            var q = new Queue<Vector2Int>();
            q.Enqueue(from);
            seen[from.y * Cols + from.x] = true;
            while (q.Count > 0)
            {
                Vector2Int c = q.Dequeue();
                if (IsEdge(c)) return c;
                foreach (Vector2Int d in Dirs)
                {
                    Vector2Int n = c + d;
                    if (!InBounds(n) || seen[n.y * Cols + n.x]) continue;
                    seen[n.y * Cols + n.x] = true;
                    q.Enqueue(n);
                }
            }
            return new Vector2Int(Cols / 2, Rows - 1);
        }

        /// <summary>The nearest empty cell (where a Wisp can live), or the field's centre if none is left.</summary>
        public Vector2Int NearestEmpty(Vector2Int from)
        {
            from = new Vector2Int(Mathf.Clamp(from.x, 0, Cols - 1), Mathf.Clamp(from.y, 0, Rows - 1));
            var seen = new bool[Grid.Length];
            var q = new Queue<Vector2Int>();
            q.Enqueue(from);
            seen[from.y * Cols + from.x] = true;
            while (q.Count > 0)
            {
                Vector2Int c = q.Dequeue();
                if (Get(c) == Cell.Empty) return c;
                foreach (Vector2Int d in Dirs)
                {
                    Vector2Int n = c + d;
                    if (!InBounds(n) || seen[n.y * Cols + n.x]) continue;
                    seen[n.y * Cols + n.x] = true;
                    q.Enqueue(n);
                }
            }
            return new Vector2Int(Cols / 2, Rows / 2);
        }

        /// <summary>Steps along edge cells from a target, written into dist (-1 = unreachable). Hunters descend it.</summary>
        public void EdgeDistanceField(Vector2Int target, int[] dist)
        {
            Array.Fill(dist, -1);
            if (!IsEdge(target)) target = NearestEdge(target);
            var q = new Queue<Vector2Int>();
            dist[target.y * Cols + target.x] = 0;
            q.Enqueue(target);
            while (q.Count > 0)
            {
                Vector2Int c = q.Dequeue();
                int dc = dist[c.y * Cols + c.x];
                foreach (Vector2Int d in Dirs)
                {
                    Vector2Int n = c + d;
                    if (!InBounds(n) || dist[n.y * Cols + n.x] >= 0 || !IsEdge(n)) continue;
                    dist[n.y * Cols + n.x] = dc + 1;
                    q.Enqueue(n);
                }
            }
        }

        public static readonly Vector2Int[] Dirs =
        {
            new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(-1, 0), new Vector2Int(0, -1)
        };

        /// <summary>Self-test helper: claims open space more than radius cells from every Wisp, as one fast cut.</summary>
        public void DebugClaimAwayFromWisps(float radius)
        {
            for (int y = 1; y < Rows - 1; y++)
                for (int x = 1; x < Cols - 1; x++)
                {
                    int i = y * Cols + x;
                    if (Grid[i] != Cell.Empty) continue;
                    bool near = false;
                    foreach (SectoroidRibbon w in Wisps)
                        if ((w.A - new Vector2(x + 0.5f, y + 0.5f)).magnitude < radius) near = true;
                    if (!near) Grid[i] = Cell.Fast;
                }
            // Any pocket now cut off from every Wisp goes too.
            int pockets = LabelPockets();
            var keep = new HashSet<int>();
            foreach (SectoroidRibbon w in Wisps)
            {
                Vector2Int h = w.HeadCell;
                if (InBounds(h) && labels[h.y * Cols + h.x] >= 0) keep.Add(labels[h.y * Cols + h.x]);
            }
            for (int i = 0; i < Grid.Length; i++)
                if (Grid[i] == Cell.Empty && pockets > 0 && keep.Count > 0 && !keep.Contains(labels[i])) Grid[i] = Cell.Fast;
            RecalculateClaimedPercentage();
            Version++;
            if (!IsEdge(Player)) Player = NearestEdge(Player);
        }
    }
}
