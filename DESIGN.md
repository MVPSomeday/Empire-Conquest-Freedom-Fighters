# Game Design Document (working title: TBD)

Status: early concept. Decisions below came from the first design Q&A. Items marked **OPEN** are undecided.

## 1. Pitch

A live-played, PvP-leaning Civ-style 4X for a friend group. War is the main event: a separate tactical battle map, real logistics, and a social loop of alliances, gang-ups on the leader, and backstabbing. Cities grow physically across the hex map. Games finish in a 3-4 hour night.

## 2. Pillars

1. **War is the star.** Tactical battles, unit counters, flanking, fatigue, and supply make fighting deep and meaningful.
2. **Logistics forces cooperation.** No army roams forever. Allies share fronts and supply lines.
3. **The social game is the game.** Alliances form to stop a runaway leader, then fracture. The design should *support* this, not just allow it.
4. **Few systems, deep ones.** Fewer systems than Civ 6, each one with real depth.
5. **Respect the evening.** No late-game slog. No multiplayer friction.

## 3. Audience and session

- A friend group of PvPers. Live sessions, 3-4 hours, one game per night.
- 8+ player seats. Simple but competent AI fills empty seats and can act as a shared enemy.
- Players may drop in and out. A disconnected player's civ should be taken over by AI until they rejoin.
- **OPEN:** multi-night campaigns with save and resume (currently not a goal).

## 4. Technical direction

- **Platform:** Windows desktop. Steam release is a possible later goal.
- **Engine:** **Godot (decided), .NET version.** Game rules, AI, and server logic are written in **C#**. GDScript is used only for light UI and presentation glue where convenient. Unity was considered and rejected: Godot's text-based files and code-first workflow suit AI-written code, headless mode and built-in networking fit a server-authoritative design, and there are no licensing risks for a Steam release.
- **Presentation:** 3D models on a 2D hex grid. Locked camera angle, pan and zoom only, no rotation.
- **Architecture:**
  - Game rules operate only on a 2D hex grid of data. The 3D layer only displays it.
  - **Server-authoritative:** the server runs the rules, and clients send commands such as "unit 14 moves to hex (3,-2)".
  - **Networking model (current):** the server keeps an ordered log of accepted commands. Clients rebuild the game from its setup and replay the log, checked by a state checksum. Simple, and it makes late joins, reconnects, saves and replays the same mechanism. Known limit: every client receives every player's commands, so hidden information (fog of war) is only hidden by the honest client. If cheating matters later, the server will send each player only what they can see. Transport is Godot's built-in ENet (UDP, port 7777).
  - Hosting: dedicated server run by a friend at home. Same design supports Steam lobbies later.
  - AI opponents run on the server against the same rules as human players.
- **Art:** 3D low-poly. Source from free asset packs (e.g. Kenney, Quaternius), image-to-3D generation, or commissioned work. Start with placeholders (colored blocks); swap models later.

## 5. Turn structure

- **Hybrid turns.** A simultaneous phase for economy, building, and diplomacy. Then a sequential phase for combat.
- **OPEN:** timers, how the sequential combat phase is ordered with 8 players, and how to stop waiting.
- Anti-slog tools: unit automation (standing orders, convoys), "hold the line" orders, and supply-driven army size limits.

## 6. Map

- Hex grid with generated terrain, elevation, and fog of war. Rivers and resources are not built yet (planned once cities and supply show what the map needs).
- Continents separated by sea, so naval and air transport matter.

**Terrain (current, modeled on Civ 6).** Each tile has a base terrain (Grassland, Plains, Desert, Tundra, Snow, Coast, Ocean, Lake), a landform (Flat, Hills, Mountains), and an optional feature (Forest, Jungle, Marsh, Oasis, Reef, Ice). Movement costs follow Civ 6 (flat 1, hills and woods 2, mountains impassable). Food/production yields are an approximation of Civ 6's and live in one table (`TerrainInfo.Yield`) for easy tuning.

**Map types (current).** Pangaea, Continents, Archipelago, Inland Sea. Maps are generated from a seed and are identical on every machine. Poles are snow caps with sea ice; climate bands (jungle at the equator, desert belt, tundra toward the poles) come from latitude and rainfall.

