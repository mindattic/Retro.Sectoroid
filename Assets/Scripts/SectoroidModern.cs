using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sectoroid
{
    /// <summary>
    /// The Modern look: the same simulation drawn as a 3D board under URP bloom. Claimed edges glow,
    /// the cut is a laser, the Wisps, Crawlers and the cursor are lines of light, and the board tilts
    /// like a marble labyrinth, more the nearer the cursor gets to an edge. Pure presentation: it reads
    /// the board and never changes it. The HUD and panels stay on the pixel overlay the manager draws.
    /// One world unit is one cell; the board's centre is the origin.
    /// </summary>
    public sealed class SectoroidModern
    {
        const int TexPerCell = 2;
        const float MaxTilt = 15f;      // degrees, reached with the cursor on an edge
        const float MaxTwist = 6f;      // roll, strongest in the corners
        const float TiltSmoothTime = 0.35f;
        const float LineZ = -0.25f;     // lines float just above the board (the camera looks along +z)
        const float SparkZ = -0.45f;

        static readonly Color ClearColor = new Color(0.004f, 0.005f, 0.014f);

        readonly Camera cam;
        readonly UniversalAdditionalCameraData camData;
        readonly GameObject root;
        readonly Transform board;
        readonly Material boardMat;
        readonly Material laserMat;     // hot: the cut, the live Wisp, Crawlers, the cursor
        readonly Material glowMat;      // warm: Wisp echoes, the Fuse spark
        readonly Material dimMat;       // the burnt part of a cut
        readonly Material sparkMat;
        readonly Texture2D fieldTex;
        readonly Color[] fieldPx;
        int texVersion = -1, texStage = -1;

        readonly LineRenderer trailLive, trailBurnt, cursor, fuseA, fuseB;
        readonly List<LineRenderer[]> wispLines = new List<LineRenderer[]>();
        readonly List<LineRenderer[]> crawlerLines = new List<LineRenderer[]>();
        readonly ParticleSystem sparks;
        readonly ParticleSystem.Particle[] sparkBuf = new ParticleSystem.Particle[1600];
        readonly List<Vector3> pts = new List<Vector3>();

        Vector3 tilt, tiltVel;
        bool active;

        // Saved classic camera settings, restored when Modern is switched off.
        readonly bool classicOrtho;
        readonly Vector3 classicPos;
        readonly Quaternion classicRot;
        readonly Color classicClear;

        public SectoroidModern(Camera camera)
        {
            cam = camera;
            camData = cam.GetUniversalAdditionalCameraData();
            classicOrtho = cam.orthographic;
            classicPos = cam.transform.position;
            classicRot = cam.transform.rotation;
            classicClear = cam.backgroundColor;

            root = new GameObject("SectoroidModern");
            root.SetActive(false);

            Shader glow = Shader.Find("Sectoroid/Glow");
            Shader add = Shader.Find("Sectoroid/GlowAdditive");
            if (glow == null || add == null) Debug.LogError("[Sectoroid] modern shaders are missing from the build");

            bool hdrTex = SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf);
            fieldTex = new Texture2D(SectoroidBoard.Cols * TexPerCell, SectoroidBoard.Rows * TexPerCell,
                hdrTex ? TextureFormat.RGBAHalf : TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "SectoroidModernField" };
            fieldPx = new Color[fieldTex.width * fieldTex.height];

            boardMat = new Material(glow) { name = "ModernBoard" };
            boardMat.SetTexture("_MainTex", fieldTex);
            laserMat = Additive(add, 5f, "ModernLaser");
            glowMat = Additive(add, 2.6f, "ModernGlow");
            dimMat = Additive(add, 0.9f, "ModernDim");
            sparkMat = Additive(add, 3.2f, "ModernSpark");
            sparkMat.SetTexture("_MainTex", SoftDot(32));

            var boardGo = new GameObject("Board");
            boardGo.transform.SetParent(root.transform, false);
            board = boardGo.transform;

            var field = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(field.GetComponent<Collider>());
            field.name = "Field";
            field.transform.SetParent(board, false);
            field.transform.localScale = new Vector3(SectoroidBoard.Cols, SectoroidBoard.Rows, 1f);
            var fr = field.GetComponent<MeshRenderer>();
            fr.sharedMaterial = boardMat;
            fr.shadowCastingMode = ShadowCastingMode.Off;
            fr.receiveShadows = false;

            trailBurnt = Line("TrailBurnt", dimMat, 0.5f);
            trailLive = Line("TrailLive", laserMat, 0.55f);
            fuseA = Line("FuseA", glowMat, 0.35f);
            fuseB = Line("FuseB", glowMat, 0.35f);
            cursor = Line("Cursor", laserMat, 0.42f);
            cursor.loop = true;

            sparks = BuildSparks();
            BuildVolume();
        }

        static Material Additive(Shader s, float intensity, string name)
        {
            var m = new Material(s) { name = name };
            m.SetColor("_Color", new Color(intensity, intensity, intensity, 1f));
            return m;
        }

        static Texture2D SoftDot(int size)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "SectoroidSoftDot" };
            var px = new Color32[size * size];
            float r = size / 2f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = new Vector2(x + 0.5f - r, y + 0.5f - r).magnitude / r;
                    float a = Mathf.Clamp01(1f - d);
                    byte v = (byte)(255 * a * a);
                    px[y * size + x] = new Color32(255, 255, 255, v);
                }
            t.SetPixels32(px);
            t.Apply(false);
            return t;
        }

        LineRenderer Line(string name, Material m, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(board, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.sharedMaterial = m;
            lr.widthMultiplier = width;
            lr.numCapVertices = 3;
            lr.numCornerVertices = 2;
            lr.alignment = LineAlignment.View;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.positionCount = 0;
            return lr;
        }

        ParticleSystem BuildSparks()
        {
            var go = new GameObject("Sparks");
            go.transform.SetParent(board, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.maxParticles = sparkBuf.Length;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startSpeed = 0f;
            main.startLifetime = 100f;
            main.duration = 1f;
            var emission = ps.emission;
            emission.enabled = false;
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = sparkMat;
            pr.renderMode = ParticleSystemRenderMode.Billboard;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            ps.Play();
            return ps;
        }

        void BuildVolume()
        {
            var go = new GameObject("Bloom");
            go.transform.SetParent(root.transform, false);
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            Bloom bloom = profile.Add<Bloom>();
            bloom.threshold.Override(0.85f);
            bloom.intensity.Override(1.35f);
            bloom.scatter.Override(0.72f);
            bloom.highQualityFiltering.Override(true);
            Tonemapping tone = profile.Add<Tonemapping>();
            tone.mode.Override(TonemappingMode.Neutral);
            Vignette vignette = profile.Add<Vignette>();
            vignette.intensity.Override(0.32f);
            vignette.smoothness.Override(0.5f);
            ChromaticAberration ca = profile.Add<ChromaticAberration>();
            ca.intensity.Override(0.12f);
            volume.sharedProfile = profile;
        }

        // ---- switching ----------------------------------------------------------------------

        public bool Active => active;

        public void SetActive(bool on)
        {
            active = on;
            root.SetActive(on);
            if (on)
            {
                cam.orthographic = false;
                cam.fieldOfView = 36f;
                cam.nearClipPlane = 1f;
                cam.farClipPlane = 1000f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = ClearColor;
                cam.allowHDR = true;
                camData.renderPostProcessing = true;
                camData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
                tilt = Vector3.zero;
                tiltVel = Vector3.zero;
            }
            else
            {
                cam.orthographic = classicOrtho;
                cam.transform.SetPositionAndRotation(classicPos, classicRot);
                cam.backgroundColor = classicClear;
                camData.renderPostProcessing = false;
                camData.antialiasing = AntialiasingMode.None;
            }
        }

        // ---- per frame ----------------------------------------------------------------------

        static Vector3 Local(float cellX, float cellY, float z) =>
            new Vector3(cellX - SectoroidBoard.Cols * 0.5f, SectoroidBoard.Rows * 0.5f - cellY, z);

        static Vector3 CellCentre(Vector2Int c, float z) => Local(c.x + 0.5f, c.y + 0.5f, z);

        public void Render(SectoroidBoard b, List<SectoroidCrawler> crawlers, SectoroidArt art, int stage,
            float time, float dt, float shake, bool cursorHidden)
        {
            if (!active) return;
            if (texVersion != b.Version || texStage != stage) RebuildField(b, stage);
            float pulse = 1f + 0.12f * Mathf.Sin(time * 3f);
            boardMat.SetColor("_Color", new Color(pulse, pulse, pulse, 1f));

            UpdateTilt(b, dt);
            PlaceCamera(time, shake);
            DrawCut(b, art, time);
            DrawWisps(b);
            DrawCrawlers(crawlers);
            DrawCursor(b, time, cursorHidden);
            DrawSparks(art);
        }

        /// <summary>
        /// The labyrinth tilt: the board dips towards the cursor, little near the middle and up to
        /// MaxTilt at an edge, with a roll in the corners; eased so it sways rather than snaps.
        /// </summary>
        void UpdateTilt(SectoroidBoard b, float dt)
        {
            float u = (b.Player.x + 0.5f - SectoroidBoard.Cols * 0.5f) / (SectoroidBoard.Cols * 0.5f);
            float v = (b.Player.y + 0.5f - SectoroidBoard.Rows * 0.5f) / (SectoroidBoard.Rows * 0.5f);
            float near = Mathf.Max(Mathf.Abs(u), Mathf.Abs(v));
            float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 1f, near));
            // Unity is left-handed: -x about X sinks the lower half away from the camera, -y about Y the right half.
            var target = new Vector3(-v * MaxTilt * k, -u * MaxTilt * k, u * v * MaxTwist * k);
            tilt = Vector3.SmoothDamp(tilt, target, ref tiltVel, TiltSmoothTime, Mathf.Infinity, Mathf.Max(dt, 1e-4f));
            board.localRotation = Quaternion.Euler(tilt);
        }

        void PlaceCamera(float time, float shake)
        {
            // Fit the board (plus room for the tilt and the HUD strip) into the view at any aspect.
            float halfFov = cam.fieldOfView * 0.5f * Mathf.Deg2Rad;
            float needH = SectoroidBoard.Rows * 1.32f, needW = SectoroidBoard.Cols * 1.16f;
            float dist = Mathf.Max(needH / (2f * Mathf.Tan(halfFov)), needW / (2f * Mathf.Tan(halfFov) * Mathf.Max(0.1f, cam.aspect)));
            float s = shake * shake;
            var jitter = new Vector3((Mathf.PerlinNoise(time * 32f, 0f) - 0.5f) * 6f * s, (Mathf.PerlinNoise(0f, time * 32f) - 0.5f) * 6f * s, 0f);
            // A little below centre, looking slightly up, so the board reads as a slab and clears the HUD.
            var pos = new Vector3(0f, -dist * 0.09f, -dist) + jitter;
            cam.transform.position = pos;
            cam.transform.rotation = Quaternion.LookRotation(new Vector3(0f, 6f, 0f) + jitter - pos, Vector3.up);
        }

        void RebuildField(SectoroidBoard b, int stage)
        {
            float shift = ((stage - 1) * 0.13f) % 1f;
            Color fastFill = Color.HSVToRGB(Mathf.Repeat(0.6f + shift, 1f), 0.8f, 0.16f);
            Color slowFill = Color.HSVToRGB(Mathf.Repeat(0.05f + shift, 1f), 0.85f, 0.18f);
            Color fastEdge = Color.HSVToRGB(Mathf.Repeat(0.56f + shift, 1f), 0.7f, 1f) * 2.6f;
            Color slowEdge = Color.HSVToRGB(Mathf.Repeat(0.07f + shift, 1f), 0.8f, 1f) * 2.6f;
            Color ringEdge = new Color(0.35f, 0.65f, 1f) * 2.2f;
            Color ringFill = new Color(0.12f, 0.2f, 0.45f); // a dim rim, so a claimed frame still outlines the board
            Color empty = new Color(0.006f, 0.008f, 0.02f);
            Color grid = new Color(0.025f, 0.04f, 0.085f);

            int tw = fieldTex.width, th = fieldTex.height;
            for (int cy = 0; cy < SectoroidBoard.Rows; cy++)
                for (int cx = 0; cx < SectoroidBoard.Cols; cx++)
                {
                    Cell c = b.Get(cx, cy);
                    bool claimed = SectoroidBoard.IsClaimed(c);
                    bool edge = claimed && b.IsEdge(cx, cy);
                    for (int py = 0; py < TexPerCell; py++)
                        for (int px = 0; px < TexPerCell; px++)
                        {
                            int x = cx * TexPerCell + px, y = cy * TexPerCell + py;
                            Color col;
                            if (!claimed)
                                col = (cx % 10 == 0 && px == 0) || (cy % 10 == 0 && py == 0) ? grid : empty;
                            else if (edge)
                                col = c == Cell.Slow ? slowEdge : c == Cell.Fast ? fastEdge : ringEdge;
                            else if (c == Cell.Ring)
                                col = ringFill;
                            else
                            {
                                float plasma = Mathf.Sin(x * 0.05f + stage) + Mathf.Sin(y * 0.07f - stage * 0.7f) + Mathf.Sin((x + y) * 0.033f);
                                float k = 1f + 0.35f * plasma;
                                if (((x + y) & 7) == 0) k *= 1.6f; // a faint diagonal circuit weave
                                col = (c == Cell.Slow ? slowFill : fastFill) * k;
                            }
                            col.a = 1f;
                            fieldPx[(th - 1 - y) * tw + x] = col; // the texture's row 0 is the board's bottom
                        }
                }
            fieldTex.SetPixels(fieldPx);
            fieldTex.Apply(false);
            texVersion = b.Version;
            texStage = stage;
        }

        void DrawCut(SectoroidBoard b, SectoroidArt art, float time)
        {
            if (!b.IsDrawing || b.Trail.Count == 0)
            {
                trailLive.positionCount = 0;
                trailBurnt.positionCount = 0;
                fuseA.positionCount = 0;
                fuseB.positionCount = 0;
                return;
            }
            Color col = b.Mode == DrawMode.Slow ? new Color(1f, 0.42f, 0.12f) : new Color(0.3f, 0.85f, 1f);
            int burnt = b.IsFuseBurning ? Mathf.Clamp(b.FuseIndex, 0, b.Trail.Count - 1) : -1;

            // The cut runs from where it began; the burnt stretch is everything up to the Fuse.
            if (burnt >= 0) SetPath(trailBurnt, b, -1, burnt, new Color(0.9f, 0.18f, 0.06f));
            else trailBurnt.positionCount = 0;
            SetPath(trailLive, b, Mathf.Max(-1, burnt), b.Trail.Count - 1, col);
            trailLive.widthMultiplier = 0.55f + 0.08f * Mathf.Sin(time * 40f); // the laser hums

            if (burnt >= 0)
            {
                Vector3 f = CellCentre(b.Trail[burnt], LineZ - 0.1f);
                float a = time * 18f, r = 1.4f + 0.4f * Mathf.Sin(time * 50f);
                bool flick = Mathf.Repeat(time * 20f, 1f) < 0.5f;
                Color fc = flick ? new Color(1f, 0.95f, 0.4f) : new Color(1f, 0.55f, 0.15f);
                Star(fuseA, f, a, r, fc);
                Star(fuseB, f, a + Mathf.PI * 0.5f, r, fc);
                Vector2Int fc2 = b.Trail[burnt];
                art.Spark(new Vector2(SectoroidArt.Px(fc2.x + 0.5f), SectoroidArt.Py(fc2.y + 0.5f)), fc, 30f, 0.35f, 1);
            }
            else
            {
                fuseA.positionCount = 0;
                fuseB.positionCount = 0;
            }
        }

        /// <summary>A polyline through the cut from index `from` (-1 = where it began) to `to`, corners only.</summary>
        void SetPath(LineRenderer lr, SectoroidBoard b, int from, int to, Color col)
        {
            pts.Clear();
            Vector2Int prevDir = Vector2Int.zero;
            Vector2Int last = from < 0 ? b.CutOrigin : b.Trail[from];
            pts.Add(CellCentre(last, LineZ));
            for (int i = from + 1; i <= to; i++)
            {
                Vector2Int c = b.Trail[i];
                Vector2Int d = c - last;
                if (d == prevDir && pts.Count > 1) pts[pts.Count - 1] = CellCentre(c, LineZ);
                else pts.Add(CellCentre(c, LineZ));
                prevDir = d;
                last = c;
            }
            if (pts.Count < 2) pts.Add(pts[0] + new Vector3(0.01f, 0f, 0f));
            lr.positionCount = pts.Count;
            for (int i = 0; i < pts.Count; i++) lr.SetPosition(i, pts[i]);
            lr.startColor = lr.endColor = col;
        }

        static void Star(LineRenderer lr, Vector3 c, float ang, float r, Color col)
        {
            var d = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f) * r;
            lr.positionCount = 2;
            lr.SetPosition(0, c - d);
            lr.SetPosition(1, c + d);
            lr.startColor = lr.endColor = col;
        }

        void DrawWisps(SectoroidBoard b)
        {
            int n = SectoroidRibbon.TrailLength;
            while (wispLines.Count < b.Wisps.Count)
            {
                var set = new LineRenderer[n + 1];
                for (int i = 0; i < n; i++) set[i] = Line("WispEcho", glowMat, 0.3f);
                set[n] = Line("Wisp", laserMat, 0.5f);
                wispLines.Add(set);
            }
            for (int w = 0; w < wispLines.Count; w++)
            {
                LineRenderer[] set = wispLines[w];
                bool on = w < b.Wisps.Count;
                for (int i = 0; i <= n; i++) set[i].enabled = on;
                if (!on) continue;
                SectoroidRibbon r = b.Wisps[w];
                for (int k = 0; k < n; k++)
                {
                    int idx = ((r.HistHead - k) % n + n) % n;
                    Color c = Color.HSVToRGB(Mathf.Repeat(r.Hue + k * 0.07f, 1f), 0.9f, 1f);
                    c.a = (1f - k / (float)n) * 0.75f;
                    Segment(set[k], r.HistA[idx], r.HistB[idx], c, LineZ + 0.02f * k);
                }
                Color head = Color.HSVToRGB(Mathf.Repeat(r.Hue, 1f), 0.35f, 1f);
                Segment(set[n], r.A, r.B, head, LineZ - 0.05f);
            }
        }

        static void Segment(LineRenderer lr, Vector2 a, Vector2 b, Color c, float z)
        {
            lr.positionCount = 2;
            Vector3 pa = Local(a.x, a.y, z), pb = Local(b.x, b.y, z);
            if ((pb - pa).sqrMagnitude < 1e-4f) pb += new Vector3(0.05f, 0f, 0f);
            lr.SetPosition(0, pa);
            lr.SetPosition(1, pb);
            lr.startColor = lr.endColor = c;
        }

        void DrawCrawlers(List<SectoroidCrawler> crawlers)
        {
            while (crawlerLines.Count < crawlers.Count)
                crawlerLines.Add(new[] { Line("CrawlerA", laserMat, 0.48f), Line("CrawlerB", laserMat, 0.48f) });
            for (int i = 0; i < crawlerLines.Count; i++)
            {
                LineRenderer[] set = crawlerLines[i];
                bool on = i < crawlers.Count;
                set[0].enabled = set[1].enabled = on;
                if (!on) continue;
                SectoroidCrawler c = crawlers[i];
                Vector2 p = Vector2.Lerp(c.Prev, c.Cell, c.Tween) + new Vector2(0.5f, 0.5f);
                Vector3 centre = Local(p.x, p.y, LineZ - 0.15f);
                Color col = c.IsHunter ? new Color(1f, 0.3f, 0.85f) : new Color(0.35f, 0.9f, 1f);
                float a = c.Spin * Mathf.Deg2Rad, r = c.IsHunter ? 3.4f : 2.8f;
                Star(set[0], centre, a, r, col);
                Star(set[1], centre, a + Mathf.PI * 0.5f, r, col);
            }
        }

        void DrawCursor(SectoroidBoard b, float time, bool hidden)
        {
            if (hidden)
            {
                cursor.enabled = false;
                return;
            }
            cursor.enabled = true;
            Vector3 c = CellCentre(b.Player, LineZ - 0.3f);
            float r = 1.7f + 0.25f * Mathf.Sin(time * 10f), a = time * 2.5f;
            cursor.positionCount = 4;
            for (int i = 0; i < 4; i++)
            {
                float ang = a + i * Mathf.PI * 0.5f;
                cursor.SetPosition(i, c + new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f) * r);
            }
            Color col = !b.IsDrawing ? new Color(1f, 0.92f, 0.3f) : b.Mode == DrawMode.Slow ? new Color(1f, 0.55f, 0.15f) : Color.white;
            cursor.startColor = cursor.endColor = col;
        }

        /// <summary>The manager's particles (pixel coordinates) drawn as glowing dots on the board.</summary>
        void DrawSparks(SectoroidArt art)
        {
            int n = Mathf.Min(art.Particles.Count, sparkBuf.Length);
            for (int i = 0; i < n; i++)
            {
                SectoroidArt.Particle p = art.Particles[i];
                float life = 1f - p.Life / p.MaxLife;
                float cellX = p.Pos.x / SectoroidArt.CellPx, cellY = (p.Pos.y - SectoroidArt.FieldY) / SectoroidArt.CellPx;
                Color32 c = p.Color;
                c.a = (byte)(255 * Mathf.Clamp01(life));
                sparkBuf[i] = new ParticleSystem.Particle
                {
                    position = Local(cellX, cellY, SparkZ),
                    startSize = 0.6f + 0.9f * life,
                    startColor = c,
                    startLifetime = 100f,
                    remainingLifetime = 100f
                };
            }
            sparks.SetParticles(sparkBuf, n);
        }
    }
}
