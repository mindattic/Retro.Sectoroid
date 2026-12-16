using System.Collections.Generic;
using UnityEngine;

namespace Sectoroid
{
    /// <summary>
    /// Draws the field into the framebuffer: a cached layer of claimed territory (rebuilt only
    /// when the board changes), then the live cut, the Fuse, the Wisps, the Crawlers, the cursor and particles.
    /// Each cell is 2x2 pixels; the field sits below a 16-pixel HUD strip.
    /// </summary>
    public sealed class SectoroidArt
    {
        public const int W = 320;
        public const int H = 216;
        public const int FieldY = 16;
        public const int CellPx = 2;

        public static Color32 C(int r, int g, int b) => new Color32((byte)r, (byte)g, (byte)b, 255);

        public static readonly Color32 White = C(240, 244, 255);
        public static readonly Color32 Grey = C(150, 160, 185);
        public static readonly Color32 Dim = C(80, 88, 110);
        public static readonly Color32 Yellow = C(255, 245, 90);
        public static readonly Color32 Orange = C(255, 150, 40);
        public static readonly Color32 Red = C(255, 70, 80);
        public static readonly Color32 Cyan = C(90, 220, 255);
        public static readonly Color32 Magenta = C(255, 90, 215);
        public static readonly Color32 Green = C(90, 255, 150);

        static readonly Color32 EmptyColor = C(10, 12, 22);
        static readonly Color32 EmptyDot = C(22, 26, 44);
        static readonly Color32 BorderColor = C(90, 165, 245);
        static readonly Color32 RingDark = C(30, 50, 90);
        static readonly Color32 FastTrail = C(90, 200, 255);
        static readonly Color32 SlowTrail = C(255, 110, 50);
        static readonly Color32 Burnt = C(70, 30, 20);

        public struct Particle
        {
            public Vector2 Pos, Vel;
            public float Life, MaxLife;
            public Color32 Color;
            public float Drag;
        }

        readonly Color32[] layer = new Color32[W * (H - FieldY)];
        int layerVersion = -1;
        int layerStage = -1;
        public readonly List<Particle> Particles = new List<Particle>();
        readonly System.Random fx = new System.Random(99);

        public static int Px(float cellX) => Mathf.RoundToInt(cellX * CellPx);
        public static int Py(float cellY) => FieldY + Mathf.RoundToInt(cellY * CellPx);

        static Color32 Scale(Color32 c, float k) =>
            new Color32((byte)Mathf.Clamp(c.r * k, 0, 255), (byte)Mathf.Clamp(c.g * k, 0, 255), (byte)Mathf.Clamp(c.b * k, 0, 255), 255);

        public static Color32 Hsv(float h, float s, float v)
        {
            Color c = Color.HSVToRGB(Mathf.Repeat(h, 1f), s, v);
            return new Color32((byte)(c.r * 255), (byte)(c.g * 255), (byte)(c.b * 255), 255);
        }

        /// <summary>Each stage tints its claimed territory differently.</summary>
        static void StagePalette(int stage, out Color32 fast, out Color32 slow)
        {
            float shift = ((stage - 1) * 0.13f) % 1f;
            fast = Hsv(0.6f + shift, 0.75f, 0.46f);
            slow = Hsv(0.05f + shift, 0.8f, 0.55f);
        }

