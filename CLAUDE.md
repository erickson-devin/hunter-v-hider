# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Hunter v Hider: a top-down asymmetric multiplayer tactical game. Unity **6000.5.6f1**, Netcode for GameObjects (NGO) over Unity Relay. **Rendering is the Built-in pipeline**, by decision: the URP package has been removed, so use `Standard` / built-in shaders (`CGPROGRAM` + `UnityCG.cginc`). Nothing may include `Packages/com.unity.render-pipelines.*` or look up a `Universal Render Pipeline/*` shader. The main scene is `Assets/_Project/Scenes/Tactical_Main.unity`, which is the only scene in the build. Game code lives in `Assets/_Project/Scripts` (namespaces `HunterVsHider.*`). There are no asmdefs, so everything compiles into `Assembly-CSharp` / `Assembly-CSharp-Editor`.

## Game design

**Teams:**
- **Police:** the hunters. They breach into the map and search it with limited vision.
- **Assassin(s):** the hiders. They set up during the prep phase, then ambush.

**Player count:** up to 10 (5v5). The intended best experience is **3 Police vs 1 Assassin**. The host picks the number of Assassins in the lobby (default 1, at most half the players, never more than 5). Only the one-Assassin case has been played with real clients.

**Win conditions:** a team wins when every member of the other team has been eliminated. The Assassin side wins by killing all the Police, and the Police win by killing all the Assassins.

**Match flow:**
1. **Lobby:** the host creates a Relay session and others join with the code. The map seed and size are chosen here.
2. **Role assignment:** the server assigns roles.
3. **Prep phase:**
   - **Assassin:** gets a top-down god view of the whole map to scout it and pick a spawn point. They **set traps** and **build hiding places from the movable objects available to them**.
   - **Police:** wait in staging areas outside the map with their vision suppressed. They pick a loadout and choose a breach room to enter from.
   - The minimap is hidden during this phase.
4. **Combat phase:** players are teleported into position, the Police breach, and fog of war and the minimap turn on.
5. **Match end:** the win conditions above decide it.

**Vision is the core mechanic.** Each side has its own fog-of-war and stealth rules:
- **Police:** see through wall-occluded vision cones. The cone's angle and range depend on the equipped weapon. Explored areas stay dimmed, and enemies are only shown while they're in someone's live line of sight.
- **Assassin:** has a separate fog and sees all round at short range. Stealth rule: the Police only see an Assassin inside a vision cone, but an Assassin who **sprints or attacks is heard** and every Police player gets a ping at that spot. Walking is silent. Assassins always see each other.

**Assassin prep tools:**
- **Traps** (no damage): an *alarm tripwire* pings the Assassins when a Police player crosses it, and a *snare* roots one Police player for 2.5 s (they can still shoot). Police cannot see a trap until a snare has sprung. Limits are 3 tripwires and 2 snares per Assassin.
- **Cover:** crates spawn with the map. An Assassin drags them during prep; in combat they are fixed and block vision and bullets like walls.

**Loadouts:**
- **Police:** three slots (rifle, shotgun, pistol) with raycast firearms, ammo and reloads, plus sprint.
- **Assassin:** a melee slash and networked throwing knives.

**Current state:** a gray-box prototype with placeholder shaders and generated (not recorded) sound effects. Win conditions, match end, return-to-lobby, traps, movable cover, noise pings and combat effects are implemented (see Architecture).

## Working with the Editor (Unity CLI + Pipeline bridge)

The project has `com.unity.pipeline` installed, so a running Editor can be driven from the shell. If an Editor is open, prefer driving it over hand-editing `.unity`/`.prefab`/`.asset` YAML.

```powershell
unity status --project-path "E:\HvH\hunter-v-hider"            # look for state "ready"
unity recompile --project-path "E:\HvH\hunter-v-hider" --format json   # compile + list C# errors
unity command --project-path "E:\HvH\hunter-v-hider"           # list Editor commands
unity command script eval --project-path "E:\HvH\hunter-v-hider" '<C# expression>'
unity open "E:\HvH\hunter-v-hider"                             # launch the Editor
```

