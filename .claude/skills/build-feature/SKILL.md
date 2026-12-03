---
name: build-feature
description: The orchestration playbook for building a gameplay feature in Hunter v Hider with subagents - scope it, split the code into non-overlapping lanes, implement, verify in the Editor, review for netcode bugs, and leave a commit-ready branch. Use when asked to build, add or implement a feature or system (traps, movable hiding objects, stealth rules, HUD, spectator, etc.), not for one-file fixes.
---

# Build a feature

You are the orchestrator. You hold the plan and the integration; subagents hold the detail. The arguments, if any, name the feature: $ARGUMENTS

## The one constraint that shapes everything

There is **one checkout and one Unity Editor**. So:

- Code-writing agents (`gameplay-coder`) can run in parallel, but only on file lists that don't overlap.
- Anything that drives the Editor (`unity-verifier`, `scene-wrangler`, or you) runs **one at a time**, and never while coders are still writing: a recompile of half-written code fails for reasons that aren't anyone's bug.
- Don't use git worktrees for parallel features. A worktree has no `Library/` (a cold import takes many minutes), the Editor can only have this checkout open, and scenes and prefabs are LFS binaries that can't be merged. Parallelism here comes from splitting files, not branches.

## 1. Scope (you, inline)

- Branch off `main` first if you're on it: `feature/<slug>`.
- Read the code the feature touches. CLAUDE.md says several designed systems are only partly built; find out what really exists before planning around it. Use an `Explore` agent if that means sweeping more than a handful of files.
- Decide the server-authoritative shape before any code: which state is networked, who may change it, which RPCs exist and what each validates, how it resets on `ReturnToLobby`, and what a late joiner or a disconnect does to it.
- Keep to the current focus: exactly one Assassin versus many Police.
- If the design has a real fork the user would care about (how a mechanic feels, not how it's coded), ask once, up front. Otherwise pick and say what you picked.

## 2. Split into lanes

Small feature (one or two files): write it yourself and skip to step 4. Delegating costs more than it saves.

Otherwise carve it so that each lane owns whole files:

- Start with the **contract**: the shared types, NetworkVariables, events and RPC signatures the lanes meet at. Write that yourself (or as lane 0, alone, first) so parallel lanes code against something real instead of guessing each other's names.
- Typical lanes: server logic (`Managers/`, `Gameplay/`), per-player behaviour (`Player/`, `Weapons/`), presentation (`UI/`, runtime-bootstrapped overlays), Editor tooling (`Assets/Editor/`).
- `MatchManager.cs`, `MapGenerator.cs` and `FogOfWarManager.cs` are large and central. Give each to at most one lane, or keep it for yourself.
- Prefer designs that need no scene edits (runtime-bootstrapped objects, prefab-free spawning). When wiring is unavoidable it's a `scene-wrangler` job after the code compiles.

## 3. Implement

Launch the `gameplay-coder` lanes in one message so they run together. Each brief is the only context that agent has, so it must carry:

- the goal in a sentence and how this lane fits the feature;
- **the exact files it owns**, and the contract it codes against (paste the signatures);
- the design decisions already made, especially authority and validation;
- what done looks like.

When they return, read their reports' "needed outside my lane" items and resolve them yourself. Read the diff. You are responsible for it.

## 4. Verify (serial, Editor)

1. Launch `unity-verifier` with: what changed, and the specific behaviours to prove in a solo round (from the coders' reports and your own doubts), including a second round after `ReturnToLobby` when state or subscriptions were added.
2. Compile failures and failed checks come back to you. Fix small ones yourself; send a lane back to its coder (SendMessage, same agent) only when the fix is substantial. Re-verify. Never run the verifier and a coder at once.
3. If scene or prefab wiring is needed, run `scene-wrangler` now, then verify again.

## 5. Review (parallel with nothing else touching files)

When the change touches NetworkBehaviours, RPCs, match flow, damage, weapons or `Map/`, launch `netcode-reviewer` with the diff range only (`main...HEAD` plus uncommitted). Don't tell it what you think of the code. Fix what it confirms; for "plausible" findings, fix the cheap ones and list the rest as needing a multi-client test. Re-run `verify` after fixes.

## 6. Hand back

- Update CLAUDE.md when the architecture changed (new system, new state, new pitfall). Keep "Current state" honest.
- Don't commit or push unless asked. When asked, follow `open-pr`.
- Report to the user: what was built, what the solo round proved, and, separately and plainly, **what only a ParrelSync/Relay session can prove**. That list is the user's playtest checklist; it's the main thing this pipeline can't do for them.
