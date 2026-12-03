---
name: playtest-solo
description: Run a full match round on a single host inside the open Unity Editor (lobby, prep, combat, match end, return to lobby) by driving Play mode through the Unity CLI, and check a specific behaviour along the way. Use to get Play-mode evidence for a gameplay change. It cannot prove client-side or multi-client behaviour.
---

# Solo playtest through the Editor bridge

Run `verify` first; don't playtest code that doesn't compile. One agent drives the Editor at a time. Use the Bash tool.

```bash
U="--project-path E:/HvH/hunter-v-hider"
ev() { unity command script eval $U -- --code "$1" --timeout 30000 2>&1 | tail -4; }
MM='var mm = HunterVsHider.Managers.MatchManager.Instance;'
```

## 1. Enter Play mode

```bash
unity command editor.playmode set_run_in_background $U     # keep ticking while unfocused
unity command editor.playmode start $U
unity status $U --until-ready                              # the bridge drops during the domain reload
ev 'UnityEngine.Application.isPlaying'                     # expect: true
```

Don't poll `script eval` while the Editor reloads; it answers "No Pipeline instance found". Wait with `status --until-ready`.

## 2. Host without Relay

```bash
ev 'Unity.Netcode.NetworkManager.Singleton.StartHost()'    # expect: true
ev "$MM return mm.IsSpawned + \" \" + mm.CurrentState + \" players=\" + mm.ConnectedPlayerCount;"
# expect: True WaitingForPlayers players=1
```

## 3. Start the match alone

The lobby guard needs 2 players. Lower the private field for this Play session only:

```bash
ev "$MM typeof(HunterVsHider.Managers.MatchManager).GetField(\"minPlayersToStart\", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(mm, 1); mm.StartMatch(); return mm.CurrentState.ToString();"
# expect: PrepPhase   (the lone host is always the Assassin; there are no Police)
```

## 4. Skip the 90 s prep timer

```bash
ev "$MM mm.prepPhaseEndServerTime.Value = mm.NetworkManager.ServerTime.Time + 3; return \"ok\";"
sleep 5
ev "$MM return mm.CurrentState.ToString();"                # expect: CombatPhase
```

## 5. Exercise the change

Read and poke state with `ev`. Useful handles:

- `mm.CurrentState`, `mm.PrepTimeRemaining`, `mm.matchWinner.Value`, `mm.matchEndReason.Value`
- Local player: `Unity.Netcode.NetworkManager.Singleton.LocalClient.PlayerObject` → `PlayerNetworkState` (`Role`), `HealthComponent`, `PlayerWeaponManager`
- End the round: `mm.EndMatch(HunterVsHider.Managers.MatchWinner.Police, HunterVsHider.Managers.MatchEndReason.Elimination)`, then `mm.ReturnToLobby()` and start a second round. Round two catches leaked subscriptions and stale statics.
- `roundStartPoliceCount` keeps a no-Police round from ending instantly, so the "all Police dead" path can't be reached solo.

To look at the screen (the main-menu canvas covers the game view):

```bash
ev 'var go = UnityEngine.GameObject.Find("Canvas_MainMenu"); if (go != null) go.SetActive(false); return "hidden";'
unity command capture game_view $U -- --source screen --output-path Screenshots/<name>.png --width 960 --height 540
```

Then open the PNG with the Read tool. `Screenshots/` is gitignored.

## 6. Check the console

```bash
unity command console get $U -- --tail 40 --level error
```

## 7. Always clean up

```bash
unity command editor.playmode stop $U
unity command editor.playmode set_run_in_background $U -- --enabled false
unity status $U --until-ready
git status --short            # anything the Editor re-saved?
```

## What this does not prove

A single host is server and client at once, so these pass solo even when broken for real players: RPC sender validation, anything gated on `IsOwner`/`IsServer`, NetworkVariable sync and late-join state, Police fog/vision as seen by another peer, disconnect handling, and the Police-eliminated win path. Report those as **not verified** and name them, so they go on the list for a ParrelSync session with the user.