        void RebuildLayer(SectoroidBoard b, int stage)
        {
            StagePalette(stage, out Color32 fast, out Color32 slow);
            int lw = W;
            for (int cy = 0; cy < SectoroidBoard.Rows; cy++)
                for (int cx = 0; cx < SectoroidBoard.Cols; cx++)
                {
                    Cell c = b.Get(cx, cy);
                    bool edge = SectoroidBoard.IsClaimed(c) && b.IsEdge(cx, cy);
                    for (int py = 0; py < CellPx; py++)
                        for (int px = 0; px < CellPx; px++)
                        {
                            int x = cx * CellPx + px, y = cy * CellPx + py;
                            Color32 col;
                            if (c == Cell.Empty || c == Cell.Trail)
                                col = (cx % 8 == 0 && cy % 8 == 0 && px == 0 && py == 0) ? EmptyDot : EmptyColor;
                            else if (edge)
                                col = BorderColor;
                            else if (c == Cell.Ring)
                                col = RingDark;
                            else
                            {
                                float plasma = Mathf.Sin(x * 0.071f + stage) + Mathf.Sin(y * 0.093f - stage * 0.7f) + Mathf.Sin((x + y) * 0.047f);
                                float k = 0.8f + 0.12f * plasma;
                                if (((x + y) & 3) == 0) k *= 0.88f; // fine diagonal weave
                                col = Scale(c == Cell.Slow ? slow : fast, k);
                            }
                            layer[y * lw + x] = col;
                        }
                }
            layerVersion = b.Version;
            layerStage = stage;
        }

        public void DrawField(PixelCanvas cv, SectoroidBoard b, int stage, float time)
        {
            if (layerVersion != b.Version || layerStage != stage) RebuildLayer(b, stage);
            int fh = H - FieldY;
            for (int y = 0; y < fh; y++)
                System.Array.Copy(layer, y * W, cv.Px, cv.Idx(0, y + FieldY), W);

            // Edges shimmer gently.
            float glow = 0.5f + 0.5f * Mathf.Sin(time * 3f);
            if (glow > 0.7f)
            {
                // cheap highlight: brighten the outer frame
                cv.RectBlend(0, FieldY, W, 1, White, (glow - 0.7f));
                cv.RectBlend(0, H - 1, W, 1, White, (glow - 0.7f));
            }
        }

        public void DrawCut(PixelCanvas cv, SectoroidBoard b, float time)
        {
            if (!b.IsDrawing) return;
            Color32 col = b.Mode == DrawMode.Slow ? SlowTrail : FastTrail;
            int burnt = b.IsFuseBurning ? b.FuseIndex : -1;
            for (int i = 0; i < b.Trail.Count; i++)
            {
                Vector2Int t = b.Trail[i];
                Color32 c = i < burnt ? Burnt : col;
                if (i >= burnt && ((i + (int)(time * 30f)) % 9 == 0)) c = White; // energy running along the line
                cv.Rect(t.x * CellPx, FieldY + t.y * CellPx, CellPx, CellPx, c);
            }
            if (b.IsFuseBurning && b.Trail.Count > 0)
            {
                Vector2Int f = b.Trail[Mathf.Clamp(b.FuseIndex, 0, b.Trail.Count - 1)];
                int x = Px(f.x + 0.5f), y = Py(f.y + 0.5f);
                bool flick = Mathf.Repeat(time * 20f, 1f) < 0.5f;
                cv.Circle(x, y, 2, flick ? Yellow : Orange);
                cv.Set(x, y, White);
                if (fx.NextDouble() < 0.6) Spark(new Vector2(x, y), flick ? Yellow : Orange, 30f, 0.35f, 1);
            }
        }

        public void DrawWisp(PixelCanvas cv, SectoroidRibbon w)
        {
            int n = SectoroidRibbon.TrailLength;
            for (int k = n - 1; k >= 0; k--)
            {
                int idx = ((w.HistHead - k) % n + n) % n;
                float age = k / (float)n;
                Color32 c = Hsv(w.Hue + k * 0.07f, 0.85f, 1f);
                Vector2 a = w.HistA[idx], bb = w.HistB[idx];
                cv.Line(Px(a.x), Py(a.y), Px(bb.x), Py(bb.y), c, 1f - age * 0.85f);
            }
            // The live segment, drawn bright and doubled for weight.
            Color32 head = Hsv(w.Hue, 0.4f, 1f);
            int ax = Px(w.A.x), ay = Py(w.A.y), bx = Px(w.B.x), by = Py(w.B.y);
            cv.Line(ax, ay, bx, by, head);
            cv.Line(ax + 1, ay, bx + 1, by, head, 0.6f);
            cv.Set(ax, ay, White);
            cv.Set(bx, by, White);
        }

