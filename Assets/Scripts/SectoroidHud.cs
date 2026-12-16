using System.Collections.Generic;
using UnityEngine;

namespace Sectoroid
{
    /// <summary>The top strip (score, claimed % against the target with a bar, stage, lives, draw mode), callouts and panels.</summary>
    public static class SectoroidHud
    {
        const int W = SectoroidArt.W;

        public sealed class Callout
        {
            public string Text;
            public Color32 Color;
            public float Life, MaxLife;
            public int Y;
            public int Scale = 1;
        }

        public static void DrawTop(PixelCanvas cv, SectoroidBoard b, int stage, int lives, float target, float time, int best)
        {
            cv.Rect(0, 0, W, SectoroidArt.FieldY, SectoroidArt.C(6, 8, 16));
            cv.Rect(0, SectoroidArt.FieldY - 1, W, 1, SectoroidArt.C(40, 60, 100));

            cv.Text(b.Score.ToString("000000"), 3, 4, SectoroidArt.White);

            // Claimed bar
            const int bx = 46, bw = 110;
            float pct = b.ClaimedPercentage;
            bool done = pct >= target;
            cv.Rect(bx, 5, bw, 6, SectoroidArt.C(20, 26, 44));
            int fill = Mathf.RoundToInt(bw * Mathf.Clamp01(pct / 100f));
            cv.Rect(bx, 5, fill, 6, done ? SectoroidArt.Green : SectoroidArt.C(70, 150, 240));
            int tx = bx + Mathf.RoundToInt(bw * target / 100f);
            cv.Rect(tx, 3, 1, 10, Mathf.Repeat(time * 2f, 1f) < 0.5f || done ? SectoroidArt.Yellow : SectoroidArt.Orange);
            string pctText = pct.ToString("0.0") + "%";
            cv.Text(pctText, bx + bw + 4, 4, done ? SectoroidArt.Green : SectoroidArt.Cyan);

            cv.Text("ST" + stage, 206, 4, SectoroidArt.Grey);

            // Draw mode lamp
            string mode = b.IsDrawing ? (b.Mode == DrawMode.Slow ? "SLOW" : "FAST") : "";
            if (b.IsFuseBurning && Mathf.Repeat(time * 8f, 1f) < 0.5f) mode = "FUSE";
            Color32 mc = b.IsFuseBurning ? SectoroidArt.Red : b.Mode == DrawMode.Slow ? SectoroidArt.Orange : SectoroidArt.Cyan;
            if (mode.Length > 0) cv.Text(mode, 234, 4, mc);

            // Lives as little diamonds
            for (int i = 0; i < Mathf.Min(lives, 6); i++)
            {
                int x = 312 - i * 9, y = 8;
                for (int d = -3; d <= 3; d++)
                {
                    int r = 3 - Mathf.Abs(d);
                    cv.Rect(x - r, y + d, r * 2 + 1, 1, SectoroidArt.Yellow);
                }
            }
        }

        public static void DrawCallouts(PixelCanvas cv, List<Callout> callouts)
        {
            foreach (Callout c in callouts)
            {
                float a = Mathf.Clamp01(c.Life * 2.5f) * Mathf.Clamp01((c.MaxLife - c.Life) * 6f + 0.3f);
                int rise = Mathf.RoundToInt((c.MaxLife - c.Life) * 6f);
                cv.TextCentered(c.Text, W / 2, c.Y - rise, c.Color, c.Scale, true, a);
            }
        }

        public static void Panel(PixelCanvas cv, int y, int h, Color32 accent)
        {
            cv.RectBlend(40, y, W - 80, h, SectoroidArt.C(6, 6, 18), 0.86f);
            cv.Rect(40, y, W - 80, 1, accent);
            cv.Rect(40, y + h - 1, W - 80, 1, accent);
        }

        /// <summary>The big title, each letter cycling through the Wisp's colours.</summary>
        public static void Title(PixelCanvas cv, int y, float time)
        {
            const string title = "SECTOROID";
            const int scale = 4;
            int tw = cv.TextWidth(title, scale);
            int x0 = W / 2 - tw / 2;
            for (int i = 0; i < title.Length; i++)
            {
                int dy = Mathf.RoundToInt(Mathf.Sin(time * 3f + i * 0.55f) * 2f);
                Color32 c = SectoroidArt.Hsv(time * 0.25f + i * 0.08f, 0.75f, 1f);
                cv.Text(title[i].ToString(), x0 + i * 6 * scale, y + dy, c, scale);
            }
        }

        public static void Leaderboard(PixelCanvas cv, SectoroidLeaderboard board, int y, int highlight, float time)
        {
            cv.TextCentered("TOP FIVE", W / 2, y, SectoroidArt.Yellow);
            for (int i = 0; i < SectoroidLeaderboard.Size; i++)
            {
                string line;
                if (i < board.Entries.Count)
                {
                    SectoroidLeaderboard.Entry e = board.Entries[i];
                    line = (i + 1) + ". " + e.initials + "  " + e.score.ToString("000000") + "  ST" + e.stage.ToString("00");
                }
                else line = (i + 1) + ". ---  ------  ----";
                bool hl = i == highlight && Mathf.Repeat(time * 3f, 1f) < 0.6f;
                cv.TextCentered(line, W / 2, y + 11 + i * 9, hl ? SectoroidArt.Yellow : i == 0 ? SectoroidArt.White : SectoroidArt.Grey);
            }
        }
    }
}
