---
codex: 1
project: Retro.Sectoroid
code: RS
layer: stories
status: living
updated: 2026-12-16
---
<!-- GENERATED from MindAttic.Tickets/data/Tickets.db by `tickets db render`. Do not edit: this file is rewritten from the database; change stories and tickets with the tickets CLI. -->

# Retro.Sectoroid — User Stories
> ✅ done (shipped & tested) · 🟡 partial · ⬜ planned. Every ✅ cites the test.

## Priority backlog
_Nothing recorded yet._

## Tickets
> Permanent log of every change and fix — this repo's ticket system. Rows are append-only: never
> delete or reword one; only move its Status (open → closed / wont-do) and fill in Ref. Status is
> a word, not a glyph, so tickets don't count toward the story index. Keep this section last.

| ID | Date | Type | Status | Summary | Ref |
|---|---|---|---|---|---|
| RS-T1 | 2026-12-16 | docs | closed | Start the permanent ticket log in the ticket database | — |
| RS-T2 | 2026-12-16 | fix | closed | Sectoroid: one-shot sounds share one AudioSource, so a later sound resets the pitch of the slow-capture sound mid-play; play them from a small pool of sources | bughunt |
| RS-T3 | 2026-12-16 | chore | wont-do | Where a non-epic ticket filed without a parent is seated and flagged, so none enters the plan unseated; move its children to where they really belong | children done |
| RS-T4 | 2026-12-16 | chore | wont-do | Where a non-epic ticket filed without a parent is seated and flagged, so none enters the plan unseated; move its children to where they really belong | children done |
| RS-T5 | 2026-12-16 | fix | closed | Sectoroid: a Wisp on the line no longer gets its pocket claimed, initials typing no longer fires M/C/F hotkeys, and Enter starts a game during the demo's death and stage-clear | bughunt |
| RS-T6 | 2026-12-16 | feature | wont-do | Intake works as one: wire its stories together and prove the feature's acceptance end to end | its parts moved to RS-T8; Intake is a holding area, not a feature |
| RS-T7 | 2026-12-17 | feature | open | Sectoroid's game itself: rules, enemies, states, art and sound, and fixes to them | — |
| RS-T8 | 2026-12-17 | fix | closed | Gameplay and sound bugs found by the 2026-12-16 bughunt of Retro.Sectoroid | 6d607cb a78a74e |
| RS-T9 | 2026-12-17 | docs | closed | Make Retro.Sectoroid public and publish its GitHub Pages brochure (HOUSE-LAW-14) with self-test screenshots | https://mindattic.github.io/Retro.Sectoroid/ |
| RS-T10 | 2026-12-17 | feature | open | Sectoroid gameplay works as one: wire its features together and prove the epic's acceptance end to end | — |
| RS-T11 | 2026-12-17 | feature | closed | Sectoroid: a Modern visual mode chosen on the title screen - 3D board under URP bloom, laser lines, and a labyrinth-style tilt that grows as the cursor nears an edge; Classic stays the pixel version | self-test -shots 13-16 modern screens |
| RS-T12 | 2026-12-17 | feature | closed | App icon in assets (icon.ico, icon.png, icon-1024.png), drawn by MindAttic.Agency shared/make-app-icon.ps1; part of MAT-T703 | e84a0a2 |
| RS-T13 | 2026-12-17 | chore | open | Where a non-epic ticket filed without a parent is seated and flagged, so none enters the plan unseated; move its children to where they really belong | — |
| RS-T14 | 2026-12-17 | chore | closed | Where a non-epic ticket filed without a parent is seated and flagged, so none enters the plan unseated; move its children to where they really belong | children done |
| RS-T15 | 2026-12-17 | feature | closed | Player icon set to Assets/icon-1024.png (Player Settings > Icon, every Standalone size), so the built game stops showing Unity's default icon; part of MAT-T703 | 59a4e73 |
| RS-T16 | 2026-12-17 | chore | closed | Where a non-epic ticket filed without a parent is seated and flagged, so none enters the plan unseated; move its children to where they really belong | children done |
| RS-T17 | 2026-12-17 | feature | open | Intake works as one: wire its features together and prove the epic's acceptance end to end | — |
| RS-T18 | 2026-12-18 | feature | closed | Owner: Enter is the press/draw button; controller support - move with left stick or d-pad, draw with Y/X/B/A/R1/R2 | 65b8709 |
| RS-T19 | 2026-12-18 | chore | closed | Where a non-epic ticket filed without a parent is seated and flagged, so none enters the plan unseated; move its children to where they really belong | children done |
| RS-T20 | 2026-12-18 | feature | closed | Tour flag (--tour): a self-playing filmable showcase driven by the game's own bot through the player input path, looping modes and levels, high scores kept out of the real table, any key quits; run.ps1 Tour override; sounds for every player-facing event that lacked one | b907d7b |
| RS-T21 | 2026-12-18 | chore | closed | Where a non-epic ticket filed without a parent is seated and flagged, so none enters the plan unseated; move its children to where they really belong | children done |
| RS-T22 | 2026-12-20 | chore | closed | Ignore .agent/agent-session.json* (portable quicksave state) like the other workspace repos, so it never shows as untracked | d433a70 |
