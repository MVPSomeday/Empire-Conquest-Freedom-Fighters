# Empire Conquest Freedom Fighters

A turn-based, Civ-style 4X strategy game for playing live with friends. War is the star: a separate tactical battle map, real supply lines, and alliances that form to stop a runaway leader and fall apart later.

**Status:** early development. Milestone 1 ("walk the map") is in progress. There are no cities, combat or networking yet.

See [DESIGN.md](DESIGN.md) for the full design: pillars, systems, milestones, and open questions.

## What works now

- Generated 3D hex maps from a seed, with Civ 6's terrain set: grassland, plains, desert, tundra, snow, coast, ocean, lakes, hills, mountains, forest, jungle, marsh, oasis, reefs, sea ice
- Four map types (Pangaea, Continents, Archipelago, Inland Sea) with balanced starting positions for 2-8 players
- A map balance report on screen, and a `MapLab` tool that measures balance across many seeds
- Fixed-angle camera with pan and zoom
- Fog of war, tracked per player
- Land and sea units with movement costs and standing "go to" orders that continue over several turns
- Two players in one window (hot-seat): `Tab` switches whose view you have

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
                          units, fog of war, and the command system. No graphics, no networking.
  tests/                  Unit tests for the rules library.
  tools/Hexfront.MapLab/  Console tool that generates many maps and reports balance.
  scripts/                The Godot 3D client (map view, units, camera, HUD, input).
  scenes/Main.tscn        The one scene; everything else is built in code.
```

The key design rule: **the server owns the rules.** Clients send commands (for example "move unit 14 to this hex"), the game state validates and applies them, and the result comes back as events. Today that all happens in one process. Later the same path runs over the network, so a dedicated server can host games.

`Hexfront` is the working codename used inside the code.
