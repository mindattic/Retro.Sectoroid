using UnityEngine;

namespace Sectoroid
{
    /// <summary>
    /// The Wisp: a line whose two ends bounce independently around open space, leaving a fan of
    /// colour-cycling echoes. Positions are in cell units (cell x covers [x, x+1)). Touching an
    /// unfinished line, or the cursor while it cuts, is a hit.
    /// </summary>
    public sealed class SectoroidRibbon
    {
        public const int TrailLength = 10;
        const float HistoryInterval = 0.035f;
        const float MaxLength = 26f;
        const float JitterChancePerSecond = 0.75f;
        const float ReverseChancePerSecond = 0.25f;

        public Vector2 A, B;
        Vector2 va, vb;
        public float Hue;
        public readonly float HueOffset;
        readonly float minSpeed, maxSpeed;
        readonly System.Random rng;

        public readonly Vector2[] HistA = new Vector2[TrailLength];
        public readonly Vector2[] HistB = new Vector2[TrailLength];
        /// <summary>Index of the newest echo in the ring buffers.</summary>
        public int HistHead;
        float histTimer;

        public Vector2Int HeadCell => new Vector2Int(Mathf.FloorToInt(A.x), Mathf.FloorToInt(A.y));

        public SectoroidRibbon(int seed, Vector2 at, float speedScale, float hueOffset)
        {
            rng = new System.Random(seed);
            minSpeed = 26f * speedScale;
            maxSpeed = 54f * speedScale;
            HueOffset = hueOffset;
            Hue = hueOffset;
            A = at;
            B = at + new Vector2(6f, 3f);
            va = RandomVelocity();
            vb = RandomVelocity();
            for (int i = 0; i < TrailLength; i++) { HistA[i] = A; HistB[i] = B; }
        }

        float Rand() => (float)rng.NextDouble();

        Vector2 RandomVelocity()
        {
            float ang = Rand() * Mathf.PI * 2f;
            float spd = Mathf.Lerp(minSpeed, maxSpeed, Rand());
            return new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * spd;
        }

        public void Update(float dt, SectoroidBoard board)
        {
            Perturb(ref va, dt);
            Perturb(ref vb, dt);
            StepEnd(ref A, ref va, dt, board);
            StepEnd(ref B, ref vb, dt, board);

            Vector2 d = B - A;
            if (d.magnitude > MaxLength)
            {
                Vector2 pulled = A + d.normalized * MaxLength;
                if (board.IsWispOpen(Mathf.FloorToInt(pulled.x), Mathf.FloorToInt(pulled.y))) B = pulled;
                else vb = (A - B).normalized * vb.magnitude;
            }

            Hue = Mathf.Repeat(Hue + dt * 0.5f, 1f);
            histTimer += dt;
            if (histTimer >= HistoryInterval)
            {
                histTimer = 0f;
                HistHead = (HistHead + 1) % TrailLength;
                HistA[HistHead] = A;
                HistB[HistHead] = B;
            }
        }

        void Perturb(ref Vector2 v, float dt)
        {
            if (Rand() < JitterChancePerSecond * dt)
            {
                float ang = Mathf.Atan2(v.y, v.x) + (Rand() - 0.5f) * 2.1f;
                float spd = Mathf.Lerp(minSpeed, maxSpeed, Rand());
                v = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * spd;
            }
            if (Rand() < ReverseChancePerSecond * dt) v = -v;
        }

        static void StepEnd(ref Vector2 p, ref Vector2 v, float dt, SectoroidBoard board)
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(v.magnitude * dt / 0.45f));
            float h = dt / n;
            for (int i = 0; i < n; i++)
            {
                float nx = p.x + v.x * h;
                if (board.IsWispOpen(Mathf.FloorToInt(nx), Mathf.FloorToInt(p.y))) p.x = nx;
                else v.x = -v.x;
                float ny = p.y + v.y * h;
                if (board.IsWispOpen(Mathf.FloorToInt(p.x), Mathf.FloorToInt(ny))) p.y = ny;
                else v.y = -v.y;
            }
        }

        /// <summary>After a claim: an end left inside claimed space rejoins the other, or the nearest open cell.</summary>
        public void Rehome(SectoroidBoard board)
        {
            bool aOk = board.Get(HeadCell) == Cell.Empty;
            if (!aOk)
            {
                Vector2Int e = board.NearestEmpty(HeadCell);
                A = new Vector2(e.x + 0.5f, e.y + 0.5f);
            }
            Vector2Int bc = new Vector2Int(Mathf.FloorToInt(B.x), Mathf.FloorToInt(B.y));
            if (board.Get(bc) != Cell.Empty) B = A;
            for (int i = 0; i < TrailLength; i++)
            {
                if (board.Get(Vector2Int.FloorToInt(HistA[i])) != Cell.Empty) HistA[i] = A;
                if (board.Get(Vector2Int.FloorToInt(HistB[i])) != Cell.Empty) HistB[i] = B;
            }
        }

        public void Teleport(Vector2 at)
        {
            A = at;
            B = at;
            for (int i = 0; i < TrailLength; i++) { HistA[i] = A; HistB[i] = B; }
        }

        /// <summary>True when the live segment crosses an unfinished line or the cutting cursor.</summary>
        public bool HitsCut(SectoroidBoard board)
        {
            if (!board.IsDrawing) return false;
            Vector2 d = B - A;
            int n = Mathf.Max(1, Mathf.CeilToInt(d.magnitude / 0.5f));
            Vector2Int player = board.Player;
            for (int i = 0; i <= n; i++)
            {
                Vector2 p = A + d * (i / (float)n);
                var c = new Vector2Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y));
                if (c == player || board.Get(c) == Cell.Trail) return true;
            }
            return false;
        }

        /// <summary>Distance in cells from the live segment to a point (the bot uses it to keep clear).</summary>
        public float DistanceTo(Vector2 p)
        {
            Vector2 ab = B - A;
            float t = ab.sqrMagnitude < 1e-4f ? 0f : Mathf.Clamp01(Vector2.Dot(p - A, ab) / ab.sqrMagnitude);
            return (A + ab * t - p).magnitude;
        }
    }
}
