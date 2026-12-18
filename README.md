# Empire Conquest Freedom Fighters

A turn-based, Civ-style 4X strategy game for playing live with friends. War is the star: a separate tactical battle map, real supply lines, and alliances that form to stop a runaway leader and fall apart later.

**Status:** early development. Milestone 1 ("walk the map") is in progress. There are no cities, combat or networking yet.

See [DESIGN.md](DESIGN.md) for the full design: pillars, systems, milestones, and open questions.

## What works now

- A generated 3D hex map (terrain, elevation, forests, mountains) from a seed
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

Controls: left-click selects a unit, right-click moves it, WASD or middle-drag pans, the wheel zooms, `Tab` switches player, `Enter` ends the turn, `R` makes a new map.

## Run the tests

The game rules live in a plain C# library with no Godot dependency, so they have ordinary unit tests:

```powershell
cd game
dotnet test tests/Hexfront.Core.Tests/Hexfront.Core.Tests.csproj
```

## How the code is laid out

```
game/
  core/Hexfront.Core/     Game rules: hex math, map generation, pathfinding, units, fog of war,
                          and the command system. No graphics, no networking.
  tests/                  Unit tests for the rules library.
  scripts/                The Godot 3D client (map view, units, camera, HUD, input).
  scenes/Main.tscn        The one scene; everything else is built in code.
```

The key design rule: **the server owns the rules.** Clients send commands (for example "move unit 14 to this hex"), the game state validates and applies them, and the result comes back as events. Today that all happens in one process. Later the same path runs over the network, so a dedicated server can host games.

`Hexfront` is the working codename used inside the code.
