using UnityEngine;

namespace Sectoroid
{
    /// <summary>
    /// A Crawler patrols the claimed edges, keeping straight and turning (mostly to its own side)
    /// at corners. A Hunter Crawler instead walks the edges towards the cursor and, when you are
    /// mid-cut, follows your unfinished line from where it began.
    /// </summary>
    public sealed class SectoroidCrawler
    {
        public Vector2Int Cell;
        public Vector2Int Prev;
        public readonly bool Clockwise;
        public readonly bool IsHunter;
        public float CellsPerSecond;
        public float Spin;
        public bool OnTrail;
        public int TrailIndex;
        readonly Vector2Int home;
        readonly Vector2Int homeDir;
        Vector2Int dir;
        float acc;
        readonly System.Random rng;

        /// <summary>0..1 between Prev and Cell, for smooth drawing.</summary>
        public float Tween => Mathf.Clamp01(acc);

        public SectoroidCrawler(Vector2Int start, Vector2Int startDir, bool clockwise, bool hunter, float speed, int seed)
        {
            home = start;
            homeDir = startDir;
            Clockwise = clockwise;
            IsHunter = hunter;
            CellsPerSecond = speed;
            rng = new System.Random(seed);
            Respawn(null);
        }

        public void Respawn(SectoroidBoard board)
        {
            Cell = board != null ? board.NearestEdge(home) : home;
            Prev = Cell;
            dir = homeDir;
            OnTrail = false;
            acc = 0f;
        }

        /// <summary>After a claim the cell under a Crawler may no longer be an edge.</summary>
        public void Rehome(SectoroidBoard board)
        {
            if (OnTrail && board.IsDrawing) return;
            OnTrail = false;
            if (!board.IsEdge(Cell))
            {
                Cell = board.NearestEdge(Cell);
                Prev = Cell;
            }
        }

        public void Update(float dt, SectoroidBoard board, int[] huntField)
        {
            Spin += dt * (IsHunter ? 540f : 360f);
            acc += CellsPerSecond * dt;
            int guard = 0;
            while (acc >= 1f && guard++ < 8)
            {
                acc -= 1f;
                StepOnce(board, huntField);
            }
        }

        static Vector2Int Right(Vector2Int d) => new Vector2Int(-d.y, d.x); // clockwise on a y-down screen
        static Vector2Int Left(Vector2Int d) => new Vector2Int(d.y, -d.x);

        void StepOnce(SectoroidBoard board, int[] huntField)
        {
            Prev = Cell;

            if (OnTrail)
            {
                if (board.IsDrawing && TrailIndex + 1 < board.Trail.Count)
                {
                    TrailIndex++;
                    Cell = board.Trail[TrailIndex];
                    return;
                }
                if (board.IsDrawing) return; // at the cursor; the hit test does the rest
                OnTrail = false;
                if (!board.IsEdge(Cell)) { Cell = board.NearestEdge(Cell); Prev = Cell; return; }
            }

            if (IsHunter && board.IsDrawing && board.Trail.Count > 0 && Cell == board.CutOrigin)
            {
                OnTrail = true;
                TrailIndex = 0;
                Cell = board.Trail[0];
                return;
            }

            if (IsHunter && huntField != null)
            {
                int here = huntField[Cell.y * SectoroidBoard.Cols + Cell.x];
                Vector2Int best = Vector2Int.zero;
                int bestD = here < 0 ? int.MaxValue : here;
                foreach (Vector2Int d in SectoroidBoard.Dirs)
                {
                    Vector2Int n = Cell + d;
                    if (!SectoroidBoard.InBounds(n) || !board.IsEdge(n)) continue;
                    int dn = huntField[n.y * SectoroidBoard.Cols + n.x];
                    if (dn >= 0 && dn < bestD) { bestD = dn; best = d; }
                }
                if (best != Vector2Int.zero)
                {
                    dir = best;
                    Cell += best;
                    return;
                }
                if (here == 0) return; // waiting at the target
            }

            // Wall-follow: straight on when possible, sometimes take a side turn, back only at a dead end.
            Vector2Int side = Clockwise ? Right(dir) : Left(dir);
            Vector2Int other = Clockwise ? Left(dir) : Right(dir);
            bool straightOk = board.IsEdge(Cell + dir);
            bool sideOk = board.IsEdge(Cell + side);
            bool otherOk = board.IsEdge(Cell + other);
            Vector2Int pick;
            if (straightOk && sideOk && rng.NextDouble() < 0.3) pick = side;
            else if (straightOk && otherOk && rng.NextDouble() < 0.1) pick = other;
            else if (straightOk) pick = dir;
            else if (sideOk) pick = side;
            else if (otherOk) pick = other;
            else if (board.IsEdge(Cell - dir)) pick = -dir;
            else
            {
                Cell = board.NearestEdge(Cell);
                return;
            }
            dir = pick;
            Cell += pick;
        }

        public bool Touches(Vector2Int c) => Mathf.Abs(Cell.x - c.x) <= 1 && Mathf.Abs(Cell.y - c.y) <= 1;
    }
}