- After editing C#, run `unity recompile` to check that it compiles. Unity reports errors in stages, so fixing syntax errors can uncover semantic ones.
- If the project has compile errors when the Editor starts, it stops at the "Enter Safe Mode?" prompt and the bridge can't connect. `unity status` reports this. Read the errors from `Logs/Editor.log` (`grep "error CS"`), fix them, then reopen.
- **Build:** use the menu item `Tools/Hunter v Hider/Build Windows Standalone` (in `Assets/Editor/SetupTaskRelay.cs`). It builds StandaloneWindows64 to `Builds/HunterVsHider.exe`. From the shell: stop Play mode, then `script eval` with `EditorApplication.ExecuteMenuItem(...)` and a long `--timeout`; check the timestamp of `Builds/HunterVsHider_Data/Managed/Assembly-CSharp.dll` afterwards, because a build that did not run leaves the old "Build succeeded" line in the log.
- **A shader found with `Shader.Find` must live under a `Resources` folder** (`Assets/_Project/Resources/Shaders/`), or the build strips it and the lookup returns null without an error. The fog shaders were missing from builds for exactly this reason (Police saw a black screen). Move shaders with `AssetDatabase.MoveAsset` so the GUID is kept.
- **Launch switches for a build** (`Managers/LaunchArgs`, standalone only): `-hvh-name X`, `-hvh-host`, `-hvh-join CODE`, `-hvh-host-lan`, `-hvh-join-lan [address]`, `-hvh-ready`, `-hvh-profile name` (separate online identity when two copies run on one PC) and `-hvh-relay-transport udp|dtls`. A build started with these is a usable third player for tests: `Builds/HunterVsHider.exe -hvh-name Bot -hvh-join-lan 127.0.0.1 -hvh-ready -screen-fullscreen 0 -logFile <path>`. It cannot be driven with `script eval`; read its log.
- **Relay transport:** `RelayManager.connectionType` is `dtls`. On the development network the DTLS handshake never completes and the host drops after about a minute ("Failed to establish connection with the Relay server"); `udp` works. Host and clients must match. To give a clone its own online identity in a test, call `AuthenticationService.Instance.SignOut()` then `SwitchProfile("clone")` before joining.
- **Tests:** there are none. `com.unity.test-framework` is installed but has no test assemblies. Verification is done by the `Verify …` Editor menu items (see below) and by Play mode.
- **Multiplayer testing:** ParrelSync (`com.veriorpies.parrelsync`) runs clone Editors. `Assets/Editor/ParrelSyncSuppressor.cs` stops clones from saving assets or scenes. Never make changes from inside a clone.
  - A clone exists at `E:\HvH\hunter-v-hider_clone_0`. Open it with `unity open`, then drive it like the main Editor by passing its path as `--project-path`. For a two-client round without Relay: Play mode in both, `NetworkManager.Singleton.StartHost()` in the main Editor and `StartClient()` in the clone (localhost), the clone readies up (`PlayerNetworkState.Local.SetReadyServerRpc(true)`, or `StartMatch` refuses), then `StartMatch()` on the host. Going through the real path works too: `SessionManager.Instance.HostLan()` on the host and `JoinLan("")` on the clone. Clone screenshots land in the clone's own `Screenshots/`.
  - The clone shares `Assets/` through a junction, so a file changed or deleted in either Editor changes for both.

## Claude orchestration (`.claude/`)

Feature work is run by one orchestrating session that delegates to project subagents. The shape follows from one constraint: **there is one checkout and one Unity Editor.** Code-writing agents can run in parallel only on file lists that don't overlap. Anything that drives the Editor runs one at a time, and never while code is still being written. Don't use git worktrees for parallel work here (no `Library/`, the Editor can't open them, and LFS scenes/prefabs can't be merged).

**Subagents** (`.claude/agents/`):
- `gameplay-coder`: implements one lane of C# from a brief that names the files it owns. No shell, no Editor, no commits.
- `unity-verifier`: owns the Editor. Recompiles, reads the console, runs a solo round, and reports pass / fail / not verified. Never edits source.
- `netcode-reviewer`: read-only review of a diff for authority, RPC validation, lifecycle and determinism bugs that a single host hides.
- `scene-wrangler`: scene, prefab and asset changes through the Editor bridge or SetupTask scripts, never by editing YAML.

