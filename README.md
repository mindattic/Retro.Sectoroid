# Sectoroid

<!-- mindattic:showcase -->
[![Retro.Sectoroid tour](https://mindattic.com/projects/retro-sectoroid/shots/retro-sectoroid-shot-00.jpg)](https://mindattic.com/projects/retro-sectoroid/)
<!-- /mindattic:showcase -->

An original territory-carving arcade game made in Unity 7. You move a cursor along the claimed
edges of the field and cut lines across open space. Closing a line claims every pocket that has
no Wisp in it. Claim 75% of the field to clear the stage.

All art and sound are made in code at start-up, with no imported assets: a 320x216 pixel
framebuffer, a 5x7 bitmap font, square waves and LFSR noise.

There are two looks, picked on the title screen with Left/Right (or Tab, or pad X). The choice
is remembered, and the attract demo behind the title switches at once:

- **Classic**: the pixel framebuffer, with optional CRT scanlines.
- **Modern**: the same game on a 3D board under URP bloom. Claimed edges glow, the cut is a
  humming laser, and the Wisps, Crawlers and cursor are lines of light. The board tilts like a
  marble labyrinth: barely near the middle, up to 15 degrees with the cursor on an edge, with a
  roll in the corners. The HUD and panels stay pixel text on top. Scanlines are Classic only.

Both looks play exactly the same; Modern only changes the drawing.

## Play

| Key | Action |
| --- | --- |
| Arrows / WASD (pad left stick or d-pad) | Move along the edges, or steer a cut |
| Hold Enter, Space or Z (pad A, B or R1) | Fast cut: 48 cells/s, 10 points a cell |
| Hold Ctrl, Shift or X (pad X, Y or R2) | Slow cut: 22 cells/s, 20 points a cell |
| Left / Right on the title (stick, d-pad, Tab, pad X) | Choose Classic or Modern |
| Enter (pad A or Start) | Start / confirm; stick or d-pad also steps the initials |
| P / Esc (pad Start) | Pause (Q or pad Back from the pause screen returns to the title) |
| M | Sound on/off |
| C | CRT scanlines on/off (Classic) |
| F | Fullscreen |

- **Cutting.** Hold a cut key and push into open space. While you cut you only move with the key
  held, and you can't cross your own line. Reach any claimed cell to close the cut.
- **Claiming.** Every pocket left without a Wisp is claimed, along with your line. A slow cut
  turns fast if you press the fast key, and the whole claim scores at the speed the cut ended in.
- **Wisp.** A bouncing, colour-cycling ribbon that roams open space. If it touches your unfinished
  line, or you while you cut, you lose a life. From stage 2 there are two. A cut that separates
  them into different rooms pays 2,500 points per room.
- **Crawlers.** These patrol the claimed edges, and contact costs a life. They get faster every
  stage, and there are more of them from stage 3.
- **Hunter Crawler** (magenta, from stage 3; two from stage 6). It chases you along the edges,
  and when you cut it follows your line from where it began.
- **Fuse.** Stop moving mid-cut for 0.45 s and a spark burns along your line towards you at
  34 cells/s. It waits while you move again. If it reaches you, you lose a life.
- **Stage clear.** Reach 75% to clear the stage. Every whole percent over 75 is worth
  1,000 points.
- You start with 3 lives. A death mid-cut erases the line and puts you back where the cut began.
- The top five scores, with initials and the stage reached, are saved to
  `%USERPROFILE%\AppData\LocalLow\MindAttic\Sectoroid\sectoroid_highscores.json`.

## Build

```powershell
.\run.ps1             # the MindAttic menu: 1 Release (build and deploy to R:\Apps\Retro.Sectoroid), 2 Run, 3 Quit
.\run.ps1 -Redeploy -RunRelease   # build, deploy and play
./build.ps1            # a quick local build -> Build/Windows/Sectoroid.exe
```

`run.bat` opens the same menu on a double-click.

`Build/Windows/Sectoroid.exe -shots <dir>` runs a scripted self-play and saves screenshots of the
title, play, a cut, a capture, the Fuse, a death, a stage clear, stage 2's two Wisps, a split, stage 3's
Hunter, the last death, initials entry and game over, then Modern's title, a cut, a capture and a
stage clear. Then it quits. The self-test keeps its
scores in `sectoroid_highscores_selftest.json`, so the real table is never touched.

## Layout

- `Assets/Scripts/SectoroidBoard.cs`: the field, the cursor, cutting, the flood-fill claim, the
  Fuse and the score.
- `Assets/Scripts/SectoroidRibbon.cs`: the Wisp (two bouncing ends and a fan of echoes).
- `Assets/Scripts/SectoroidCrawler.cs`: edge-following Crawlers and Hunters (a breadth-first chase,
  then pursuit along the cut).
- `Assets/Scripts/SectoroidGameManager.cs`: the states (title with attract demo, play, death,
  stage clear, pause, initials, game over), lives, stages, input, screen shake, hit-stop and the
  self-test.
- `Assets/Scripts/SectoroidArt.cs`, `SectoroidHud.cs`, `PixelCanvas.cs`: the framebuffer, the
  cached claimed layer with its plasma fill, sprites, particles, the HUD and panels.
- `Assets/Scripts/SectoroidModern.cs`: the Modern look: the 3D board and its HDR field texture,
  laser lines, the bloom volume and the labyrinth tilt. It only reads the board.
- `Assets/Resources/SectoroidGlow.shader`, `SectoroidGlowAdditive.shader`: the two unlit HDR shaders
  Modern draws with (kept in `Resources` so the build includes them).
- `Assets/Scripts/SectoroidSynthAudio.cs`: the synthesized one-shots, the cutting buzz and the
  Fuse crackle.
- `Assets/Scripts/SectoroidLeaderboard.cs`: the top five, saved as JSON.
- `Assets/Scripts/SectoroidBot.cs`: the attract-mode and self-test player.
- `Assets/Editor/BuildScript.cs`: the batch build entry point. It also creates the scene if it is
  missing, and gives the URP renderer its post-process data (without it URP turns post-processing,
  and so Modern's bloom, off).
- `docs/DESIGN.md`: the design notes and the draft code the game was built from.
