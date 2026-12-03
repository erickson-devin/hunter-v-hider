---
name: open-pr
description: Commit the working tree on a feature branch, check Git LFS pointers, push, and open a pull request into main for this repo. Use when the user asks to commit, push, ship or open a PR. The gh CLI is not installed here, so PRs go through the GitHub MCP tools.
disable-model-invocation: true
---

# Commit, push, open a PR

Only do the steps the user asked for: "commit" means commit, not push.

1. **Branch.** If on `main`, create `feature/<slug>` or `fix/<slug>` first. Never commit to `main`.
2. **Look before staging.** `git status --short` and `git diff --stat`. `Tactical_Main.unity` is re-saved by auto-running setup scripts; include it only if this change needs it or the re-save is harmless and expected, and say which. Never stage `Screenshots/`, `Logs/`, `Library/`, or anything that looks like a secret.
3. **Verified?** If C# changed since the last `verify` run, run it. Say so in the PR body if something is unverified.
4. **Stage, then check LFS pointers:**
   ```bash
   git add <paths>
   bash .claude/scripts/check-lfs-pointers.sh
   ```
   A failure means a scene/prefab/asset would be committed as raw content or as a spliced pointer. Stop and fix it; don't commit around it.
5. **Commit** with a message that says what changed and why, in the style of `git log --oneline -10`. End it with the attribution trailer the session specifies.
6. **Push** (only when asked): `git push -u origin <branch>`. If a pull is needed and is blocked by "should have been a pointer", run `git checkout origin/main -- <file>` for the named files, then `git pull --ff-only`.
7. **PR** (only when asked): load the GitHub MCP tools with ToolSearch, check `list_pull_requests` for an existing PR on this branch, otherwise `create_pull_request` into `main`, not a draft. Body: what changed, how it was verified (solo round details), and a "Not verified" list of anything that needs real clients. End with the PR attribution line. Get owner/repo from `git remote get-url origin`.
8. Report the commit hash and the PR URL.