        public void DrawCrawler(PixelCanvas cv, SectoroidCrawler c)
        {
            Vector2 p = Vector2.Lerp(c.Prev, c.Cell, c.Tween) + new Vector2(0.5f, 0.5f);
            int x = Px(p.x), y = Py(p.y);
            Color32 col = c.IsHunter ? Magenta : Cyan;
            float a = c.Spin * Mathf.Deg2Rad;
            cv.Circle(x, y, c.IsHunter ? 6 : 5, col, 0.16f);
            for (int arm = 0; arm < 4; arm++)
            {
                float ang = a + arm * Mathf.PI * 0.5f;
                int ex = x + Mathf.RoundToInt(Mathf.Cos(ang) * 4f), ey = y + Mathf.RoundToInt(Mathf.Sin(ang) * 4f);
                cv.Line(x, y, ex, ey, col);
                cv.Set(ex, ey, White);
            }
            cv.Circle(x, y, 1, White);
        }

        public void DrawCursor(PixelCanvas cv, SectoroidBoard b, float time, bool blink)
        {
            if (blink) return;
            int x = Px(b.Player.x + 0.5f), y = Py(b.Player.y + 0.5f);
            Color32 col = !b.IsDrawing ? Yellow : b.Mode == DrawMode.Slow ? Orange : White;
            float pulse = 0.5f + 0.5f * Mathf.Sin(time * 10f);
            cv.Circle(x, y, 4, col, 0.15f + 0.15f * pulse);
            // diamond
            for (int d = -3; d <= 3; d++)
            {
                int r = 3 - Mathf.Abs(d);
                cv.Rect(x - r, y + d, r * 2 + 1, 1, col);
            }
            cv.Set(x, y, C(40, 30, 0));
        }

        // ---- particles ----------------------------------------------------------------------

        public void Spark(Vector2 at, Color32 col, float speed, float life, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float ang = (float)fx.NextDouble() * Mathf.PI * 2f;
                float s = speed * (0.3f + (float)fx.NextDouble());
                Particles.Add(new Particle
                {
                    Pos = at,
                    Vel = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * s,
                    Life = 0f,
                    MaxLife = life * (0.5f + (float)fx.NextDouble()),
                    Color = col,
                    Drag = 2.5f
                });
            }
        }

        /// <summary>Sparks rise from cells of the newly claimed territory, scaled to its size.</summary>
        public void CaptureBurst(SectoroidBoard b, Vector2 centre, int cells, DrawMode mode)
        {
            Color32 col = mode == DrawMode.Slow ? C(255, 190, 70) : C(120, 230, 255);
            int count = Mathf.Clamp(cells / 25, 12, 160);
            Vector2 c = new Vector2(Px(centre.x), Py(centre.y));
            Spark(c, col, 40f + Mathf.Sqrt(cells) * 2f, 0.9f, count);
            Spark(c, White, 25f, 0.5f, count / 4);
        }

        public void UpdateParticles(float dt)
        {
            for (int i = Particles.Count - 1; i >= 0; i--)
            {
                Particle p = Particles[i];
                p.Life += dt;
                p.Pos += p.Vel * dt;
                p.Vel *= Mathf.Max(0f, 1f - p.Drag * dt);
                if (p.Life >= p.MaxLife) Particles.RemoveAt(i);
                else Particles[i] = p;
            }
            if (Particles.Count > 1500) Particles.RemoveRange(0, Particles.Count - 1500);
        }

        public void DrawParticles(PixelCanvas cv)
        {
            foreach (Particle p in Particles)
            {
                float a = 1f - p.Life / p.MaxLife;
                int x = Mathf.RoundToInt(p.Pos.x), y = Mathf.RoundToInt(p.Pos.y);
                cv.Blend(x, y, p.Color, a);
                if (a > 0.6f) cv.Blend(x + 1, y, p.Color, a * 0.5f);
            }
        }

        public void ClearParticles() => Particles.Clear();
    }
}