**Balance.** Start positions are chosen to be fair: players are spread over landmasses in proportion to size, starts have similar quality (food and production within 3 tiles, coast access), they're well apart, and each gets a similar amount of nearby land. `tools/Hexfront.MapLab` generates hundreds of maps and prints these numbers. Currently about 99% of generated maps pass the fairness limits (see `MapAnalyzer`).

## 7. Cities

- Cities **grow physically**: they start as a single hex and spread outward, claiming land as they fill with buildings.
- **OPEN:** how growth is controlled (player-placed, automatic, or a mix), how it interacts with defense, and how it ties into supply.

## 8. War and logistics

### Tactical battles
- When armies meet, the fight happens on a **separate battle map**, a small hex grid generated from the local terrain.
- Unit types and counters (infantry, cavalry, ranged, siege, naval, air), with rock-paper-scissors depth.
- Flanking matters. A flanked attacker or defender suffers penalties.
- **OPEN:** auto-resolve for minor fights, how multi-army battles work, and how battle length fits the evening.

### Logistics
- Armies can't roam the world indefinitely.
- **Supply lines:** units fight best when well supplied, and get bonuses for it. Cutting or hindering a supply line is a real strategic move.
- **Joint fronts:** allies can supply a shared front, and the system should reward it.
- **Fatigue:** deployed units tire over time.
- **Refit and maintenance:** logistics units must periodically return to a friendly port with the right shipyard to be refitted.
- **Intercontinental movement:** units cross seas on ships and by air. They can't walk across oceans.

## 9. Diplomacy and social layer

- Alliances, shared wars, and backstabbing are intended gameplay.
- **Kill-the-leader support:** consider a visible "threat" score, coalition bonuses against a runaway leader, and shared war goals. Also guard against making snowballing unfixable for the losers.
- **OPEN:** treaty types, how betrayal is penalised or rewarded, and whether alliance victories exist.

## 10. Civilizations

- Historical civs, **asymmetric** like Civ (unique units, buildings, and bonuses).
- Deferred: the first versions use two generic civs. Uniqueness is added once the core is fun.

## 11. Victory

- Conquest
- Tech / science
- Culture / diplomacy
- **OPEN:** a turn limit and score fallback to guarantee the game ends within the night.

## 12. AI

- **Competent but simple.** It expands, builds, and fights reasonably well. Minimal diplomacy. Its main jobs are filling empty seats and being a shared enemy.
- AI must handle supply and tactical battles at a basic level.
- Grow it later if it proves worth the cost.

## 13. Pain points to design against (from Civ 6)

| Problem | Planned answer |
|---|---|
| Late-game slog | Unit automation, supply-driven army caps, hybrid turn timer |
| Weak war and AI aggression | War is the core system; AI built to fight; strong war incentives |
| Too many systems | Cut or merge: religion, governors, great people, and similar systems are not planned |
| Multiplayer friction | Server-authoritative design, AI takeover on disconnect, rejoin support, desync handling |

## 14. Scope and risk

Everything above together is a multi-year project for a studio. Build in layers, with a playable slice at each step.

## 15. Milestones

1. **Walk the map (first).** 3D hex map with terrain and elevation, fog of war, pan and zoom camera, selectable units with movement costs, server-authoritative with two clients seeing each other. No cities or combat. *Status: done. Online play works through a host or a dedicated headless server. Still to come within this milestone's spirit: seeing other players' units move in real time with fog rules applied on the server (today every client sees the full command log, so a modified client could peek at hidden moves).*
2. **Cities and economy.** Found a city, physical growth, resources, production.
3. **Tactical battle.** Separate battle map, unit types and counters, flanking.
4. **Logistics.** Supply lines, fatigue, refits, sea and air transport.
5. **Diplomacy and victory.** Alliances, threat and coalition tools, win conditions.
6. **AI and polish.** Simple AI opponents, disconnect takeover, art pass.
7. **Civs and content.** Asymmetric civs, tech tree depth, balance.

## 16. Open questions summary

- City growth rules.
- Hybrid turn timing details and sequential combat ordering.
- Battle map auto-resolve and multi-army rules.
- Diplomacy and betrayal rules.
- Game end guarantee (turn limit / score).
- Game title.
