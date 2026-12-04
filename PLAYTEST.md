# Running an online playtest

How to get a group of friends into one match over the internet. The game uses Unity Relay, so nobody
needs to forward ports or share an IP address.

## Before the session (host, about 10 minutes)

1. **Build from the current code.** In the Unity Editor: `Tools > Hunter v Hider > Build Windows Standalone`.
   The game lands in `Builds/`. Everyone must run the same build, so rebuild and resend after any code change.
2. **Zip the `Builds` folder.** Leave out `hunter-v-hider_BurstDebugInformation_DoNotShip` (debug data, not needed).
   Keep `Play Online (UDP).bat` in the zip.
3. **Send the zip** to your friends (Discord, Google Drive, and so on). They need 64-bit Windows; nothing to install.
4. **Start a voice call.** There is no voice chat in the game. Police need to talk to each other, and the
   Assassin should mute or sit in a separate channel during the round.

## Starting the game

Everyone, host included, starts the game by double-clicking **`Play Online (UDP).bat`**, not the `.exe`.

Why: the build's default Relay transport (DTLS) dropped the host after about a minute on the development
network, and UDP worked. Host and players must use the same transport, so the simple rule is that everyone
uses the `.bat`. If you would rather test the default, everyone starts `HunterVsHider.exe` instead.

Windows may show "Windows protected your PC" because the game is unsigned: click **More info**, then **Run anyway**.
If Windows Firewall asks, allow access.

## Getting into a lobby

**Host**
1. Type a name on the main menu and click **Host Online**.
2. The lobby shows a join code. Click **Copy** and paste it into the voice call's text chat.

**Everyone else**
1. Type a name, click **Join Online**, enter the code, click **Join**.
2. In the lobby, click **Ready**. The host cannot start until every other player is ready.

**Host, once everyone is in**
- **Assassins:** 1 is the intended game (3 Police vs 1 Assassin is the best size). More than one Assassin has
  not been played with real players yet.
- **Map size** and **seed:** leave them, or click **Random** for a new layout.
- Click **Start Match**. Roles are assigned at random each round.

Up to 10 players fit. Anyone who joins while a round is running waits in the lobby room and plays the next one.

## Playing a round

**Prep phase (90 seconds)**
- *Assassin:* you see the whole map from above. Drag the floor marker to pick where you start, place traps
  (`Q` tripwire, `E` snare, `X` remove), drag crates with the left mouse button (`R` rotates, right click cancels).
  **New Map** rerolls the layout; **Start Combat** ends prep early.
- *Police:* pick a breach room in the bottom-left panel. You can see which rooms your teammates picked.

**Combat**
- Move with `WASD`, aim with the mouse, left click to attack, `Shift` to sprint.
- Police: `1` rifle, `2` shotgun, `3` pistol, `R` reload.
- Assassin: `1` knife slash, `2` throwing knives. Walking is silent. Sprinting or attacking pings your
  position to every Police player.
- `Tab` shows your kit and team, `Enter` opens chat (team only during a round), `Esc` opens the pause menu.
- When you die you watch a living teammate: left click for the next one, right click for the previous one.

The round ends when one side is wiped out. The host clicks **RETURN TO LOBBY** on the results screen to go again.

## If something goes wrong

| What you see | What to do |
| --- | --- |
| The join code is refused | Check for typos. Codes die with the session, so ask the host for the current one. |
| Everyone is dropped about a minute after hosting | Someone started the `.exe` instead of the `.bat` (or the other way round). Everyone must match. |
| "Connection lost" or the host quits | The session is over: the game does not move the host role to another player. The host starts a new one and shares the new code. |
| One player cannot connect at all | Have them try a phone hotspot. Some school and office networks block Relay traffic. |
| The host cannot press Start Match | A player has not clicked Ready, or fewer than two players are in the lobby. |
| A bug | Ask the player for their log: `%USERPROFILE%\AppData\LocalLow\DefaultCompany\hunter-v-hider\Player.log`. Do not post logs in public; they contain session details. |

## Worth watching for

These have only been tested on one PC (two Editors plus a build), never with real players on separate networks:

- Whether hits feel fair. Damage is judged on the host with no lag compensation, so players with high ping
  will need to lead their shots. The host has an advantage.
- More than one Assassin, and cycling between two living teammates as a spectator (needs four or more players).
- Teammates' breach-room picks showing up for each other (needs two or more Police).
- Sound: whether footsteps, gunfire distance and the sprint ping give away the right amount.
- A full ten-player session.

Write down what happened, the seed shown on the prep screen, and who was host.
