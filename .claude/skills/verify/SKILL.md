---
name: verify
description: Check that the Unity project compiles and the Editor console is clean after C# changes, using the Unity CLI bridge. Use after any edit under Assets/ and before committing. This is the project's stand-in for a test suite.
---

# Verify: compile + console

There are no test assemblies in this project. "Verified" means: it compiles, the console has no new errors, and (for behaviour changes) a Play-mode check from the `playtest-solo` skill passed.

Every command takes the same trailing flags. In Bash:

```bash
U="--project-path E:/HvH/hunter-v-hider"
```

## Steps

1. **Editor reachable?**
   ```bash
   unity status $U
   ```
   You need state `ready`. If it reports the Safe Mode prompt, the bridge can't connect: read compile errors with `grep "error CS" Logs/Editor.log | sort -u`, fix, and ask the user to reopen (or `unity open "E:\HvH\hunter-v-hider"`). If no Editor is open, say so; don't start one inside a subagent.

2. **Compile.**
   ```bash
   unity recompile $U --format json
   ```
   Unity reports errors in stages: fixing syntax errors can uncover semantic ones. Re-run until it reports zero, not until the first batch is gone.

3. **Console.**
   ```bash
   unity command console get $U -- --tail 40 --level error
   unity command console get $U -- --tail 40 --level warn
   ```
   Judge only what your change could have caused. Known background noise: MapGenerator flood-fill warnings, TMP missing-glyph warnings.

4. **What did the Editor touch?**
   ```bash
   git status --short
   ```
   Three setup scripts re-save `Assets/_Project/Scenes/Tactical_Main.unity` on Editor load. If the scene shows as modified and you didn't mean to change it, look at why before committing it.

## CLI gotchas

- Pass eval code as `unity command script eval $U -- --code '<C#>' --timeout 20000`. The positional form misparses.
- Prefer the Bash tool for anything multi-step; PowerShell 5.1 has no `&&` and mangles `"$x: …"`.
- Screenshots: `unity command capture game_view $U -- --source screen --output-path Screenshots/<name>.png --width 960 --height 540`. The flag is `--output-path`; `--source camera` returns black. `Screenshots/` is gitignored.
- `Logs/Editor.log` can contain access tokens. Never paste token-like strings anywhere.
- Only one agent drives the Editor at a time. Never work in a ParrelSync clone.

## Report

State plainly: compile pass/fail with any `file:line CSxxxx` errors, new console errors or "clean", and files the Editor modified. If a step couldn't run, say "not verified", not "passed".
