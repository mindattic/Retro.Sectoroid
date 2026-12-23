using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Sectoroid
{
    /// <summary>
    /// Sectoroid: walk the claimed edges, cut lines across open space, and claim 75% of the field
    /// while the Wisp roams, Crawlers patrol, Hunters chase and the Fuse burns.
    /// This owns the states (title and attract demo, play, death, stage clear, pause, initials,
    /// game over), lives and stages, input, screen shake and hit-stop, and the -shots self-test.
    /// </summary>
    public sealed class SectoroidGameManager : MonoBehaviour
    {
        enum State { Title, Playing, Dying, StageClear, Paused, Initials, GameOver }

        public const int StartingLives = 3;
        public const float TargetClaimPercentage = 75f;
        public const int BonusPerPercentOverTarget = 1000;
        public const int SplitBonusPerRoom = 2500;
        const float DeathHitStop = 0.09f;
        const float SplitHitStop = 0.06f;
        const float RespawnGrace = 2f;

        PixelCanvas classicCv;      // the whole Classic picture
        PixelCanvas overlayCv;      // Modern: only the HUD, callouts and panels, over the 3D view
        PixelCanvas cv => modernOn ? overlayCv : classicCv;
        SectoroidModern modern;
        bool modernOn;
        float frameDt;
        SectoroidArt art;
        SectoroidSynthAudio audioOut;
        SectoroidLeaderboard leaderboard;
        SectoroidBot bot;
        SectoroidBoard board;
        readonly List<SectoroidCrawler> crawlers = new List<SectoroidCrawler>();
        readonly List<SectoroidHud.Callout> callouts = new List<SectoroidHud.Callout>();
        readonly int[] huntField = new int[SectoroidBoard.Cols * SectoroidBoard.Rows];
        readonly System.Random rng = new System.Random();

        State state = State.Title;
        State resumeState = State.Playing;
        bool demo = true;
        bool botPlays = true;
        int stage = 1;
        int lives = StartingLives;
        float time, stateTime;
        float readyTimer;
        float invuln;
        float hitStop;
        float trauma;
        float huntTimer;
        float flash;
        Color32 flashColor;
        int lastVersion = -1;
        int captures;
        int stageClearBonus;
        bool crt = true;
        bool preferHorizontal = true;
        Vector2Int padDir, padPrev;
        bool movedThisFrame;
        Vector2Int lastPlayer;
        Texture2D scanlines;
        string shotsDir;
        bool keepAlive; // self-test: deaths don't end the run until the last scene
        bool tour;      // --tour: the bot plays real games for filming, looping, and Esc quits
        float tourClock;
        const float TourTitleSeconds = 6f;
        const float TourGameSeconds = 150f;

        // Initials entry
        readonly char[] initials = { 'A', 'A', 'A' };
        int initialPos;
        int highlightRank = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<SectoroidGameManager>() == null)
                new GameObject("Sectoroid").AddComponent<SectoroidGameManager>();
        }

        void Awake()
        {
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 1;
            Application.runInBackground = true;

            if (Camera.main == null)
            {
                var camGo = new GameObject("Camera") { tag = "MainCamera" };
                Camera cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                camGo.AddComponent<AudioListener>();
            }
            else if (FindAnyObjectByType<AudioListener>() == null)
            {
                Camera.main.gameObject.AddComponent<AudioListener>();
            }

            classicCv = new PixelCanvas(SectoroidArt.W, SectoroidArt.H);
            overlayCv = new PixelCanvas(SectoroidArt.W, SectoroidArt.H);
            art = new SectoroidArt();
            audioOut = new SectoroidSynthAudio(gameObject) { Muted = PlayerPrefs.GetInt("muted", 0) == 1 };
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-shots") shotsDir = args[i + 1];
            tour = shotsDir == null && Array.IndexOf(args, "--tour") >= 0;
            leaderboard = new SectoroidLeaderboard(shotsDir != null ? "sectoroid_highscores_selftest.json" : "sectoroid_highscores.json");
            bot = new SectoroidBot(Environment.TickCount);
            crt = PlayerPrefs.GetInt("crt", 1) == 1;
            string saved = PlayerPrefs.GetString("initials", "AAA");
            for (int i = 0; i < 3 && i < saved.Length; i++) initials[i] = saved[i];

            scanlines = new Texture2D(1, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            scanlines.SetPixels32(new[] { new Color32(0, 0, 0, 0), new Color32(0, 0, 0, 70) });
            scanlines.Apply(false);

            modern = new SectoroidModern(Camera.main);
            // The self-test's framebuffer shots are of the Classic picture; it shows Modern itself later.
            SetMode(shotsDir == null && (tour || PlayerPrefs.GetInt("modern", 0) == 1), false);

            board = new SectoroidBoard();
            board.OnCapture += HandleCapture;
            board.OnSplit += HandleSplit;
            board.OnCutStarted += () => Sound(Sfx.CutStart, 1f);
            board.OnFuseIgnited += HandleFuseIgnited;
            board.OnFuseHit += () => Die("FUSE");

            ToTitle();
            if (shotsDir != null) StartCoroutine(ShotScript());
        }

        // ---- state changes -------------------------------------------------------------------

        /// <summary>Classic (the pixel framebuffer) or Modern (3D board, bloom, lasers, tilt); chosen on the title.</summary>
        void SetMode(bool on, bool save)
        {
            modernOn = on;
            modern.SetActive(on);
            if (save && shotsDir == null)
            {
                PlayerPrefs.SetInt("modern", on ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        /// <summary>Left/Right (or the pad's stick or d-pad, Tab, or pad X) on the title picks the look; the attract demo behind switches at once.</summary>
        void HandleModeKeys()
        {
            bool want = modernOn;
            if (Down(KeyCode.LeftArrow, KeyCode.A) || PadPressed(Vector2Int.left)) want = false;
            if (Down(KeyCode.RightArrow, KeyCode.D) || PadPressed(Vector2Int.right)) want = true;
            if (Down(KeyCode.JoystickButton2, KeyCode.Tab)) want = !modernOn;
            if (want == modernOn) return;
            SetMode(want, !tour);
            audioOut.Play(Sfx.Blip);
        }

        void SetupStage(int s, bool resetScore)
        {
            stage = s;
            board.ResetBoard(resetScore);
            board.Wisps.Clear();
            int wispCount = s >= 2 ? 2 : 1;
            float speedScale = Mathf.Min(1.6f, 1f + 0.07f * (s - 1));
            for (int i = 0; i < wispCount; i++)
            {
                var at = new Vector2(80f + (wispCount == 1 ? 0f : i == 0 ? -28f : 28f), 40f + rng.Next(20));
                board.Wisps.Add(new SectoroidRibbon(rng.Next(), at, speedScale, i * 0.5f));
            }

            crawlers.Clear();
            float speed = Mathf.Min(60f, 32f + 4f * (s - 1));
            int normals = Mathf.Min(4, 2 + (s - 1) / 2);
            var starts = new (Vector2Int at, Vector2Int dir, bool cw)[]
            {
                (new Vector2Int(0, 0), new Vector2Int(1, 0), true),
                (new Vector2Int(SectoroidBoard.Cols - 1, 0), new Vector2Int(-1, 0), false),
                (new Vector2Int(0, SectoroidBoard.Rows - 1), new Vector2Int(0, -1), true),
                (new Vector2Int(SectoroidBoard.Cols - 1, SectoroidBoard.Rows - 1), new Vector2Int(0, -1), false),
            };
            for (int i = 0; i < normals; i++)
                crawlers.Add(new SectoroidCrawler(starts[i].at, starts[i].dir, starts[i].cw, false, speed, rng.Next()));
            int hunters = s >= 6 ? 2 : s >= 3 ? 1 : 0;
            float hunterSpeed = Mathf.Min(44f, 30f + 2f * (s - 3));
            for (int i = 0; i < hunters; i++)
                crawlers.Add(new SectoroidCrawler(i == 0 ? new Vector2Int(SectoroidBoard.Cols / 2, 0) : new Vector2Int(0, SectoroidBoard.Rows / 2),
                    new Vector2Int(1, 0), true, true, hunterSpeed, rng.Next()));

            board.PlaceCursor(new Vector2Int(SectoroidBoard.Cols / 2, SectoroidBoard.Rows - 1));
            lastVersion = board.Version;
            bot.Reset();
            art.ClearParticles();
            invuln = 1.2f;
            readyTimer = demo ? 0.3f : 1.4f;
        }

        void ToTitle()
        {
            state = State.Title;
            stateTime = 0f;
            demo = true;
            botPlays = true;
            tourClock = 0f;
            lives = StartingLives;
            callouts.Clear();
            audioOut.Silence();
            SetupStage(1 + rng.Next(3), true);
        }

        void StartGame()
        {
            demo = false;
            botPlays = tour;
            tourClock = 0f;
            lives = StartingLives;
            captures = 0;
            callouts.Clear();
            highlightRank = -1;
            SetupStage(1, true);
            state = State.Playing;
            stateTime = 0f;
            audioOut.Play(Sfx.Start);
            Callout("STAGE 1", SectoroidArt.White, 1.4f, 96, 2);
        }

        void NextStage()
        {
            SetupStage(stage + 1, false);
            state = demo ? State.Title : State.Playing;
            stateTime = 0f;
            if (tour) SetMode(!modernOn, false);
            if (!demo)
            {
                audioOut.Play(Sfx.Start);
                string extra = stage == 2 ? "TWO WISPS!" : stage == 3 ? "HUNTER CRAWLER!" : stage == 6 ? "TWO HUNTERS!" : "";
                Callout("STAGE " + stage, SectoroidArt.White, 1.6f, 90, 2);
                if (extra.Length > 0)
                {
                    Callout(extra, SectoroidArt.Magenta, 1.8f, 112);
                    audioOut.Play(Sfx.Warning);
                }
            }
        }

        void EndGame()
        {
            audioOut.Silence();
            audioOut.Play(Sfx.GameOver);
            stateTime = 0f;
            if (!tour && leaderboard.Qualifies(board.Score))
            {
                state = State.Initials;
                initialPos = 0;
            }
            else state = State.GameOver;
        }

        void SubmitInitials()
        {
            string ini = new string(initials);
            if (shotsDir == null)
            {
                PlayerPrefs.SetString("initials", ini);
                PlayerPrefs.Save();
            }
            highlightRank = leaderboard.Add(ini, board.Score, stage);
            state = State.GameOver;
            stateTime = 0f;
            audioOut.Play(Sfx.Capture);
        }

        // ---- events from the board ------------------------------------------------------------

        void Sound(Sfx s, float pitch = 1f)
        {
            if (!demo) audioOut.Play(s, pitch);
        }

        void Callout(string text, Color32 c, float life, int y, int scale = 1)
        {
            if (demo && state == State.Title && shotsDir == null) return;
            callouts.Add(new SectoroidHud.Callout { Text = text, Color = c, Life = life, MaxLife = life, Y = y, Scale = scale });
        }

        void HandleCapture(int cells, DrawMode mode, Vector2 centre)
        {
            captures++;
            int points = cells * (mode == DrawMode.Slow ? SectoroidBoard.PointsPerCellSlow : SectoroidBoard.PointsPerCellFast);
            art.CaptureBurst(board, centre, cells, mode);
            Sound(cells > 900 ? Sfx.BigCapture : Sfx.Capture, mode == DrawMode.Slow ? 0.85f : 1f);
            float pct = cells * 100f / ((SectoroidBoard.Cols - 2) * (SectoroidBoard.Rows - 2));
            Callout("+" + points + (pct >= 1f ? "  " + pct.ToString("0") + "%" : ""), mode == DrawMode.Slow ? SectoroidArt.Orange : SectoroidArt.Cyan, 1.1f, Mathf.Clamp(SectoroidArt.Py(centre.y), 40, 190));
            if (cells > 900) trauma = Mathf.Max(trauma, 0.35f);
            flash = Mathf.Max(flash, Mathf.Clamp01(cells / 3000f) * 0.35f);
            flashColor = SectoroidArt.White;

            if (board.ClaimedPercentage >= TargetClaimPercentage && (state == State.Playing || state == State.Title))
            {
                int over = Mathf.Max(0, Mathf.FloorToInt(board.ClaimedPercentage - TargetClaimPercentage));
                stageClearBonus = over * BonusPerPercentOverTarget;
                board.AddBonusScore(stageClearBonus);
                board.ControlsLocked = true;
                audioOut.Silence();
                Sound(Sfx.StageClear);
                resumeState = state;
                state = State.StageClear;
                stateTime = 0f;
                Debug.Log("[Sectoroid] stage " + stage + " clear at " + board.ClaimedPercentage.ToString("0.0") + "% bonus " + stageClearBonus + " score " + board.Score);
            }
        }

        void HandleSplit(int rooms)
        {
            int bonus = rooms * SplitBonusPerRoom;
            board.AddBonusScore(bonus);
            Sound(Sfx.Split);
            Callout("SPLIT!  +" + bonus, SectoroidArt.Yellow, 1.8f, 70, 2);
            hitStop = Mathf.Max(hitStop, SplitHitStop);
            trauma = Mathf.Max(trauma, 0.5f);
            foreach (SectoroidRibbon w in board.Wisps)
                art.Spark(new Vector2(SectoroidArt.Px(w.A.x), SectoroidArt.Py(w.A.y)), SectoroidArt.Yellow, 70f, 1.1f, 60);
        }

        void HandleFuseIgnited()
        {
            Sound(Sfx.FuseLit);
            Callout("FUSE!", SectoroidArt.Red, 0.8f, 30);
        }

        void Die(string cause)
        {
            if (state != State.Playing && state != State.Title) return;
            if (cause != "FUSE" && invuln > 0f) return;
            resumeState = state;
            state = State.Dying;
            stateTime = 0f;
            lives--;
            board.ControlsLocked = true;
            hitStop = DeathHitStop;
            trauma = 1f;
            flash = 0.6f;
            flashColor = SectoroidArt.Red;
            audioOut.Silence();
            Sound(Sfx.Death);
            var at = new Vector2(SectoroidArt.Px(board.Player.x + 0.5f), SectoroidArt.Py(board.Player.y + 0.5f));
            art.Spark(at, SectoroidArt.Red, 90f, 1.2f, 70);
            art.Spark(at, SectoroidArt.Orange, 60f, 1.0f, 50);
            art.Spark(at, SectoroidArt.Yellow, 30f, 0.8f, 25);
            Debug.Log("[Sectoroid] hit by " + cause + " on stage " + stage + ", lives left " + lives);
        }

        void AfterDeath()
        {
            if (keepAlive && lives < 2) lives = StartingLives;
            if (lives <= 0)
            {
                if (resumeState == State.Title) { ToTitle(); return; }
                EndGame();
                return;
            }
            board.AbortCut();
            board.ControlsLocked = false;
            foreach (SectoroidCrawler c in crawlers) c.Respawn(board);
            bot.Reset();
            invuln = RespawnGrace;
            state = resumeState;
            stateTime = 0f;
            if (state == State.Playing)
            {
                Callout(lives == 1 ? "LAST LIFE!" : lives + " LIVES LEFT", SectoroidArt.Yellow, 1.3f, 100);
                audioOut.Play(lives == 1 ? Sfx.Warning : Sfx.Respawn);
            }
        }

        // ---- loop -----------------------------------------------------------------------------

        void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            frameDt = dt;
            time += dt;
            stateTime += dt;
            if (tour) TourUpdate(dt);
            else HandleInput();

            if (hitStop > 0f) hitStop -= dt;
            else Tick(dt);

            trauma = Mathf.Max(0f, trauma - dt * 1.6f);
            flash = Mathf.Max(0f, flash - dt * 2f);
            art.UpdateParticles(dt);
            for (int i = callouts.Count - 1; i >= 0; i--)
            {
                callouts[i].Life -= dt;
                if (callouts[i].Life <= 0f) callouts.RemoveAt(i);
            }

            Render();
            cv.Upload();
        }

        void Tick(float dt)
        {
            switch (state)
            {
                case State.Title:
                case State.Playing:
                    if (readyTimer > 0f) { readyTimer -= dt; break; }
                    RunWorld(dt);
                    break;
                case State.Dying:
                    if (stateTime > 1.4f) AfterDeath();
                    break;
                case State.StageClear:
                    foreach (SectoroidRibbon w in board.Wisps) w.Update(dt * 0.3f, board);
                    if (stateTime > 2.8f)
                    {
                        if (resumeState == State.Title) { demo = true; SetupStage(1 + rng.Next(3), true); state = State.Title; }
                        else NextStage();
                    }
                    break;
                case State.GameOver:
                    if (stateTime > (tour ? 5f : 15f))
                    {
                        if (tour) SetMode(!modernOn, false);
                        ToTitle();
                    }
                    break;
            }
        }

        void RunWorld(float dt)
        {
            invuln = Mathf.Max(0f, invuln - dt);

            Vector2Int dir;
            bool fast, slow;
            if (botPlays) (dir, fast, slow) = bot.Think(board, crawlers);
            else ReadPlayInput(out dir, out fast, out slow);

            board.Step(dt, dir, fast, slow);
            if (state != State.Playing && state != State.Title) return; // a capture cleared the stage, or the Fuse got us

            movedThisFrame = board.Player != lastPlayer;
            lastPlayer = board.Player;
            if (!demo) audioOut.Drive(board.IsDrawing, board.Mode == DrawMode.Slow, movedThisFrame || (dir != Vector2Int.zero && (fast || slow)), board.IsFuseBurning);

            foreach (SectoroidRibbon w in board.Wisps) w.Update(dt, board);

            if (board.Version != lastVersion)
            {
                lastVersion = board.Version;
                foreach (SectoroidCrawler c in crawlers) c.Rehome(board);
            }

            bool anyHunter = false;
            foreach (SectoroidCrawler c in crawlers) anyHunter |= c.IsHunter;
            if (anyHunter)
            {
                huntTimer -= dt;
                if (huntTimer <= 0f)
                {
                    huntTimer = 0.12f;
                    board.EdgeDistanceField(board.IsDrawing ? board.CutOrigin : board.Player, huntField);
                }
            }
            foreach (SectoroidCrawler c in crawlers) c.Update(dt, board, anyHunter ? huntField : null);

            foreach (SectoroidRibbon w in board.Wisps)
                if (w.HitsCut(board)) { Die("WISP"); return; }
            foreach (SectoroidCrawler c in crawlers)
                if (c.Touches(board.Player)) { Die(c.IsHunter ? "HUNTER" : "CRAWLER"); return; }
        }

        /// <summary>
        /// --tour: the title and its attract demo for a few seconds, then a real game (sound, callouts,
        /// stages) with the bot on the controls, the look flipping between Classic and Modern at each
        /// stage and each game; game over goes back to the title without initials. Esc, or the pad's Back or Start, quits.
        /// </summary>
        void TourUpdate(float dt)
        {
            if (Down(KeyCode.Escape, KeyCode.JoystickButton6, KeyCode.JoystickButton7))
            {
                Debug.Log("[Sectoroid] tour stopped by a key press");
                Application.Quit();
                return;
            }
            tourClock += dt;
            if (demo && tourClock > TourTitleSeconds && (state == State.Title || state == State.Dying || state == State.StageClear))
            {
                hitStop = 0f;
                StartGame();
            }
            else if (!demo && state == State.Playing && tourClock > TourGameSeconds)
            {
                lives = 0;
                EndGame();
            }
        }

        // ---- input ----------------------------------------------------------------------------

        static bool Down(params KeyCode[] keys)
        {
            foreach (KeyCode k in keys) if (Input.GetKeyDown(k)) return true;
            return false;
        }

        static bool Held(params KeyCode[] keys)
        {
            foreach (KeyCode k in keys) if (Input.GetKey(k)) return true;
            return false;
        }

        /// <summary>The gamepad's left stick, or its d-pad when the stick is centred, as a grid step (down is +y).</summary>
        static Vector2Int ReadPad()
        {
            float ax = Input.GetAxisRaw("PadStickX"), ay = Input.GetAxisRaw("PadStickY");
            if (Mathf.Abs(ax) <= 0.5f && Mathf.Abs(ay) <= 0.5f) { ax = Input.GetAxisRaw("PadDPadX"); ay = Input.GetAxisRaw("PadDPadY"); }
            int h = Mathf.Abs(ax) > 0.5f ? (ax > 0 ? 1 : -1) : 0;
            int v = Mathf.Abs(ay) > 0.5f ? (ay > 0 ? -1 : 1) : 0;
            if (h != 0 && v != 0)
            {
                if (Mathf.Abs(ax) >= Mathf.Abs(ay)) v = 0;
                else h = 0;
            }
            return new Vector2Int(h, v);
        }

        /// <summary>True on the frame the pad first points in d, so menus step once per push.</summary>
        bool PadPressed(Vector2Int d) => padDir == d && padPrev != d;

        void ReadPlayInput(out Vector2Int dir, out bool fast, out bool slow)
        {
            if (Down(KeyCode.LeftArrow, KeyCode.RightArrow, KeyCode.A, KeyCode.D)) preferHorizontal = true;
            if (Down(KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.W, KeyCode.S)) preferHorizontal = false;

            int h = 0, v = 0;
            if (Held(KeyCode.LeftArrow, KeyCode.A)) h -= 1;
            if (Held(KeyCode.RightArrow, KeyCode.D)) h += 1;
            if (Held(KeyCode.UpArrow, KeyCode.W)) v -= 1;
            if (Held(KeyCode.DownArrow, KeyCode.S)) v += 1;
            if (h == 0 && v == 0)
            {
                float ax = Input.GetAxisRaw("Horizontal"), ay = Input.GetAxisRaw("Vertical");
                if (Mathf.Abs(ax) > 0.5f) h = ax > 0 ? 1 : -1;
                if (Mathf.Abs(ay) > 0.5f) v = ay > 0 ? -1 : 1;
                if (h != 0 && v != 0) preferHorizontal = Mathf.Abs(ax) >= Mathf.Abs(ay);
            }
            if (h == 0 && v == 0)
            {
                h = padDir.x;
                v = padDir.y;
            }

            if (h != 0 && v != 0)
            {
                // Both held: the newer one wins, unless it can't move and the other can.
                var first = preferHorizontal ? new Vector2Int(h, 0) : new Vector2Int(0, v);
                var second = preferHorizontal ? new Vector2Int(0, v) : new Vector2Int(h, 0);
                dir = CanGo(first) || !CanGo(second) ? first : second;
            }
            else dir = new Vector2Int(h, v);

            // Pad: A, B, R1 cut fast; X, Y, R2 cut slow.
            fast = Held(KeyCode.Return, KeyCode.KeypadEnter, KeyCode.Space, KeyCode.Z,
                KeyCode.JoystickButton0, KeyCode.JoystickButton1, KeyCode.JoystickButton5);
            slow = Held(KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftShift, KeyCode.RightShift, KeyCode.X,
                KeyCode.JoystickButton2, KeyCode.JoystickButton3) || Input.GetAxisRaw("PadRightTrigger") > 0.5f;
        }

        bool CanGo(Vector2Int d)
        {
            Vector2Int n = board.Player + d;
            Cell c = board.Get(n);
            return board.IsDrawing ? c != Cell.Trail : board.IsEdge(n) || c == Cell.Empty;
        }

        void HandleInput()
        {
            padPrev = padDir;
            padDir = ReadPad();
            bool confirm = Down(KeyCode.Return, KeyCode.KeypadEnter, KeyCode.JoystickButton7);
            bool pause = Down(KeyCode.Escape, KeyCode.P, KeyCode.JoystickButton7);

            // Letters typed as initials must not also toggle sound, scanlines or fullscreen.
            bool hotkeys = state != State.Initials;
            if (hotkeys && Down(KeyCode.M))
            {
                audioOut.Muted = !audioOut.Muted;
                PlayerPrefs.SetInt("muted", audioOut.Muted ? 1 : 0);
                callouts.Add(new SectoroidHud.Callout { Text = audioOut.Muted ? "SOUND OFF" : "SOUND ON", Color = SectoroidArt.White, Life = 1f, MaxLife = 1f, Y = 26 });
                audioOut.Play(Sfx.Blip);
            }
            if (hotkeys && Down(KeyCode.C))
            {
                crt = !crt;
                PlayerPrefs.SetInt("crt", crt ? 1 : 0);
                audioOut.Play(Sfx.Blip);
            }
            if (hotkeys && Down(KeyCode.F))
            {
                Screen.fullScreen = !Screen.fullScreen;
                audioOut.Play(Sfx.Blip);
            }

            switch (state)
            {
                case State.Title:
                    if (shotsDir != null) break;
                    HandleModeKeys();
                    if (confirm || Down(KeyCode.Space, KeyCode.JoystickButton0)) StartGame();
                    else if (Down(KeyCode.Escape)) Application.Quit();
                    break;
                case State.Dying:
                case State.StageClear:
                    // The attract demo still shows "PRESS ENTER TO START" while its bot dies or clears a stage.
                    if (resumeState != State.Title || shotsDir != null) break;
                    HandleModeKeys();
                    if (confirm || Down(KeyCode.Space, KeyCode.JoystickButton0))
                    {
                        hitStop = 0f;
                        StartGame();
                    }
                    break;
                case State.Playing:
                    if (pause && !demo && shotsDir == null)
                    {
                        state = State.Paused;
                        audioOut.Silence();
                        audioOut.Play(Sfx.Pause);
                    }
                    break;
                case State.Paused:
                    if (pause || confirm) { state = State.Playing; audioOut.Play(Sfx.Pause); }
                    else if (Down(KeyCode.Q, KeyCode.JoystickButton6))
                    {
                        ToTitle();
                        audioOut.Play(Sfx.Back);
                    }
                    break;
                case State.Initials:
                    if (shotsDir != null || stateTime < 0.6f) break;
                    HandleInitials(confirm);
                    break;
                case State.GameOver:
                    if (shotsDir != null || stateTime < 1.0f) break;
                    if (Down(KeyCode.R)) StartGame();
                    else if (confirm || Down(KeyCode.Space, KeyCode.Escape, KeyCode.JoystickButton0))
                    {
                        ToTitle();
                        audioOut.Play(Sfx.Back);
                    }
                    break;
            }
        }

        void HandleInitials(bool confirm)
        {
            foreach (char ch in Input.inputString)
            {
                char u = char.ToUpperInvariant(ch);
                if (u >= 'A' && u <= 'Z')
                {
                    initials[initialPos] = u;
                    audioOut.Play(Sfx.Blip);
                    if (initialPos < 2) initialPos++;
                }
                else if (ch == '\b' && initialPos > 0)
                {
                    initialPos--;
                    audioOut.Play(Sfx.Cursor);
                }
            }
            if (Down(KeyCode.UpArrow) || PadPressed(Vector2Int.down)) { initials[initialPos] = initials[initialPos] == 'Z' ? 'A' : (char)(initials[initialPos] + 1); audioOut.Play(Sfx.Blip); }
            if (Down(KeyCode.DownArrow) || PadPressed(Vector2Int.up)) { initials[initialPos] = initials[initialPos] == 'A' ? 'Z' : (char)(initials[initialPos] - 1); audioOut.Play(Sfx.Blip); }
            if ((Down(KeyCode.LeftArrow) || PadPressed(Vector2Int.left)) && initialPos > 0) { initialPos--; audioOut.Play(Sfx.Cursor); }
            if ((Down(KeyCode.RightArrow) || PadPressed(Vector2Int.right)) && initialPos < 2) { initialPos++; audioOut.Play(Sfx.Cursor); }
            if (confirm || Down(KeyCode.JoystickButton0))
            {
                if (initialPos < 2) { initialPos++; audioOut.Play(Sfx.Cursor); }
                else SubmitInitials();
            }
        }

        // ---- drawing --------------------------------------------------------------------------

        void Render()
        {
            bool blink = (invuln > 0f && Mathf.Repeat(time * 12f, 1f) < 0.4f) || state == State.Dying && stateTime > 0.1f;
            if (modernOn)
            {
                overlayCv.Clear(new Color32(0, 0, 0, 0));
                modern.Render(board, crawlers, art, stage, time, frameDt, trauma, blink);
            }
            else
            {
                art.DrawField(cv, board, stage, time);
                art.DrawCut(cv, board, time);
                foreach (SectoroidRibbon w in board.Wisps) art.DrawWisp(cv, w);
                foreach (SectoroidCrawler c in crawlers) art.DrawCrawler(cv, c);
                art.DrawCursor(cv, board, time, blink);
                art.DrawParticles(cv);
            }

            if (flash > 0f) cv.RectBlend(0, SectoroidArt.FieldY, SectoroidArt.W, SectoroidArt.H - SectoroidArt.FieldY, flashColor, flash * 0.5f);

            SectoroidHud.DrawTop(cv, board, stage, Mathf.Max(0, lives), TargetClaimPercentage, time, leaderboard.Best);
            SectoroidHud.DrawCallouts(cv, callouts);

            const int cx = SectoroidArt.W / 2;
            switch (state)
            {
                case State.Title:
                    DrawTitle();
                    break;
                case State.Playing:
                    if (readyTimer > 0f) cv.TextCentered("READY!", cx, 120, SectoroidArt.Yellow, 2);
                    break;
                case State.StageClear:
                    if (resumeState == State.Title) { DrawTitle(); break; }
                    SectoroidHud.Panel(cv, 70, 68, SectoroidArt.Green);
                    cv.TextCentered("STAGE " + stage + " CLEAR!", cx, 78, SectoroidArt.Green, 2);
                    cv.TextCentered("CLAIMED " + board.ClaimedPercentage.ToString("0.0") + "%", cx, 100, SectoroidArt.White);
                    cv.TextCentered(stageClearBonus > 0 ? "BONUS +" + stageClearBonus : "NO BONUS - GO PAST 75% FOR MORE", cx, 112, stageClearBonus > 0 ? SectoroidArt.Yellow : SectoroidArt.Grey);
                    cv.TextCentered("SCORE " + board.Score, cx, 124, SectoroidArt.White);
                    break;
                case State.Dying:
                    if (resumeState == State.Title) DrawTitle();
                    break;
                case State.Paused:
                    SectoroidHud.Panel(cv, 70, 60, SectoroidArt.Cyan);
                    cv.TextCentered("PAUSED", cx, 78, SectoroidArt.Cyan, 2);
                    cv.TextCentered("ENTER OR P TO GO ON", cx, 100, SectoroidArt.White);
                    cv.TextCentered("Q FOR THE TITLE", cx, 112, SectoroidArt.Grey);
                    break;
                case State.Initials:
                    DrawInitials();
                    break;
                case State.GameOver:
                    DrawGameOver();
                    break;
            }
        }

        void DrawTitle()
        {
            const int cx = SectoroidArt.W / 2;
            cv.RectBlend(0, SectoroidArt.FieldY, SectoroidArt.W, SectoroidArt.H - SectoroidArt.FieldY, SectoroidArt.C(0, 0, 8), 0.55f);
            SectoroidHud.Title(cv, 30, time);
            cv.TextCentered("CUT THE FIELD. CLAIM 75%. DON'T GET TOUCHED.", cx, 64, SectoroidArt.White);

            if (Mathf.Repeat(time, 1f) < 0.65f) cv.TextCentered("PRESS ENTER TO START", cx, 78, SectoroidArt.Yellow);
            DrawModeChoice(cx, 89);

            bool showScores = leaderboard.Entries.Count > 0 && Mathf.Repeat(time, 14f) >= 7f;
            if (showScores)
            {
                SectoroidHud.Leaderboard(cv, leaderboard, 100, -1, time);
            }
            else
            {
                cv.TextCentered("ARROWS / WASD / PAD  MOVE ALONG THE EDGES", cx, 102, SectoroidArt.Grey);
                cv.TextCentered("HOLD ENTER (PAD A B R1)  FAST CUT  10 PTS", cx, 112, SectoroidArt.Cyan);
                cv.TextCentered("HOLD CTRL (PAD X Y R2)  SLOW CUT  20 PTS", cx, 122, SectoroidArt.Orange);
                cv.TextCentered("STOP MID-CUT AND THE FUSE BURNS", cx, 132, SectoroidArt.Red);
                cv.TextCentered("SPLIT THE WISPS FOR A BONUS", cx, 142, SectoroidArt.Yellow);
                cv.TextCentered("P PAUSE  M SOUND  C SCANLINES  F FULL", cx, 156, SectoroidArt.Dim);
            }
            cv.TextCentered("MINDATTIC 2026", cx, 200, SectoroidArt.Dim);
        }

        /// <summary>The look picker: the chosen one bracketed and lit, the other dim.</summary>
        void DrawModeChoice(int cx, int y)
        {
            bool lit = Mathf.Repeat(time * 2f, 1f) < 0.7f;
            cv.TextCentered(modernOn ? " CLASSIC " : "[CLASSIC]", cx - 34, y, modernOn ? SectoroidArt.Dim : SectoroidArt.White);
            cv.TextCentered(modernOn ? "[MODERN]" : " MODERN ", cx + 34, y, modernOn ? (lit ? SectoroidArt.Magenta : SectoroidArt.Cyan) : SectoroidArt.Dim);
            cv.Text("<", cx - 84, y, SectoroidArt.Grey);
            cv.Text(">", cx + 80, y, SectoroidArt.Grey);
        }

        void DrawInitials()
        {
            const int cx = SectoroidArt.W / 2;
            SectoroidHud.Panel(cv, 50, 104, SectoroidArt.Yellow);
            cv.TextCentered("NEW HIGH SCORE!", cx, 58, SectoroidArt.Yellow, 2);
            cv.TextCentered("SCORE " + board.Score + "   STAGE " + stage, cx, 80, SectoroidArt.White);
            cv.TextCentered("ENTER YOUR INITIALS", cx, 94, SectoroidArt.Grey);
            for (int i = 0; i < 3; i++)
            {
                int x = cx - 30 + i * 22;
                bool sel = i == initialPos;
                Color32 c = sel && Mathf.Repeat(time * 3f, 1f) < 0.6f ? SectoroidArt.Yellow : SectoroidArt.White;
                cv.Text(initials[i].ToString(), x, 106, c, 3);
                if (sel) cv.Rect(x, 129, 15, 2, SectoroidArt.Yellow);
            }
            cv.TextCentered("UP/DOWN OR TYPE  -  ENTER", cx, 138, SectoroidArt.Dim);
        }

        void DrawGameOver()
        {
            const int cx = SectoroidArt.W / 2;
            SectoroidHud.Panel(cv, 40, 140, SectoroidArt.Red);
            cv.TextCentered("GAME OVER", cx, 48, SectoroidArt.Red, 3);
            cv.TextCentered("SCORE " + board.Score + "   STAGE " + stage, cx, 76, SectoroidArt.White);
            SectoroidHud.Leaderboard(cv, leaderboard, 92, highlightRank, time);
            if (stateTime > 1f && Mathf.Repeat(stateTime, 1f) < 0.65f)
                cv.TextCentered("ENTER: TITLE    R: PLAY AGAIN", cx, 166, SectoroidArt.Yellow);
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || classicCv == null) return;
            float scale = Mathf.Min(Screen.width / (float)SectoroidArt.W, Screen.height / (float)SectoroidArt.H);
            if (scale >= 1f) scale = Mathf.Floor(scale * 4f) / 4f;
            float w = SectoroidArt.W * scale, h = SectoroidArt.H * scale;

            float shake = trauma * trauma;
            float ox = (Mathf.PerlinNoise(time * 32f, 0f) - 0.5f) * 2f * shake * 4f * scale;
            float oy = (Mathf.PerlinNoise(0f, time * 32f) - 0.5f) * 2f * shake * 4f * scale;
            var r = new Rect((Screen.width - w) / 2f + ox, (Screen.height - h) / 2f + oy, w, h);
            GUI.DrawTexture(r, cv.Tex, ScaleMode.StretchToFill, modernOn);
            if (crt && scale >= 2f && !modernOn) GUI.DrawTextureWithTexCoords(r, scanlines, new Rect(0f, 0f, 1f, SectoroidArt.H));
        }

        // ---- self-test screenshots (-shots <dir>) -----------------------------------------------

        void Shot(string name)
        {
            Directory.CreateDirectory(shotsDir);
            File.WriteAllBytes(Path.Combine(shotsDir, name + ".png"), cv.Tex.EncodeToPNG());
            Debug.Log("[Sectoroid] shot " + name + " state=" + state + " stage=" + stage + " score=" + board.Score +
                      " claimed=" + board.ClaimedPercentage.ToString("0.0") + "% lives=" + lives + " captures=" + captures);
        }

        /// <summary>
        /// Captures what actually reached the window (not the framebuffer texture) and logs how bright it is,
        /// so a build that renders nothing fails the self-test instead of passing it.
        /// </summary>
        IEnumerator ScreenShot(string name)
        {
            yield return new WaitForEndOfFrame();
            Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture();
            Color32[] px = tex.GetPixels32();
            double sum = 0;
            for (int i = 0; i < px.Length; i += 7) sum += px[i].r + px[i].g + px[i].b;
            double mean = sum / (px.Length / 7.0) / 3.0;
            Directory.CreateDirectory(shotsDir);
            File.WriteAllBytes(Path.Combine(shotsDir, name + ".png"), tex.EncodeToPNG());
            Destroy(tex);
            Debug.Log("[Sectoroid] screen " + name + " " + tex.width + "x" + tex.height + " mean brightness " + mean.ToString("0.0") +
                      (mean < 3.0 ? "  SCREEN IS BLACK" : "  ok"));
        }

        IEnumerator WaitFor(Func<bool> cond, float max)
        {
            float t0 = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - t0 < max) yield return null;
        }

        IEnumerator ShotScript()
        {
            float started = Time.realtimeSinceStartup;
            yield return new WaitForSecondsRealtime(3f);
            Shot("01-title");
            yield return ScreenShot("00-screen-title");

            StartGame();
            botPlays = true;
            keepAlive = true;
            yield return new WaitForSecondsRealtime(8f);
            Shot("02-play");
            yield return ScreenShot("00-screen-play");

            yield return WaitFor(() => board.IsDrawing && board.Trail.Count > 8, 15f);
            Shot("03-cutting");
            int before = captures;
            yield return WaitFor(() => captures > before, 15f);
            yield return new WaitForSecondsRealtime(0.12f);
            Shot("04-capture");

            // Make the bot stall mid-cut so the Fuse lights and burns down the line.
            yield return WaitFor(() => state == State.Playing && !board.IsDrawing, 10f);
            bot.StallAfter = 7;
            yield return WaitFor(() => board.IsFuseBurning && board.FuseIndex >= 2, 20f);
            Shot("05-fuse");
            yield return WaitFor(() => state == State.Dying, 10f);
            yield return new WaitForSecondsRealtime(0.15f);
            Shot("06-death");
            bot.StallAfter = 0;

            // Give the bot most of the field so its next cut clears the stage.
            yield return WaitFor(() => state == State.Playing && !board.IsDrawing && readyTimer <= 0f, 10f);
            board.DebugClaimAwayFromWisps(26f);
            yield return WaitFor(() => state == State.StageClear, 40f);
            yield return new WaitForSecondsRealtime(0.8f);
            Shot("07-stage-clear");

            yield return WaitFor(() => state == State.Playing && stage == 2, 10f);
            yield return new WaitForSecondsRealtime(5f);
            Shot("08-stage2-two-wisps");

            // A cut straight up the middle with a Wisp on each side: the split must pay per room.
            SetupStage(2, false);
            state = State.Playing;
            board.Wisps[0].Teleport(new Vector2(40f, 50f));
            board.Wisps[1].Teleport(new Vector2(120f, 50f));
            int scoreBefore = board.Score;
            for (int i = 0; i < 200 && (i == 0 || board.IsDrawing); i++) board.Step(0.03f, new Vector2Int(0, -1), true, false);
            int line = (SectoroidBoard.Rows - 2) * SectoroidBoard.PointsPerCellFast;
            int paid = board.Score - scoreBefore, due = line + 2 * SplitBonusPerRoom;
            Debug.Log("[Sectoroid] split rooms=" + board.WispRooms + " paid " + paid + " of " + due +
                      (board.WispRooms == 2 && paid == due ? "  ok" : "  SPLIT IS WRONG"));
            yield return new WaitForSecondsRealtime(0.4f);
            Shot("08b-split");

            SetupStage(3, false);
            state = State.Playing;
            yield return new WaitForSecondsRealtime(6f);
            yield return WaitFor(() => state == State.Playing, 5f);
            Shot("09-stage3-hunter");

            // Stand still on the edge: the Crawlers and the Hunter finish the run.
            botPlays = false;
            keepAlive = false;
            yield return WaitFor(() => state == State.Playing, 5f);
            lives = 1;
            yield return WaitFor(() => state == State.Dying, 45f);
            yield return new WaitForSecondsRealtime(0.2f);
            Shot("10-last-death");
            yield return WaitFor(() => state == State.Initials || state == State.GameOver, 5f);
            yield return new WaitForSecondsRealtime(0.8f);
            if (state == State.Initials)
            {
                Shot("11-initials");
                initials[0] = 'B'; initials[1] = 'O'; initials[2] = 'T';
                SubmitInitials();
                yield return new WaitForSecondsRealtime(1.2f);
            }
            Shot("12-gameover");

            // Modern: the title, then the bot cutting with the board tilting under bloom.
            SetMode(true, false);
            ToTitle();
            yield return new WaitForSecondsRealtime(2.5f);
            yield return ScreenShot("13-modern-title");
            StartGame();
            botPlays = true;
            keepAlive = true;
            yield return WaitFor(() => board.IsDrawing && board.Trail.Count > 10, 20f);
            yield return ScreenShot("14-modern-cut");
            int beforeModern = captures;
            yield return WaitFor(() => captures > beforeModern, 15f);
            yield return new WaitForSecondsRealtime(0.15f);
            yield return ScreenShot("15-modern-capture");
            yield return WaitFor(() => state == State.Playing && !board.IsDrawing, 10f);
            board.DebugClaimAwayFromWisps(26f);
            yield return WaitFor(() => state == State.StageClear, 40f);
            yield return new WaitForSecondsRealtime(0.6f);
            yield return ScreenShot("16-modern-stage-clear");
            Debug.Log("[Sectoroid] self-test done in " + (Time.realtimeSinceStartup - started).ToString("0.0") + "s");
            Application.Quit();
        }
    }
}
