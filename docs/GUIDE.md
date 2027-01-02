# Player's guide

How to play *Suikoden I & II HD Remaster* with Suikoden Accessibility. What works and what is untested is in [PROGRESS.md](../PROGRESS.md).

## Installing

You need the PC version of the game on Windows.

1. Install the BepInEx 6 IL2CPP x64 build into the game folder, the one with the game's `.exe`. Version 6.0.0-be.794 is the one used here. Start the game once and wait. The first start takes longer than usual and says nothing. Then close the game.
2. Copy the folder `SuikodenAccessibility` into `BepInEx/plugins` in the game folder. There is no ready-made download yet, so it has to be built first; see [README.md](../README.md).
3. If you have the original Suikoden Access installed, remove it. Both would speak.
4. Start your screen reader, then the game.

To remove the mod, delete the folder `SuikodenAccessibility` from `BepInEx/plugins`.

## The game's own keys

| Key | What it does |
|---|---|
| Arrow keys or WASD | move, choose |
| X, Enter or Space | confirm, talk, open |
| Z, Shift or Escape | cancel, go back |
| C or Ctrl | open the menu |
| Tab twice | skip the opening movie |

## Walking around

The mod keeps a list of targets: people, things, exits. The first one is the next step of the story, or the exit that leads to it.

| Key | What it does |
|---|---|
| J and L | previous and next target |
| K | tell the current target again |
| U and O | previous and next kind of target |
| P | tell the route |
| G | walk there; any movement key stops it |
| Y | guiding sound on or off |
| E | visit everything on the map, if you allowed it |
| I | what is nearby |
| H | where am I |
| T | give the target your own name |
| N | name the room you are in (Suikoden I) |
| M | mark the spot you stand on as a target (Suikoden I) |
| R | what the last speaker looks like |
| F2 | read more about what is on screen |
| F3 | exploration sounds off or on |
| F9 | describe the surroundings again |
| F10 | all descriptions off or on |

There are three ways to reach a target:

- **By yourself:** P tells the route, and K tells how far the target is.
- **By sound:** Y turns on ticks that come from the side you should walk to. They are higher when the way goes north and lower when it goes south, and get faster as you come closer. At the target the sound stops.
- **Automatically:** G walks there.

E walks from one person or thing to the next and waits three seconds at each, so that you can press confirm. It is off until you set `ExploreMap = true`. E again, or any movement key, stops it.

## Descriptions

The mod describes what the picture shows, in its own words: a scene as it begins, a place on your first visit, a person before their first line, and the films. In story scenes it also tells short moments as they happen, such as someone jumping or a flash of light. Each is told once per playthrough; a new game starts afresh.

R tells again what the last speaker looks like, F9 describes the surroundings again, and F10 turns all descriptions off or on. In the settings you can turn off scenes, places, people or films separately.

If a description comes too early or too late, please report it with the name of the place.

## Menus and shops

Move as usual; each entry is read. F2 reads the whole page: a person's status, a shop row with your potch, or the pause menu.

## Battles

Each action is spoken as it happens. F2 tells everyone's health.

## Duels

The opponent says a line before each exchange, and it hints at their next move. The mod reads the line, then your choices. F2 repeats the line and tells both healths.

As in any Suikoden duel: defending beats a desperate attack, a desperate attack beats an attack, and an attack beats defending.

## Army battles in Suikoden I

You choose an order, then the teams that carry it out. The mod reads each choice, what your scouts found out, every clash and its losses. F2 tells the soldiers left on both sides.

## Army battles in Suikoden II

The battlefield is a grid, and the cursor's square is read as you move: the ground, and who stands there.

| Key | What it does |
|---|---|
| J and L | previous and next unit or place, nearest first |
| U and O | switch between your units, enemies, and towns and castles |
| K | tell it again |
| P | details of the unit |
| G | put the cursor on it, if it can go there now |
| H | the square under the cursor |
| I | what is near the cursor |
| F2 | whose turn it is, both armies, and the unit under the cursor |

## The 108 Stars

On the Tablet, moving tells the star's place and who has joined. Confirm opens a person's page, and F2 reads it. F2 on the tablet itself counts who has joined.

## The dice game

The stake is read as you set it. Left and right choose the digit, up and down change it. The three dice are read after each throw.

The throw is a matter of timing. While you hold the dice, a double tick marks the best moment to press confirm. Soft ticks from the left or right mean the aim is far off. F2 tells the stake, the last throw and your potch.

## Minigames in Suikoden I

- **Cups and coin:** the mod says under which cup the coin goes. Each swap is a tone that moves from side to side with the cups. Then choose a cup; the mod names the one under your hand and says whether the coin is there. F2 tells your winnings.
- **Card matching:** eight columns and six rows of covered cards. Each square is read with its column and row, and an open card by the person on it. A pair can set off others around it, so the mod counts how many cards are gone and how many are left. F2 tells the time and the cards left. You have 60 seconds.
- **Window, melody and sound lists in your castle:** each choice is read as you move, and window colors by name.

## Minigames in Suikoden II

- **Mole game:** a tone from the left or right, high, middle or low, is a mole in that hole. A thud is a woodchuck; leave it alone. The left holes are W, A and S from top to bottom, the right ones C, X and Z. F2 tells the score, the misses and the time.
- **Cliff race:** each roll, each climber's height, marks and falls are spoken. F2 tells where everybody is.
- **Dance:** the teacher's steps are spoken as they are shown. In your turn a tone marks each beat; press the same steps. A thud is a wrong step.
- **Fishing:** when a fish bites, press confirm again and again. A low tone means pull harder, a high one ease off, a middle one is right.
- **Cooking contest:** recipes, seasoning, the judges' points and the totals are read.

## Settings

They are in `BepInEx/config/suikoden.accessibility.prism.cfg`, which appears after the first start. Change them with the game closed.

| Setting | What it does |
|---|---|
| `[Speech] Short` | `true` leaves out positions such as "3 of 12" and the explanation of menu entries |
| `[Speech] Directions` | `Compass`: 4 north, 2 east. `Screen`: 4 up, 2 right. `Clock`: 1 o'clock, 4 steps |
| `[Navigation] AutoWalk` | allow G |
| `[Navigation] ExploreMap` | allow E |
| `[Navigation] AnnounceRooms` | say each room, not only each town or dungeon |
| `[Sounds] Volume` | volume of the mod's own sounds, 0 to 100 |
| `[Descriptions]` | scenes, places, people and movies, each on or off |
| `[Keys]` | a different key for any of the mod's keys |

Each shortcut is one key, without Shift, Ctrl or Alt. Keys that the game uses itself cannot be chosen. If a key is not possible, the mod says so at the start and keeps the normal one.

## When something goes wrong

- **No speech:** look for `BepInEx/LogOutput.log`. If it is missing, BepInEx is not installed in the right folder.
- **Something is read twice:** check that the original Suikoden Access is not installed too.
- **Reporting a problem:** say which game, where you were and what you heard. The log file contains the game's own text, so do not post it publicly.
