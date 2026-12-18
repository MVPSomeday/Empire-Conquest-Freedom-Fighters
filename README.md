# Empire Conquest Freedom Fighters

A turn-based, Civ-style 4X strategy game for playing live with friends. War is the star: a separate tactical battle map, real supply lines, and alliances that form to stop a runaway leader and fall apart later.

**Status:** early development. Milestone 1 ("walk the map") is in progress. There are no cities or combat yet. Online play works for exploring: several people can connect to one server and move their units.

See [DESIGN.md](DESIGN.md) for the full design: pillars, systems, milestones, and open questions.

## What works now

- Generated 3D hex maps from a seed, with Civ 6's terrain set: grassland, plains, desert, tundra, snow, coast, ocean, lakes, hills, mountains, forest, jungle, marsh, oasis, reefs, sea ice
- Four map types (Pangaea, Continents, Archipelago, Inland Sea) with balanced starting positions for 2-8 players
- A map balance report on screen, and a `MapLab` tool that measures balance across many seeds
- Fixed-angle camera with pan and zoom
- Fog of war, tracked per player
- Land and sea units with movement costs and standing "go to" orders that continue over several turns
- Two ways to play: offline in one window (hot-seat; `Tab` switches whose view you have), or online with a server and up to 8 players
- Online games are server-authoritative: the server checks every command, and players who drop out can rejoin their seat and catch up

## Requirements

- [Godot 4.8 **.NET (Mono)** edition](https://godotengine.org/download/windows/). The standard edition won't run C# projects.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

On Windows with winget:

```powershell
winget install --id GodotEngine.GodotEngine.Mono
winget install --id Microsoft.DotNet.SDK.10
```

## Run it

1. Open the `game` folder as a project in Godot (Project Manager > Import > pick `game/project.godot`).
2. Press F5 to run.

Controls: left-click selects a unit, right-click moves it, WASD or middle-drag pans, the wheel zooms, `Tab` switches player, `Enter` ends the turn.

Map controls: `R` new random map, `M` next map type (same seed), `P` change player count (2/4/6/8), `F` reveal the whole map (zoom out with the wheel to see all of it).

## Play online

**Easiest:** one person clicks "Host an online game" in the main menu. The game starts a server in the background and connects to it. Everyone else clicks "Join a game" and types the host's address. Each person gets the next free seat (Red, Blue, and so on). If you close the game and reopen it, you get your seat back.

**Dedicated server** (a friend's always-on machine, no window needed):

```powershell
Godot_v4.8-stable_mono_win64_console.exe --headless --path game -- --server --port=7777 --type=continents --players=4 --seed=7
```

Then players join with that machine's address, e.g. `192.168.1.20` on the same network.

**Playing over the internet:** the server needs UDP port 7777 reachable. Either forward that port on the host's router to the host's computer, or use a VPN tool such as Tailscale or ZeroTier, which avoids router setup. Dedicated hosting and a proper server browser come later.

**Command-line shortcuts** (after the `--`): `--connect=host:port` joins straight away, `--offline` skips the menu, `--continue` resumes the offline autosave, `--load=file` makes a server resume a save, `--type=`, `--players=`, `--seed=` pick the map.

## Saving and loading

Saving is deliberately infrequent so it never slows the game: an autosave happens when a turn completes (and once when you close an offline game), and `F5` saves on demand. A crash loses at most the turn in progress.

- **Offline:** "Continue offline game" on the main menu picks up the autosave. `F5` saves to a separate quick-save slot (once a minute at most) and `F9` loads it.
- **Online:** the server writes one save file for the whole game (clients save nothing; they replay the server's log when they join). Any seated player can press `F5` to force a save (limited to one per minute for the whole game; the turn-end autosave isn't affected). The file also records which player owns which seat, so after a restart each player gets their own seat back. On the main menu, "Host your last online game again" resumes the most recent one, and players get their old seats back when they rejoin. For a dedicated server, pass `--load=<path to a .hexsave file>`; it keeps saving into that same file.

Saves are small text files in Godot's user folder: `%APPDATA%\Godot\app_userdata\Hexfront\saves`. A save is just the game's setup plus every command played, and loading replays them. That means a save only loads on the version of the rules it was made with. If a later change to the rules breaks an old save, loading says so instead of loading something wrong.

## Run the tests

The game rules live in a plain C# library with no Godot dependency, so they have ordinary unit tests:

```powershell
cd game
dotnet test tests/Hexfront.Core.Tests/Hexfront.Core.Tests.csproj
```

## Check map balance

`MapLab` generates many maps and prints terrain mix and fairness numbers per map type and player count. Use it after changing anything in the map generator:

```powershell
cd game
dotnet run --project tools/Hexfront.MapLab -- 40
dotnet run --project tools/Hexfront.MapLab -- show Continents 42 4
```

The first command prints a summary table (40 seeds per row). The second draws one map as text.

## How the code is laid out

```
game/
  core/Hexfront.Core/     Game rules: hex math, map generation and balance analysis, pathfinding,
                          units, fog of war, the command system, and the multiplayer game host and
                          command log. No graphics and no sockets, so it is easy to test.
  tests/                  Unit tests for the rules library.
  tools/Hexfront.MapLab/  Console tool that generates many maps and reports balance.
  scripts/                The Godot 3D client (map view, units, camera, HUD, input, main menu)
                          and NetSession, the network layer that runs as server or client.
  scenes/Main.tscn        The one scene; everything else is built in code.
```

The key design rule: **the server owns the rules.** Clients send commands (for example "move unit 14 to this hex"), the game state validates and applies them, and the result comes back as events. Offline, that all happens in one process. Online, the server runs it and keeps a log of every accepted command. Clients rebuild the same game from the setup (map type, seed, player count) and replay the log, so everyone ends up in exactly the same state. The server also sends a checksum with each command, and a client that ever drifts out of sync says so on screen. Because the log is the whole game, joining late or rejoining is just "replay the log", and saved games and replays will work the same way.

`Hexfront` is the working codename used inside the code.
