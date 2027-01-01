# Progress and what is left

State on 1 January 2027, version 0.1.0. There is no release yet; the mod is built from source.

"Heard in play" means it was run in the game and the spoken lines were checked. "Written" means the code is there but nobody has met it in the game yet.

## How far each game has been tried

- **Suikoden I:** played with the mod from the breakfast scene to Magician's Island. Some later places were visited from a prepared save, to check exits.
- **Suikoden II:** played from the first tent to the first battle at the waterfall. Ryube and the Mercenary Fortress were visited from a prepared save.
- Everything after that is prepared from the game's own data and has not been played.

## Done and heard in play, both games

- Speech through Prism, with NVDA. Other screen readers and the system voice should work but were not tried.
- Title screen, choosing a game, and switching between the games without quitting.
- Opening movies: who appears and what happens, in step with the picture.
- Descriptions of scenes, places and people. Heard at the start of both games only.
- People, objects and exits by name, in a target list that starts with the next story step or the exit that leads to it.
- Spoken routes and auto-walk, on foot and on the world map.
- The name of each room, floor or street as you enter it.
- Sounds for walls and for things nearby, and a chime when you can move again.
- Item and armor shops, and inns (Suikoden II).
- Normal battles: turns, enemies, attacks, damage, misses, critical hits, counterattacks, items, spells, healing, common status effects, defeats, health after a round, experience.
- Shortcuts on keys that the games do not use themselves.

## Written, still to be tried in play

- [ ] Most menus from the original Suikoden Access: settings, save and load, name entry, equipment, runes, formation, status.
- [ ] Storage lists, item descriptions, defense changes when choosing equipment, and F2 in the pause menu.
- [ ] Blacksmith, rune shop, appraiser and trading post.
- [ ] Sailing in Suikoden I.
- [ ] Unite attacks, one character covering another, and the rarer status effects of Suikoden II.
- [ ] Boxes to push in Suikoden II.
- [ ] Story steps, exits, scene descriptions and portraits after the opening hours of both games.
- [ ] Some exits that were recovered from the game's scripts; the list is in [NOTES.md](NOTES.md).

## Not done yet

In the order they are planned:

1. [ ] Duels: the opponent's lines, your three choices, and both health bars.
2. [ ] Army battles: charge, bow and magic in Suikoden I, the map with units in Suikoden II.
3. [ ] The 108 Stars: who has joined and who is missing, the castle's facilities, and putting a party together.
4. [ ] Descriptions for the classic versions of the opening movies, and for the movies and endings later in the games.
5. [ ] Keys you can change in the settings file. They are fixed at the moment.
6. [ ] Choices for how much is spoken and how directions are given, and a sound that leads to the selected target.
7. [ ] Exploring a whole map by itself, as an option that is off by default.
8. [ ] Minigames, as far as they make sense: dice, cooking, fishing, climbing and the others.
9. [ ] A first release with a ready-made download and a player's guide.

## Known limits

- The mod speaks English. People are recognised by their portrait in any language, but other parts were only tried with the game in English.
- What was described already is remembered per game, not per save. A new game clears it.
- At a slow speech rate, the descriptions of the opening movies can run a few seconds behind in the quick parts.
- Do not install the original Suikoden Access next to this mod: both would speak.

Found something wrong? `BepInEx/LogOutput.log` helps to find the cause. It contains the game's own text, so do not post it publicly.
