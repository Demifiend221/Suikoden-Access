# Suikoden Accessibility

A screen-reader accessibility mod for *Suikoden I & II HD Remaster* on PC, speaking through [Prism](https://github.com/ethindp/prism). Prism supports NVDA, JAWS and other screen readers, with a system voice when none is running.

This is a fork of [Suikoden Access](https://github.com/Artemis626/Suikoden-Access) by Artemis626, who made the foundation it stands on. See [CREDITS.md](CREDITS.md).

## Status

Early development. There is no release yet.

- Tested: the mod loads, and the title screen prompt is sent to NVDA through Prism.
- Inherited from Suikoden Access, not yet retested here: dialogue, choices, settings, save and load, name entry, battle, and field navigation.
- New here, not yet tested in play: storage lists, item descriptions, defense changes when choosing equipment, and F2 to read the current pause sub-menu.
- Working in short play tests of both games: named people, objects and exits, spoken routes (P), auto-walk (Shift+P), exploration sounds, the name of each room, floor or street as you enter it, a chime when you can move again, and switching between the games without quitting. The target list starts with the next story step, or the exit that leads to it. Suikoden I has been played with it from the breakfast scene to Magician's Island, Suikoden II from the first tent to the first battle at the waterfall. Later parts of both games are prepared from the game's own data but not yet played.
- Also working in short play tests of both games: the world map (towns in the target list, routes and auto-walk), item and armor shops, inns (Suikoden II), and normal battles (whose turn it is, enemies by name, who attacks whom for how much, misses, critical hits, counterattacks, items and spells by name, the amount healed, status effects such as poison or sleep, defeats, health after each round, experience). F2 repeats the shop row and your potch in a shop, and reads everyone's health in a battle.
- Expected to work but not yet opened in a test: blacksmith, rune shop, appraiser and trading post, and sailing in Suikoden I.
- Written but not yet heard in a fight: unite attacks, one character covering another, and the rarer status effects of Suikoden II.
- Not done: duels and army battles.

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
