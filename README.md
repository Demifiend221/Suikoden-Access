# Suikoden Accessibility

A screen-reader accessibility mod for *Suikoden I & II HD Remaster* on PC, speaking through [Prism](https://github.com/ethindp/prism). Prism supports NVDA, JAWS and other screen readers, with a system voice when none is running.

This is a fork of [Suikoden Access](https://github.com/Artemis626/Suikoden-Access) by Artemis626, who made the foundation it stands on. See [CREDITS.md](CREDITS.md).

## Please read first

I am new to making accessibility mods. Everything I add in this fork is vibe coded, which means an AI writes the code from my requests. I test the results to the best of my ability, but I can't catch everything.

So please don't expect too much yet. There will be bugs and missing parts, and the project will grow slowly.

## Status

Early development. There is no release yet. [PROGRESS.md](PROGRESS.md) lists what works, what still needs testing and what is left to do.

Working in play tests of both games:

- the title screen and the opening movies, which are described while they play ([full descriptions](docs/opening-movies.md))
- named people, objects and exits, with the next story step first, spoken routes and auto-walk, on foot and on the world map
- item and armor shops
- normal battles, turn by turn
- descriptions of scenes, places and people, and of moments inside scenes, in our own words
- sounds for walls and nearby things, and a chime when you can move again
- a guiding sound to a target, and an optional tour of everything on a map
- settings for the keys, shorter speech and the way directions are given

Only the opening hours of each game have been played with the mod. Duels, army battles, the tablet of the 108 Stars, the dice game, the minigames of both games and the story films of Suikoden II are covered too, but were only tried in prepared tests, not in the story. Most of the descriptions of moments inside scenes have not been heard in the story either.

How to play with the mod: [Player's guide](docs/GUIDE.md).

## Keys

| Key | What it does |
|---|---|
| J and L | previous and next target |
| K | tell the current target again |
| U and O | previous and next kind of target |
| P | tell the route to the target |
| G | walk there by itself; any movement key stops it |
| Y | a guiding sound to the target, on or off |
| E | visit everything on the map; off until you allow it in the settings |
| I | what is nearby |
| H | where am I |
| T | give the target your own name |
| N | name the room you are in (Suikoden I) |
| M | mark the spot you stand on as a target (Suikoden I) |
| R | what the last speaker looks like |
| F2 | read the whole page: pause menu, shop row and potch, a person, or how a battle, duel, dice game or minigame stands |
| F3 | exploration sounds off or on |
| F9 | describe the surroundings again |
| F10 | all descriptions off or on |
| Tab twice | skip the opening movie (the game's own key) |

Every key can be changed. The settings are in `BepInEx/config/suikoden.accessibility.prism.cfg`, which appears after the first start.

The original project's own status and key list are in [docs/original/README.md](docs/original/README.md). Files it mentions in the project root are now under `src/`.

## Building

You need your own copy of the game, and the .NET 8 SDK.

1. Install the BepInEx 6 IL2CPP x64 build into the game folder. Version 6.0.0-be.794 is the one used here. Start the game once, then close it.
2. Download `prism-windows-x64.zip` from the Prism v0.18.4 release. Put `dynamic/release/bin/prism.dll` at `third_party/prism/bin/prism.dll`, and the `LICENSES` folder at `third_party/prism/LICENSES`.
3. With the game closed, run this, using your own game path:

   `dotnet build src/SuikodenAccessibility.csproj -c Release -p:GamePath="C:\path\to\game"`

The build copies the mod into the game's `BepInEx/plugins` folder.

## Licence

MIT, see [LICENSE](LICENSE). Prism is under MPL-2.0. This is an unofficial fan project, not affiliated with Konami, and contains no game content. See [LEGAL.md](LEGAL.md).
