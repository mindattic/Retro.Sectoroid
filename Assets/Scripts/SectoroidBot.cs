using System.Collections.Generic;
using UnityEngine;

namespace Sectoroid
{
    /// <summary>
    /// Plays the attract demo and the -shots self-test: walks the edges, then cuts small
    /// boxes (out, across, back) into open space away from the Wisps, fleeing Crawlers.
    /// </summary>
    public sealed class SectoroidBot
    {
        enum Phase { Walk, Out, Across, Back }

        Phase phase = Phase.Walk;
        Vector2Int outDir, sideDir, walkDir = new Vector2Int(1, 0);
        int outLeft, acrossLeft, walkLeft;
        Vector2Int lastCell;
        bool slow;
        readonly System.Random rng;

        /// <summary>When above zero, the bot stops dead after this many cells of its next cut (to light the Fuse).</summary>
        public int StallAfter;
        int cutSteps;
        bool sawDrawing;
        int waitFrames;

        public SectoroidBot(int seed) => rng = new System.Random(seed);

        public void Reset()
        {
            phase = Phase.Walk;
            walkLeft = 0;
        }

        public (Vector2Int dir, bool fast, bool slow) Think(SectoroidBoard b, List<SectoroidCrawler> crawlers)
        {
            Vector2Int p = b.Player;
            bool stepped = p != lastCell;
            lastCell = p;

            if (b.IsDrawing) sawDrawing = true;
            if (phase != Phase.Walk && !b.IsDrawing && (sawDrawing || ++waitFrames > 30))
            {
                phase = Phase.Walk; // cut closed (or we died, or it never started)
                walkLeft = 6 + rng.Next(20);
            }

            if (phase == Phase.Walk) return Walk(b, crawlers);

            if (phase == Phase.Out)
            {
                if (stepped) { outLeft--; cutSteps++; }
                if (StallAfter > 0 && cutSteps >= StallAfter) return (Vector2Int.zero, false, false);
                if (outLeft > 0 && !Danger(b, p + outDir, 7f) && Free(b, p + outDir)) return Cut(outDir);
                phase = Phase.Across;
                stepped = false;
            }

            if (phase == Phase.Across)
            {
                if (stepped) acrossLeft--;
                if (acrossLeft > 0 && !Danger(b, p + sideDir, 6f) && !Blocked(b, p + sideDir)) return Cut(sideDir);
                phase = Phase.Back;
            }

            Vector2Int back = -outDir;
            if (Blocked(b, p + back))
            {
                // Our own line is in the way: try the other ways round.
                foreach (Vector2Int d in new[] { sideDir, -sideDir, outDir })
                    if (!Blocked(b, p + d)) return Cut(d);
            }
            return Cut(back);
        }

        (Vector2Int, bool, bool) Cut(Vector2Int d) => (d, !slow, slow);

        static bool Free(SectoroidBoard b, Vector2Int c) => b.Get(c) == Cell.Empty;
        static bool Blocked(SectoroidBoard b, Vector2Int c) => !SectoroidBoard.InBounds(c) || b.Get(c) == Cell.Trail;

        static bool Danger(SectoroidBoard b, Vector2Int c, float margin)
        {
            var p = new Vector2(c.x + 0.5f, c.y + 0.5f);
            foreach (SectoroidRibbon w in b.Wisps)
                if (w.DistanceTo(p) < margin || (w.A - p).magnitude < margin + 4f) return true;
            return false;
        }

        (Vector2Int, bool, bool) Walk(SectoroidBoard b, List<SectoroidCrawler> crawlers)
        {
            Vector2Int p = b.Player;
            bool crawlerNear = false;
            SectoroidCrawler nearest = null;
            int nearestD = int.MaxValue;
            foreach (SectoroidCrawler c in crawlers)
            {
                int d = Mathf.Abs(c.Cell.x - p.x) + Mathf.Abs(c.Cell.y - p.y);
                if (d < nearestD) { nearestD = d; nearest = c; }
                if (d < 14 && !c.OnTrail) crawlerNear = true;
            }

            walkLeft--;
            if (walkLeft <= 0 || crawlerNear)
            {
                // Look for open space to cut into.
                var options = new List<Vector2Int>();
                foreach (Vector2Int d in SectoroidBoard.Dirs)
                    if (Free(b, p + d) && Free(b, p + d * 4) && !Danger(b, p + d * 6, 14f)) options.Add(d);
                if (options.Count > 0)
                {
                    outDir = options[rng.Next(options.Count)];
                    sideDir = rng.Next(2) == 0 ? new Vector2Int(-outDir.y, outDir.x) : new Vector2Int(outDir.y, -outDir.x);
                    outLeft = crawlerNear ? 4 + rng.Next(6) : 8 + rng.Next(28);
                    acrossLeft = 6 + rng.Next(crawlerNear ? 8 : 44);
                    slow = !crawlerNear && rng.NextDouble() < 0.25;
                    cutSteps = 0;
                    sawDrawing = false;
                    waitFrames = 0;
                    phase = Phase.Out;
                    return Cut(outDir);
                }
                walkLeft = 10 + rng.Next(40);
                if (rng.NextDouble() < 0.35) walkDir = SectoroidBoard.Dirs[rng.Next(4)];
                if (crawlerNear && nearest != null)
                {
                    // Nowhere to cut: run the other way along the edge.
                    Vector2Int away = new Vector2Int(System.Math.Sign(p.x - nearest.Cell.x), System.Math.Sign(p.y - nearest.Cell.y));
                    foreach (Vector2Int d in SectoroidBoard.Dirs)
                        if (b.IsEdge(p + d) && Vector2.Dot(d, away) > 0) { walkDir = d; break; }
                }
            }

            // Follow the edge: keep going, else turn.
            if (b.IsEdge(p + walkDir)) return (walkDir, false, false);
            foreach (Vector2Int d in SectoroidBoard.Dirs)
                if (d != -walkDir && b.IsEdge(p + d)) { walkDir = d; return (d, false, false); }
            walkDir = -walkDir;
            return (walkDir, false, false);
        }
    }
}