**Skills** (`.claude/skills/`):
- `/build-feature <what>`: the playbook. Scope → write the shared contract → parallel coder lanes → verify → netcode review → hand back with a "needs real clients" list.
- `/verify`: compile + console check. This is the stand-in for a test suite; run it after every C# change.
- `/playtest-solo`: the exact commands for a single-host round (direct `StartHost`, lobby-guard override, prep-timer skip, cleanup).
- `/open-pr`: commit, LFS pointer check, push, PR through the GitHub MCP tools (`gh` isn't installed). User-invoked only.

**Guards:** `.claude/settings.json` pre-approves the read-only Unity CLI and git commands, and a `PreToolUse` hook asks before any hand-edit of a `.unity` or `.prefab` file. `.claude/scripts/check-lfs-pointers.sh` fails on spliced or non-pointer LFS files; run it before every commit that stages a scene, prefab or `.asset`.

Small fixes don't need any of this: edit, `/verify`, done. Multi-client behaviour can't be proven by these agents. It needs a ParrelSync session, so every feature report ends with what is still unverified.

## Architecture

### Match flow (server-authoritative)
`Managers/MatchManager` (NetworkBehaviour singleton, `Instance` == `Singleton`) owns the game state as `NetworkVariable`s: `currentMatchState`, `selectedMapSize`, `mapGenerationSeed`. The states are `WaitingForPlayers → RoleAssignment → PrepPhase → CombatPhase → MatchEnd`. Only the server calls `SetMatchState`, which runs the entry logic for each state: a random pick of `EffectiveAssassinCount` Assassins (everyone else becomes Police), then teleports for the prep and combat phases. Clients ask for changes with `[Rpc(SendTo.Server)]` calls (`RequestStartCombatPhaseServerRpc`, `SelectBreachRoomServerRpc`, `ConfirmAssassinSpawnServerRpc`, `RequestGenerateNewMapServerRpc`). Most other systems gate their behaviour on `MatchManager.CurrentState` or listen to `OnMatchStateChanged`. Examples: the Assassin god-view camera during PrepPhase, the minimap hidden until CombatPhase, and vision suppression in the lobby and prep phases.

**MatchManager is a partial class.** The traps, cover and noise features live in `MatchManager.Traps.cs`, `MatchManager.Props.cs` and `MatchManager.Noise.cs`, so their NetworkLists and RPCs sit on the existing in-scene NetworkObject and need no scene or prefab change. `MatchManager.cs` declares `partial void` hooks for each (`…Awake`, `…NetworkSpawn`, `…NetworkDespawn`, `…ServerTick`, `…ServerStateEntered`) and calls them; add a feature the same way. A `NetworkList` is constructed in the `…Awake` hook. To send an RPC to one team, fill a list with `GetClientsWithRole` and pass `RpcTarget.Group(list, RpcTargetUse.Temp)` to an `[Rpc(SendTo.SpecifiedInParams)]` method. Every server-to-client RPC needs `InvokePermission = RpcInvokePermission.Server`: without it NGO lets any client send that RPC to the others.

**Assassin count and spawns:** `requestedAssassinCount` is the host's lobby setting (`UI/AssassinCountUI`, a runtime overlay). `ExecuteRoleAssignment` caps it with `MaxAssassinsFor(players)`. Each Assassin confirms their own spawn (`ConfirmAssassinSpawnServerRpc`, checked against walls and props); without one they get `GetDefaultAssassinSpawn`, spread sideways by their index. The server alone decides where an Assassin enters combat and sends it with `ServerTeleport`; the client does not guess. Prep ends early only when every Assassin has asked (`ServerMarkAssassinReady`, host included). Regenerating the map is Assassin-only and PrepPhase-only, and resets traps, cover moves and confirmed spawns.

**Win conditions:** `HealthComponent` raises the server-only static event `OnAnyPlayerEliminatedServer`. `MatchManager` listens to it and to `OnClientDisconnectCallback`, then runs `EvaluateWinCondition`:
- Every Assassin is eliminated (CombatPhase) or has disconnected (Prep/Combat) → Police win.
- All Police are eliminated or disconnect → Assassin wins.
- `roundStartPoliceCount` stops a solo test round (no Police) from ending instantly.

`EndMatch` sets the `matchWinner` / `matchEndReason` NetworkVariables and then enters `MatchEnd`. Players only take damage during `CombatPhase` (`HealthComponent.ApplyDamageServerSide` rejects it in every other state). `UI/MatchResultsUI` builds its own overlay canvas at runtime (`RuntimeInitializeOnLoadMethod`), shows the result, and gives the host a button that calls `MatchManager.ReturnToLobby()`. That method revives everyone (`HealthComponent.ServerRestoreFullHealth`), resets roles to `Unassigned`, teleports players to the lobby and returns to `WaitingForPlayers`.

**Death and spectating:**
- `HealthComponent.ApplyDeathState` freezes the body (kinematic Rigidbody) before disabling its collider, dims it, and disables movement and weapons. It is idempotent, because death arrives twice (the ClientRpc and the `IsAlive` change). `ApplyReviveState` restores the cached colours and makes the Rigidbody dynamic only for the owner.
- `Player/SpectatorController` is a local-only runtime singleton with its own overlay (`Canvas_Spectator`). While the local player is dead in `CombatPhase` it follows a living player of the same role (LMB next, RMB previous) and calls `PlayerVisibilityManager.SetLocalViewpoint`.
- `PlayerVisibilityManager.SetLocalViewpoint(teammate)` makes this client see through that teammate: the clone's `DynamicFOV` runs locally (`SetSpectatedLocally`), the local player's own is switched off (`SetLocalVisionOverridden`), and enemy visibility is computed from the teammate. `null` restores own vision. Nothing here is networked.
- A spectator never sees more than the teammate does. The minimap and `PlayerHUD` still follow the dead local player.
- While spectating, the minimap arrow, `GameHUD` (vitals and weapon name; ammunition is owner-local, so it is not shown) and the camera all follow the teammate, and camera look-ahead is off because the mouse buttons cycle targets.
- Tested with three players (host, clone, standalone build). Cycling between two living teammates needs four players and has not been run. A solo host is the Assassin, whose death ends the match, so spectating can't be reached solo.

**Lobby guard and prep timer:**
- `StartMatch` needs `minPlayersToStart` players (default 2). It checks this with `CanStartMatch(out reason)`, and `RelayLobbyUI` uses the same check to disable the host's Start button and show the reason.
- Entering `PrepPhase` sets `prepPhaseEndServerTime` to `ServerTime + prepPhaseDurationSeconds` (default 90). The server's `Update` starts combat when that time passes.
- The Assassin can end prep early. `RequestStartCombatPhaseServerRpc` rejects the request from anyone who isn't the Assassin.
- `UI/PrepTimerUI` is a runtime overlay that shows `PrepTimeRemaining` to everyone.
- **To test solo** (single host): in Play mode, set the private `minPlayersToStart` to 1 with reflection through `script eval`. To skip waiting, move `prepPhaseEndServerTime` to a few seconds from now.

Per-player networked state lives in `Player/PlayerNetworkState` (`currentRole`, `selectedWeaponID`, `isSprinting`), together with `HealthComponent` and `PlayerWeaponManager`. Player movement is client-authoritative through `ClientNetworkTransform`.

### Networking / sessions
`Managers/SessionManager` (runtime singleton `_SessionManager`) is the only code that starts or stops networking. `HostRelay`, `JoinRelay(code)`, `HostLan`, `JoinLan(address)` return `Task<bool>` and set `LastError` on failure; `Leave()` shuts down and resets local state (input blocks, spectator viewpoint, camera). `State` is `Offline` / `Connecting` / `Online`. `OnSessionEnded(message)` carries the reason when the session ended by itself (host left, connection lost) and `null` when the player left on purpose. Screens react to `State`, not to their own buttons, so a session started directly with `NetworkManager.StartHost()` in a test still works. `Managers/RelayManager` does the Unity Authentication sign-in and the Relay allocation underneath.

### UI layer
Every screen is built at runtime; none lives in the scene. The scene's old `Canvas_MainMenu`, `Canvas_AssassinPrep` and `AssassinPrepUI` objects are gone, along with the `MainMenuUI`, `AssassinPrepUI` and `PoliceBreachUI` classes. The scene's `RelayLobbyUI` canvas is retired but still there; `MainMenuScreen` hides it.
- `UI/UIKit`: the shared builders (canvas, panel, text, button, input field, slider, stepper, placement) and colours. Its `CreateCanvas` comment lists every overlay's sort order; add new overlays there.
- `UI/GameInput`: `SetBlocked("owner", bool)` / `Blocked`. A screen that takes the keyboard or mouse holds a block; movement, weapons, prep tools, spectating and the camera all check `GameInput.Blocked`. Never pause with `Time.timeScale`.
- `Player/PlayerProfile`: the saved display name and the one `Sanitize` rule, which the server applies again in `PlayerNetworkState.SubmitNameServerRpc`. Names never contain `<` or `>`, so they are safe inside TextMeshPro rich text. Use `PlayerNetworkState.DisplayName` / `GetDisplayName(clientId)` wherever a player is named.
- **Ready-up:** `PlayerNetworkState.isReady` (server-written, `SetReadyServerRpc`). `CanStartMatch` needs every non-host player ready, and `ReturnToLobby` clears it.
- **Late joiners** are let in and parked: a player who connects mid-round stays `Unassigned` in the lobby room (`GetParkingPosition`, `IsLocalPlayerParked`) and joins the next round. `SessionManager.ApproveConnection` spawns them there and turns away an eleventh player. Connection approval is switched on in code for host and client alike.
- **Screens** (all self-bootstrapping, in `UI/` unless noted): `MainMenuScreen` (name, Host/Join Online, Host/Join LAN, the session-ended modal), `LobbyScreen` (invite, player list, map size, Assassin count, seed, Ready/Start, parked banner), `PauseMenu` (Esc), `SettingsScreen` + `GameSettings` (PlayerPrefs `hvh.settings.*`, applied before scene load; never calls `Screen.SetResolution` in the Editor), `GameHUD`, `ChatUI`, `KillFeedUI`, `MatchResultsUI`, and `Managers/PoliceLoadoutUI` (now a read-only kit panel on Tab for both roles). `PlayerHUD` is an empty shell kept for the prefab.
- **Prep screen** (`UI/PrepScreen`, canvas sort order 110): the one prep overlay for both roles, bottom-left. Police get a breach-room button per room, each listing who has picked it; the Assassin gets spawn, trap, cover and seed status with NEW MAP and START COMBAT. The prep controllers (`AssassinPlacementController`, `TrapPlacementController`, `PropDragController`) draw no UI of their own; they expose state (`IsCandidateValid`, `CandidatePosition`, `PropDragController.StatusLine`) that this screen reads. There is no IMGUI left in the game.
- **Breach picks** (`MatchManager.Breach.cs`): every Police player is put in room 0 when prep starts, so what the screen highlights is what the server holds. `SelectBreachRoomServerRpc` (PrepPhase, Police only) moves a player; the server re-packs the slots in each room and sends the whole table to the Police alone with `BreachPicksClientRpc`. Read it through `BreachPicks` / `LocalBreachRoom` / `OnBreachPicksChanged`. An Assassin's client never receives it.
- **Chat** (`MatchManager.Chat.cs`): `SendChatServerRpc(FixedString128Bytes)`; the server rate-limits, sanitizes and picks the recipients. Lobby, role assignment and results go to everyone. In a round a message goes to the sender's team; a dead player's goes to dead teammates only; parked players talk among themselves.
- **Kill feed and scoreboard** (`MatchManager.Score.cs`): totals are kept on the server from `HealthComponent.OnAnyPlayerDamagedServer` (which carries the attacker) and sent to everyone at `MatchEnd`. The elimination notice names the killer only to the killer's team. That is a display rule; attack effects still tell every client who fired.
- **A new session always starts clean.** The in-scene MatchManager keeps its values after a session ends, so the server resets match state, winner, seed, Assassin count and the per-round dictionaries in `OnNetworkSpawn`. Do the same for any new state you add there.

### Procedural map
`Map/MapGenerator` (~2000 lines) builds a corridor-first arena with breach rooms deterministically from a seed. The server picks `mapGenerationSeed`, and **every peer generates the map locally** when the value changes, so generation must stay deterministic. Don't add unseeded randomness or iteration that depends on dictionary or hash ordering. Map size goes through `MapGenerator.ClampMapSize`. `GridManager` / `GridCellData` hold the occupancy grid, and `BreachRoom` marks Police entry points.

### Vision and fog of war (the most tangled area)
Several layers work together, and some of them came from different branches:
- `Vision/VisionController`: line-of-sight raycasts for each Police unit (`RayResults`, `ProximityResults`, `IsTargetInActiveVision`).
- `Player/FieldOfView`: builds the FOV mesh from the VisionController's ray results (`EnsureComponents`, `GenerateFOVMesh`, `CurrentMesh`).
- `Vision/FogOfWarManager`: stamps every FOV mesh into render textures with a CommandBuffer (`FoW_Stamp` / `FoW_Accumulate` shaders), keeps a persistent discovery buffer, sets the `_FogOfWarTex` / `_FoWArenaMin` / `_FoWArenaSize` shader globals, and drives a screen-darkness quad under the main camera. It also exposes `fovMaskRT` / `OnFoWTextureReady`, which `UI/MiniMapUI` consumes.
- `Vision/FogMemoryManager`: a separate memory/decay render-texture pipeline. When it is present, `FogOfWarManager.fovMaskRT` prefers its mask.
- `Vision/DynamicFOV`: networked per-weapon FOV profiles (angle and distance change with the equipped weapon).
- Shaders found by name are in `Assets/_Project/Resources/Shaders` (stamp, accumulate, mask, screen-space, minimap overlay, memory decay); the rest are in `Assets/_Project/Materials` (3-tier FoW, Assassin radius, flashlight).
- `Gameplay/TargetVisibility` shows or hides enemies based on `FogOfWarManager.IsPositionVisible`.
- **What's drawn on screen comes from the scene's `FogOfWarManager` GameObject** (Camera + `FoW_PostProcessFeature` + `DynamicFog`, from the networking branch). That object has no `FogOfWarManager` *component*. The `FogOfWarManager` class is created lazily at runtime as `_FogOfWarManager` and is used only for visibility queries and the minimap mask. Its legacy `FoW_ScreenDarkness` quad is off (`drawScreenDarknessOverlay = false`) because it blacked out the Assassin's prep god view. `Player.prefab` also carries a `FogOfWarManager` component. The singleton's `Awake` removes only that duplicate component, never its GameObject.

### Traps, cover and noise
- **Traps** (`MatchManager.Traps.cs`): `NetworkList<TrapState>`. `PlaceTrapServerRpc` / `RemoveTrapServerRpc` are PrepPhase-only and Assassin-only; the server checks position, spacing and the per-owner limits. In CombatPhase the server tests living Police against armed traps every 0.1 s: an alarm sends `TrapAlarmClientRpc` to the Assassins, a snare is marked sprung and `SnareSprungClientRpc` makes the victim's own client call `PlayerMovement.RootFor` (movement is client-authoritative). `Gameplay/TrapVisuals` draws the list for Assassins and only sprung snares for everyone else. `Player/TrapPlacementController` is the prep input (Q tripwire, E snare, X remove). The list is replicated to every client, so trap positions are hidden from Police by the renderer only.
- **Cover** (`Map/MapProps`, `MatchManager.Props.cs`): `MapGenerator.GenerateMap` calls `MapProps.Build`, which lays crates out from `seed ^ 0x5EED` with pure maths, so every peer gets the same props and a prop's index is its network id. Keep that layout free of physics queries and unseeded randomness. Props live in `GeneratedProps` beside `GeneratedEnvironment`, on the Obstacle layer. `MovePropServerRpc` validates a drop (PrepPhase, Assassin, inside the arena, no overlap, clear of spawns, and `MoveKeepsMapConnected`, a flood fill from the breach rooms that refuses a move that seals anything off) and stores it in `NetworkList<PropPose>`; every peer applies the list. It is cleared on role assignment and when the seed or map size changes. `Player/PropDragController` is the prep input (drag with LMB, R rotates, RMB cancels) and shows a ghost; the real prop only moves when the list changes.
- **Noise** (`MatchManager.Noise.cs`): the server pings the Police (`NoisePingClientRpc`) when an Assassin's attack is accepted (`ServerReportAttackNoise`, called from `PlayerWeaponManager`) and once a second while a living Assassin moves faster than 6.5 m/s as the server sees it (the owner-written `isSprinting` flag is not trusted).
- **`UI/PingOverlay.Show(worldPos, colour, label, seconds)`** is the shared local marker for all of these. It clamps to the screen edge when the spot is off screen. Whoever calls it decides who gets to know.

### Weapons
`Weapons/Weapon` is the base class. It handles ammo, reloading, audio, and three fire modes chosen by `WeaponData.weaponType`: Firearm raycast, Melee slash, and Throwable (currently also a hitscan). `Gun` is a thin legacy subclass that builds a `WeaponData` at runtime if none is assigned. `PlayerWeaponManager` owns both loadouts and builds their `WeaponData` in code (`SetupPoliceWeapons`: rifle, shotgun, pistol; `SetupAssassinWeapons`: slash knife, throwing knives), so that is where weapon stats are tuned today. Throwing knives are hitscan; the old projectile scripts and prefab were deleted.

**Damage is server-authoritative.** A client never decides damage:
- `Weapon` plays local feedback (sound, ammo counter, cosmetic rays) and calls `PlayerWeaponManager.RequestAttack`, which sends `RequestAttackServerRpc(slot, direction)`: intent only. Request after the local feedback, because on the host the RPC runs at once.
- The server checks the sender owns that player, the match is in `CombatPhase`, and the shooter is alive. Every attack starts at the shooter's centre as the server sees it; the client is never asked for an origin. It takes the stats from its own copy of the loadout (every peer builds the same one from the role in `PlayerNetworkState.OnRoleChanged`).
- It limits fire rate with one token bucket shared by all slots (so swapping weapons cannot multiply it) and tracks ammunition itself. Reloading is client-local, so a pause in all firing of about one reload time counts as a reload.
- It then runs the hit test (`ServerHitscan` / `ServerMeleeSlash`) and calls `HealthComponent.ApplyDamageServerSide`. There is no RPC that applies damage directly; don't add one.
- No lag compensation: hits are judged against where the server sees the target. Friendly fire is on.
- After the hit test the server sends `AttackEffectsClientRpc` (the weapon slot, where each ray or slash ended, and which ends were players). `Effects/CombatEffects.PlayAttack` draws the muzzle flash, tracers, slash arc, thrown knife and sparks from pooled sprites. It is cosmetic, and a client only draws an attacker's effects when it can see that attacker. The same RPC plays the attack's sound through `GameAudio.PlayAttack`, which does not depend on seeing the attacker.

### Character sprites
Players are drawn as flat top-down sprites, not the prefab's capsule.
- The art is generated: `python Tools/Art/generate_character_sprites.py` (Pillow) writes `police`, `assassin`, `unassigned`, `police_down` and `assassin_down` PNGs to `Assets/_Project/Resources/Sprites/Characters/`. Edit the script and rerun it; don't hand-edit the PNGs.
- `Assets/Editor/SpriteImportSettings.cs` sets the import settings (Sprite, 320 PPU, mipmaps) for anything under `Resources/Sprites/` on first import.
- `Player/PlayerSpriteVisual` is added at runtime by `PlayerNetworkState.OnNetworkSpawn`, so `Player.prefab` is untouched. It creates a `CharacterSprite` child, picks the sprite from role and `IsAlive`, and hides the capsule and (on death) the weapon meshes with `forceRenderingOff`. It never touches `Renderer.enabled`, which `PlayerVisibilityManager` owns. If the sprites are missing it keeps the capsule.
- `HealthComponent`'s death dimming skips `SpriteRenderer`s; the down pose is the death visual.
- **Weapons** are sprites too: `python Tools/Art/generate_weapon_sprites.py` writes `rifle`, `shotgun`, `pistol`, `knife` and `throwing_knife` to `Resources/Sprites/Weapons/` (each points image-up and fills its canvas). `PlayerSpriteVisual` draws the held one in a `WeaponSprite` child, chosen from role and `selectedWeaponID`, and force-hides the prefab's placeholder gun meshes. The coloured `Weapon_VisualBlock` cube in `PlayerNetworkState.UpdateWeaponVisual` is now only the fallback when that art is missing.

### Audio
Every sound goes through `Effects/GameAudio` (static, with a `_GameAudio` runner that owns a pool of 2D AudioSources).
- The clips are generated: `python Tools/Audio/generate_sfx.py` (standard library only, seeded) writes WAVs to `Assets/_Project/Resources/Audio/`. Edit the script and rerun it. `GameAudio` loads clips by file name, so a recording with the same name replaces a generated sound.
- `GameAudio.PlayAt` works out volume and pan from the listening player (the spectated teammate while dead; the camera for an Assassin scouting in prep). Unity's 3D rolloff is not used, because the AudioListener is on a camera high above the map.
- **Who hears what is decided on each client and nothing is networked:**
  - Attacks (gunfire, slash, thrown knife, impacts): everyone, quieter with distance. Gunfire keeps a minimum volume across the whole map.
  - Footsteps come from watching each player object move. You always hear your own and your team's. Assassins hear Police within about 14 m. Police hear an Assassin only above 6.5 m/s, the same threshold as the sprint noise ping.
  - Prep's last five seconds, the breach, and win or lose are not positional.
  - Tripwire alarm (Assassins only, it rides on `TrapAlarmClientRpc`) and the snare snap (everyone in range).
- `Weapon` plays the holder's own shot, reload and dry-fire at once (`PlayLocal`); other clients hear the shot from `AttackEffectsClientRpc`, which skips the fire sound for the owner. `GameAudio.AttackSfx` picks the fire sound from the weapon's name, because the shotgun currently fires one pellet.
- `GameAudio.PlayedCount` / `LastPlayed` exist so a test can check the rules from `script eval`.
- Master volume is `AudioListener.volume`, set by `GameSettings`.

### Effect, trap and cover art
`python Tools/Art/generate_gameplay_sprites.py` writes `Resources/Sprites/Effects/` (`muzzle_flash`, `tracer`, `slash_arc`, `hit_spark`, `wall_spark`, `ping_ring`), `Resources/Sprites/Traps/` (`alarm`, `snare`, `snare_sprung`) and `Resources/Tiles/crate_top`. Same rules as the other art scripts: edit the script and rerun it.

### Map tiles
The map is still gray-box geometry, dressed at runtime in tile textures.
- `python Tools/Art/generate_map_tiles.py` writes seamless 512 px tiles (`floor_concrete`, `floor_room`, `floor_staging`, `wall_top`, `wall_side`) to `Assets/_Project/Resources/Tiles/`. `SpriteImportSettings` imports that folder as repeating textures (not sprites).
- `Resources/Shaders/WorldTiled.shader` (`HunterVsHider/WorldTiled`) maps them in world space, so one material fits walls of any length. It lives in `Resources` so builds include it.
- `Map/MapTileVisuals` (static, Play mode only) swaps the flat-colour materials on scene geometry by material name (`Mat_TacticalWall`, `Mat_TacticalFloor`, `Mat_DarkGray`), gives generated walls the tiled material, and lays a plank quad per room in `GeneratedRoomFloors`. That container sits beside `GeneratedEnvironment`, not inside it, because `MiniMapUI` draws every child of `GeneratedEnvironment` as a wall. It is visual only: no colliders, nothing networked, no effect on generation.

### Editor tooling (`Assets/Editor`)
Most scene setup is done in code, not by hand. Each `SetupTask*.cs` script builds or repairs part of `Tactical_Main` (NGO foundation, Relay, match zones, fog of war, minimap, loadout UI, map generator, and so on), and most have a matching `Verify …` item. They're under `Tools/Hunter v Hider/…`, `Tools/Setup Tasks/…`, and `HunterVsHider/…`. When you change a system, check whether a SetupTask script configures it. Rerunning that script may overwrite changes you made to the scene by hand.

Some of these scripts still run **automatically on Editor load and save `Tactical_Main`**: `SetupTaskMiniMapUI` and `SetupTaskStagingPerimeters`, via `[InitializeOnLoad]` / `[InitializeOnLoadMethod]` + `delayCall`. After you open the Editor, check `git status` for scene changes you didn't make. The `main`-side `SetupFoWSystem`, `SetupScreenSpaceFoW` and `SetupTask25` were changed to menu-only, because they kept saving conflicting objects (`_FogOfWarManager`, the darkness quad, target dummies) into the scene. Don't make them run automatically again.

## Known pitfalls

- **Similar names, different jobs:** `Gameplay.TargetVisibility` shows or hides an enemy from the fog. `Player.PlayerVisibilityMarker` (once also called `TargetVisibility`) is a one-flag component on `Player.prefab` that `PlayerVisibilityManager` writes and `MiniMapUI` reads; it is not a stub. The duplicate `Vision.FieldOfView` facade is gone, so `FieldOfView` now means `Player.FieldOfView`, the mesh generator.
- **Before deleting a script that looks unused,** grep the Editor scripts as well as game code, and check the scene and prefabs for its GUID.
- **Git LFS:** scenes, prefabs and `*.asset` files are stored in LFS. The `eb016a8` merge spliced two LFS pointers into one file (two `oid` lines) for `Tactical_Main.unity`, `Player.prefab` and `TagManager.asset`. LFS can't restore a spliced pointer, so the working copy silently stays stale. To check, run `git lfs fsck --pointers`, or scan for blobs that contain more than one `oid sha256:` line.
- **Layer indices are fixed:** 6 Player, 7 Obstacle, 8 Enemy, 9 Ground, 10 Projectile, 11 VisionMask, 12 ObstacleHigh, 13 ObstacleLow. The scene, prefabs and physics matrix store these numbers.
- That merge (`eb016a8`) concatenated several files instead of resolving them. If you hit odd duplicated members or a half-finished method, check it with `git diff eb016a8^1 eb016a8 -- <file>` and `git diff eb016a8^2 eb016a8 -- <file>`.
- Input: `activeInputHandler` is set to *Both*. Gameplay scripts use the legacy `UnityEngine.Input` API even though `com.unity.inputsystem` is installed.
- Many singletons find or create themselves lazily (`FindAnyObjectByType`, or by creating a GameObject). They guard against shutdown with static flags (such as `FogOfWarManager.IsShuttingDown`) and reset those flags in `[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]` so they work with Enter Play Mode options. Keep this pattern when you add a new singleton.

## Repo notes

- `.agents/skills/` is a vendored, engine-agnostic collection of game-dev skill docs. It is reference material, not project code.
- Third-party assets: `Assets/DynamicFog`, `Assets/TextMesh Pro`.
