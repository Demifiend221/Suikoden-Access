# NOTES

Running index of discoveries. Keep entries to one line where possible.
Status tags: [seen] exists in this build's class index. [reported] claimed by Suikoden-Access docs, not verified by us. [works] confirmed by us in play.

## Paths
- Game: `Suikoden I And II HD Remaster/`
- Log: `<game>/BepInEx/LogOutput.log`
- Interop: `<game>/BepInEx/interop/`
- Class name index (grep this first): `tools/dump/GSDShare.types.txt`, `GSD1.types.txt`, `GSD2.types.txt`
- Prism header and DLL: `third_party/prism/include/prism.h`, `third_party/prism/bin/prism.dll`
- Reference mod: `third_party/Suikoden-Access/` (start with `ARCHITECTURE.md` and `HANDOVER.md`)
- Save backup from before modding: `backups/Save-2026-12-30/`

## Look up one class
`tools/bin/ilspycmd.exe -t <FullTypeName> "<game>/BepInEx/interop/GSD2.dll"`
Pipe through a filter; interop output is noisy. Method bodies are native stubs, so this gives signatures only.

## Class map
Shared menus (ShareUI.dll, index `tools/dump/ShareUI.types.txt`) - best targets for Priority 1 [seen]
- Camp menu (`ShareUI.Menu`): UIMainMenu, UIMainItemMenu, UIMainEquipMenu, UIMainEmblemMenu (runes, inferred), UIMainFormationMenu, UIMainStrengthMenu (status, inferred), UIMainCompanionMenu, UIMainMenuPartyList
- Storage: `ShareUI.Storage.UIStorage`
- Generic lists and cursor: `ShareUI.UIWindowList`, `UIWindowListCell`, `UIWindowListTop`, `ShareUI.Component.UISelectCursor`
- Character details: `ShareUI.Component.CharacterDetailSetter`, `CharacterInfoSetter`
- Battle (`ShareUI.Battle`): UIBattleMain, UIBattlePlayerStatus, UIBattleWindowMonster, UIBattleWindowParty, UIBattleResultMain

Shared (GSDShare)
- When grepping, remember that types here are often namespaced. All [seen]; which class drives what is still to be confirmed.
- Dialogue: `Share.UI.Window.UIMessageWindow`, UIMessage; history: `Share.UI.Panel.BackLogPanel`; confirmations: `Share.UI.UIDialog`, UISystemDialog
- Menu windows (`Share.UI.Window.Menu`): UIMenuTool (items, inferred), UIMenuEquip, UIMenuEmblem, UIMenuFormation, UIMenuStrength, UIMenuParty, UIMenuCompanion. Probably the controllers for the matching ShareUI views above.
- Storage: `Share.UI.Window.UIStorageWindow`; settings: UIConfigWindow, UIConfig2Window; title: `Share.UI.Panel.TitlePanel`; map: MiniMapPanel
- Battle (`Share.Battle.UI`): UIBattle, UIBattleWindowCommand, UIBattleWindowEnemy, UIBattleWindowItem, UIBattleWindowMagic, UIBattleWindowTogether (unite, inferred), UIBattleWindowUnit, UIBattleDamage, UIBattleDialog, UIBattleResult
- Save/load: UISaveLoadBase, UISaveLoadSlot; per game UISaveLoad1, UISaveLoad2 [seen]
- Settings: UIConfigController, UIConfigTitle [seen]
- Status: UICharacterStatus; extensions in GSD1 and GSD2 [seen]
- Duel UI: IkkiHDCommandWindow, IkkiHDWindow, IkkiHDAttackPatternIcon [seen]
- Text table: TextMasterData [seen]

Suikoden I (GSD1)
- Field: Village_c, VillageManager, FieldManager, PlayerManager [seen]
- Windows: WindowManager, UIWindow, Q_window_c [seen]
- Formation: UIMainMenuFormationExtension, UIMenuFormationExtension [seen]
- Facilities: h_kajiya_c (blacksmith), h_kantei_c (appraiser), h_monsyo_c (runes) [seen, meaning inferred from names]
- Battle: UIBattleManager, BattleManager, BattleBase [seen]
- Duel: IkkiBase. Army battle: WarChapter, WarBase, WarUIHD, WarUIHDWindow, WarUIHDStatusWindow [seen]

Suikoden II (GSD2)
- Windows: UISelectMenu, UIStatusWindow, UIHealthWindow, UIMoneyWindow, UIPartyEntry, UIUnitStatus [seen]
- Facilities: is_shop, g2_shop_h, SHOP_DATA, kaji (blacksmith), kantei (appraiser), monsyo (runes) [seen, meaning inferred from names]
- Battle: UIBattleManager, BattleManager [seen]
- Duel: IkkiChapter, IKKI_WORK. Army battle: WarChapter, War2UIHD, WarUI, war_sys, WAR_DATA [seen]
- Minigame: UIMoguraHeader (whack-a-mole) [seen, meaning inferred]

## Hooks (all [reported], none tested by us)
- `TMP_Text.set_text` postfix: dialogue and menu descriptions
- `UIMessageWindow.Update` postfix: dialogue flush and choices
- `WindowManager.SetChoicesCursor`: choices
- `Village_c.NewPlayerMove` postfix: captures the Suikoden I field controller
- `EVENTCON.NewEventPlayerMove` postfix: captures the Suikoden II field controller

## Hook safety rules [reported, treat as binding]
- Do not patch methods that take a struct by `ref`; it corrupted collision. Calling them is fine.
- Do not patch a base virtual method and its overrides; it crashed at startup.
- Do not put `[HarmonyPatch]` on classes patched by hand.
- In a patch only capture and return; do the work in `Tick()`.
- Index Il2Cpp lists; do not `foreach` them.
- Read keys through `Keyboard.current`; legacy `UnityEngine.Input` throws.
- Many UI types appear only when their screen loads, so retry hook installation.
- Below the UI layer the two games are separate codebases. Never assume a finding carries over.

## Prism facts
- cdecl, UTF-8 strings. `prism_init(NULL)` is accepted. [works, tested outside the game]
- Flow: prism_init, prism_registry_create_best, prism_backend_output(backend, text, interrupt), prism_backend_free, prism_shutdown.
- Check `prism.h` for error codes and threading rules before writing the wrapper.

## Our mod (v0.1.0, 2026-12-31)
- The notes below are a dated log. "UNTESTED" and key names in them were true on that date; [PROGRESS.md](PROGRESS.md) says what is tested now, and the keys are in [README.md](README.md).
- Build and deploy, with the game closed: `dotnet build src/SuikodenAccessibility.csproj -c Release`
- Layout: `src/Core` (plugin, Prism, speech), `src/UI` (shared readers), `src/Suikoden1`, `src/Suikoden2`
- Config, created on first launch: `<game>/BepInEx/config/suikoden.accessibility.prism.cfg`
- Every spoken line is logged as `[Speech]`, so a log shows what was said.
- Storage and pause sub-menus: every list is a `UIWindowList`; `MainMenuReader.CellCursor` reads them all.
- `MenuDetailReader`: descriptions (`UISummary.Set`), defense change (`UIMainEquipMenu.SetNewDefenseValue`), F2 reads the current sub-menu.
- [works] title-screen prompt and Prism speech. All readers' hooks attach.

## Play session 1 (2026-12-31, Suikoden I) and v0.1.1 changes
- [works] title, main menu, difficulty, name grid, dialogue with speakers, choices, target list, routes, area name. Pause menu top level only was opened.
- Holding a key overshoots narrow gaps: about 30 route requests to pass one opening. Answer: auto-walk.
- Auto-walk (now on G): `Gsd1AutoWalk.cs`. Input goes through `Pad.PadRead`, then `GRInputManager.IsPress`, then `Village_c.currentPad`. Look for `[Walk] input stage N moves the player`.
- `map_event_no` 255 = nobody to talk to; hidden. Digit-band names are now "person N" (were wrong, and spoilers).
- `m_editorWindow` on the name screen is the letter grid, not the name.
- `saveResultMessage` holds placeholder text when the save screen opens.
- Session logs are kept in `backups/logs/` (local only).

## Play session 2 (2026-12-31) and changes after it
- [works] Auto-walk, input stage 1 (`Pad.PadRead`). 7 walks, all arrived or stopped correctly for an event.
- `Village_c.NewPlayerMove` does not run during dialogue or cutscenes, so its return means the player has control. `ControlCue` plays a chime on that, only if dialogue was spoken in between. UNTESTED in play.
- Closed menu pages stay active and are faded with CanvasGroup alpha. "Active" alone reads sample text (---, 0123456789). Use `MenuDetailReader.Shown`.
- Item descriptions live in a visible `UISummary` (label `Txt_Remarks`). Two items with the same description cause no text change, so read it live.
- F2 rewritten into sentences per page. UNTESTED in play.

### Exploration sounds (added 2026-12-31, UNTESTED in play)
- `Core/Explore.cs`, shared by both games: wall knock, nearby person/thing/exit, in-reach double tick. F3 toggles, I speaks up to five spots within 12 tiles.
- A bump means a direction is held (`GRInputManager.IsPress`) while tile and sub-tile movement are unchanged: 0.15 s in Suikoden I, 0.3 s in Suikoden II. These delays are guesses to tune from play.
- Nearby starts at 5 tiles and resets past 7. In reach = 2 tiles ahead, 3 when bumping (counters). Distances ignore walls.
- Cutscene triggers are deliberately not signalled (spoilers).
- `Core/Sounds.cs` plays generated stereo through waveOut, separate from the game's CRIWARE audio. It replaced PlaySound for the control chime.

### Exit and object names, Suikoden I (added 2026-12-31, UNTESTED in play)
- `Village_c.vil` (class VIL, asset name such as "va1") holds the event scripts of every room in the area: `eventData[room].eventDat`. Room number = VILLAGEOUT's first operand. `get_map_idx` is NOT the room number; it equals `mapPutMapnum` or `mapPutMapsub` of the room.
- `Gsd1Rooms` names an exit by the services scripted in the destination room, then by `suikoden1_rooms.txt` (own words, embedded). Destination 252 = another file of the same letter, counted from 0. 250, 251, 254, 255 = world map.
- Measured offline over 88 areas, 4,847 scripts: MWINOP 1, EVENTMSG 2 (window, index into mapMSGP), STORYMSG 3 (window, sce_msg block, index), EVENTNAME 2 (window, speaker), EVENTSHOP 2, WINOP 5, WINCL 1, DOOROP 2, SETHUMANDIR 2, EVENTCNTWAIT 1, EVENTSPL 1. EVENTMOVE = who, then pairs until 5. The PUSHKEY condition has one operand.
- Text id = (1001 + 25 * letter + digit) * 1000000 + message number, so va1 = 1002000000.
- Treasure chest = event with flag1 bit 0x20; its EVENTFCHK_NO condition is the "already opened" flag. EVENTSHOP 8 is "discard an item", not storage.
- Suikoden II: town data is class MACHIDAT, one asset per area, 236 of them. Likely source for exits there.

### Exit and object names, Suikoden II (added 2026-12-31, UNTESTED in play)
- `Gsd2Rooms` reads `EVENTCON.mdat` (MACHIDAT, asset name such as "vd01" = area letter, town number + 1). Only the loaded area is in memory, so `suikoden2_rooms.txt` (generated, own words, embedded) says what is behind doors in other files.
- Script command numbers are the EVENTCON handler order (AssignCmdFunction) with gaps: 12 ECMapChenge (room, x, y), 31 ECFieldCdRead (type, area, town: load the next area), 32 (facing, room, x, y: go there). Area 11 and up = world map. 30 overlay = index, count, bytes. 96 shop = kind, keeper's slot, 4 bytes, count, bytes.
- Shop kinds: 7 shop, 9 blacksmith, 11 appraiser (confirmed by dialogue), 13 rune shop, 15 inn, 31 trading post. The castle's own: 34 item or armor shop, 35 rune shop, 36 scroll maker, 37 blacksmith (from dialogue, plus a guide's list of what is in that alley). For 7 and 34 the first counted byte is 0 items, 1 armor.
- Conditions: 1 x range, 2 y range, 3 flag set, 4 flag clear, 5 talk to slot, 9 facing (0 south, 1 north, 2 west, 3 east).
- Slots 0 to 7 are the party; `eventobj[k]` is slot k + 8 (148 of 148 chest pairs line up).
- Treasure chest: hides slot k, shows the open picture, plays sound 101 (4, 7).
- Area name = text number `msdat.name`. Dialogue id = (1001 + area) * 1000000 + (town + 1) * 10000 + message number. The set "add_message" reuses low ids and must be skipped.
- Checked offline by running Gsd2Rooms.cs itself over all 619 rooms: no warnings.
- Save point (Journeyman Orb) = yes/no choice, its jump, then command 70 with (0 or 1, 1); see `IsSaveOrb`. 13 found. Dialogue names two of them; the North Swallow Pass, Sindar Ruins, Cave of the Wind, Banner Pass, Tinto Mines, Rockaxe and castle ones fit where Game8's walkthrough puts them.

### Names checked against guides (2026-12-31, UNTESTED in play)
- Compared with Game8's shop, trading post, rune shop, map and castle pages for both games. Facts only, all wording is ours.
- Suikoden I EVENTSHOP 2: second operand 0 = item shop, anything else = armor shop. Fits every town in the guide except the Kobold Village (vb6.13), where the guide has an item shop and the data an armor shop. It is labelled just "shop" until someone visits it.
- Suikoden II shops, armor shops, rune shops and trading posts fit the guide's town lists. The guide's Greenhill rune shop is in the academy area (ve07) and Rockaxe's trading post in vi02.
- va4 is Magician's Island, not the Lenankamp hideout as first guessed. vb6 is three places: Great Forest Village, the Great Forest and the Kobold Village.
- 19 Suikoden II areas the game leaves unnamed have names of ours ("vb14 called = Mercenary Fortress"). vb12 "the shrine", vc14 and vi09/vi10 rest on dialogue and neighbours only, not on a guide.
- Suikoden I castle: one file per floor and wing for each size it grows to (vb5 + a/b/c + g/1-4/a-c). Warp 252's first number picks the file (`vb@16 = vb5cg` in the list), its second the room. Every castle door's name agrees with the room it opens into. Wing order from the guide map.
- Suikoden II castle: rooms named from the guide's two floor maps, what people there say and the shop data. A shop whose doorway leads to an empty room earlier in the story is "armor shop, may be empty". Which hall is which between the bath, laundry and restaurant (vk06), and the living quarters rooms (vk13), are best guesses.
- "dead end": one doorway out, one arrival in, both to the same neighbour, nobody to talk to. Worked out at run time for Suikoden I, listed by the generator for Suikoden II. Compared with Game8 dungeon maps: Mt. Seifu, Dwarves' Vault, Pannu Yakuta, Cave of the Past, Neclord's Castle, Seek Valley, Cave of the Wind (rightly none). Cautious: a side room with any dialogue is not marked.
- Suikoden II houses: 15 or so buildings where residents or furniture show it is a home, plus Coronet's fortune teller. The guide has no town maps for most towns, so the rest still say "a building".

### Play test 3 fixes (2026-12-31, not yet confirmed in play)
- "trigger N" in the S1 list was a floor area that starts a scene. 267 of them are now never listed; 25 turned out to be real exits (their scripts run commands Gsd1Events cannot read before the warp) and are named by Gsd1Rooms.WalkExit.
- Two or three exits to the same place are told apart by side ("west exit to ...", Core/Sides.cs), otherwise still by number. The two in McDohl house upstairs are two real staircases.
- S2 doorways built from touching strips are joined (Gsd2Rooms.JoinStrips). vb1.0 had the same in S1.
- The strip at the top of the screen (sprt_1, sprt_2) also carries "Gremio" + "has joined your group!". Core/HeaderText.cs speaks it. A name on it only counts as a place when get_village_name() agrees; before, "Gremio" was stored as the name of a0.m3.

### Suikoden II brought level with Suikoden I (2026-12-31, tested in play in the garrison camp only)
- `Gsd2AutoWalk.cs` (now on G). A postfix on GRInputManager.IsPress is enough to move the player. Tested: tent door out, tent door in, 33 steps outdoors with no bump, talking on arrival, cancelling with a movement key.
- Exits: a doorway can read as solid to Func1 (72,88 on va01.0) or lie past the map's edge (va01.1, row 32 of 30; 291 of 2242 exits in the data). Routes then end just before the middle of it, and the walk pushes on.
- A displayed otyp=4 slot with w and h is a solid, invisible box around a person; it stops the player from x to x + w/8 and y to y + h/8 + 1. The person answers from their own row or column only: (13,22) and (10,25) work for the soldier at (10,22), (13,21) and (12,25) do not.
- Names: a person's `fpno` 1 to 173 is the cast, name = text fpno + 1. Seen in play for Jowy (80) and Rowd (145). Other sprites are named by the area's own `etcdata.etc_epname` when it has a list (36 areas); the rest stay "person".
- Several tents share one map. Targets with no floor the player can reach within 4 cells are listed last and said to be "not reachable from here".
- NewEventPlayerMove can run while a scene holds the player still. A walk that never moves says "Cannot walk right now".
- Suikoden I: the position reads 0,0 for a moment while a map changes. It made a finished walk say "Lost the path" and stored exits at 0,0; both fixed.
- Silent testing: a throwaway plugin queued StateEvents on Keyboard.current with InputSettings.BackgroundBehavior.IgnoreFocus and muted Speech.TrySend and Sounds.Send. Not in the repo.
- World map: see the section on world maps below.

### Suikoden II: next story step, control sound, fewer objects (2026-12-31, played from the first tent to the cliff battle)
- Room announcements (2027-01-01, `Navigation.AnnounceRooms`): `Gsd2Path.NoteArrival` and `Gsd1Place.NoteRoom`, both only while the player has control, so scenes are not talked over. A jump of position that lands where a doorway of the same map comes out counts as a new room. In Suikoden II the room is named by the doorway label within 3 cells, then by the map, then by the only doorway label on walkable floor. Seen in play: Ryube inn in and out, all stairs of the Mercenary Fortress (vb14); Suikoden I McDohl house, Gregminster, both inn floors. UNTESTED: numbered dungeon areas, and "another part of ..." in Suikoden I.
- To reach another Suikoden II area for a test: change the loaded map's `eventCom` bytes in memory, `31 k area town` (what to load) and `32 k map x y` (where to stand), then walk through that doorway.
- Missing exits in Suikoden II (2027-01-01): `Gsd2Rooms.Walk` stops at a script command whose length it does not know, and the exit behind it is lost. The Mercenary Fortress entrance on the world map had 123 (ECTimeSet) in front, so only its later twin was seen, which the story keeps shut. Exact lengths: `EVENTCON.eventCommandFunction[number]` is the handler, and each `COMMAND_LINE.Advance` in it reads one byte. Added 61, 110, 122, 123, and 111 (castle size, `GAME_DATA.base_lv`), which also bring back entrances on world map regions d and k and the ways out of the castle's shops, tavern and inn. The `way` lines in suikoden2_story.txt were extended by hand to match; the generator does not know these commands. Seen in play: the fortress. UNTESTED in play: the others, checked on the script bytes only.
- Missing exits in Suikoden I (2027-01-01): same fault. About half the command lengths in `Gsd1Rooms.Length` had been fitted by statistics and were wrong. They now come from the handlers (`Event_c.eventCommandFunction`, names in `EVENT_COMMAND`); `Operands` holds those that depend on what follows. Only 0x3d (code of the area itself) is still fitted. Scripts read to the end: 4729 -> 4784 of 4847, impossible destinations 53 -> 6. Back: exits in the Toran Castle cave (vb5.19, vb7a.2, vb7a.3), Seek Valley (vf2.6, vf4.1), Kaku's tavern back room (vb2.8), va9.0. About 18 floor areas that were wrongly read as leading out are gone. In vb3.17 a watchman throws the player out (0x51), which counts as a scene, not an exit. Seen in play: vb2.8, vb3.17, vb5.19, vb7a.2, vf2.6. UNTESTED in play: vb7a.3, vf4.1, va9.0. tools/story/s1.py still uses the old lengths; the `way` lines were extended by hand.
- Control: `EVENTCON.coml` is the table of running scripts. An entry with flg != 0 and comst 1 is a scene or conversation in charge of the game; comst 128 is somebody moving about. `NavProbe.SceneRunning` uses it, because NewEventPlayerMove runs on during scenes. noScriptRunning, g_PadMove, est, syust and ewflg say nothing useful. The chime plays when such a script ends after a line of dialogue or after at least 1.5 seconds, so doors stay silent.
- Story flags: `GAME_WORK.event_flag`, 256 bytes. Script command 9 (byte, bit) sets one, 10 clears one; conditions 3 and 4 ask for set and clear. 0.x, 1.x and 255.x are reused by several areas.
- A story scene is an event of type 1 whose own script (or its type 128 continuations) sets a flag that it also needs clear. `suikoden2_story.txt` lists 1,195 of them plus which rooms connect, numbers and our own hints only. `Gsd2Story` picks the one unlocked by the newest flag. The order flags appeared in is kept in `BepInEx/config/SuikodenAccess.story2.txt`.
- "possible story step" = still open, but not unlocked by the newest flag, so it may be optional. Recruiting talks without a story condition are left out.
- Condition 7 on a scene = not again until the room is entered anew (the bed in the first tent after answering "outside").
- Known gap: when the game itself moves the player (prison, world map, battles) there may be no exit to point at, and nothing is offered. Everything after the cliff battle was only replayed offline on the table, not played.
- Objects: a slot is listed only when it has a known name, a talk event, or a name the player gave. The camp went from 33 entries to 12.
- Exits: dungeon doorways say "area 3, toward <place>" or "dead end with a treasure chest", worked out by the generator per doorway. The first camp, the fortress and the forest house have hand-written room names. A doorway out of reach is hidden when another one to the same place can be reached.

### Suikoden I: next story step, whole-edge exits, both games checked (2026-12-31)
- `StoryGuide` (Core) is shared; `Gsd1Story` and `Gsd2Story` only hold what differs. `suikoden1_story.txt`: 535 steps, numbers and our own hints only.
- Suikoden I story flags: `GAME_WORK.GetTmpEventFlagS(i)`, bytes 0 to 233. Command 9 sets, 0x29 clears; conditions 7 and 8 ask for set and clear. The numbers follow the plot in bytes 0 to 34, except 19 to 23 and 34, and 17.32 to 18.4 come between 16.1 and 16.2. No flag is reused by several areas.
- When nothing waits for the newest flag, the next free or open step by number is offered, also in another town. A step more than 20 flags ahead ranks below open steps in the same area and is only "possible".
- A scene that carries the player off is not a road. `ride` lines in the table hold the exceptions (Magician's Island back to the palace).
- Exits: conditions 1 and 2 are an older form of 11 and 12 (x and y range). One range alone is a whole edge of the map. Both were skipped before, which hid every exit of Magician's Island, Mt. Tigerwolf and dozens of other rooms.
- Palace office doors open by pushing against them, not with confirm. Auto-walk pushes for up to 0.6 seconds per side.
- The game slides the player around small obstacles, so a blocked walk can bounce between two cells for ever. `SlipGuard` gives up on a cell after being pushed aside there twice (seen once in play, fix checked by simulation only).
- Switching games: "Return Title Screen" in Settings, then "Back" in the main menu. Objects of the first game stay alive, so the game's name now comes from the loaded scene (GSD1 or GSD2). Tested in both directions.
- Suikoden II: a scene already declined on this visit now points to the exit ("leave through ... and come back").
- Played: Suikoden I from upstairs in the McDohl house to the second room of Magician's Island; Suikoden II from the first tent to the woods path.
- Offline, with the real StoryGuide code at 197 points of Suikoden I's main story: 129 right, 42 scenes that play by themselves, 19 within six flags, 7 wrong. At 17 of the right ones no way on foot is known, so nothing is listed there.
- Generators are in `tools/story`. They need game data extracted locally, which is not in the repo.

### Suikoden II: boxes to push (2026-12-31, positions measured in play, the new code itself UNTESTED in play)

- Found from the scripts: a condition 14 (slot, column) or 15 (slot, rows) whose event sets the flag it waits for. Only two rooms have them: the fortress storeroom (vb11.2) and vg15.3.
- A box at (x, y) blocks columns x to x+3 and rows y-3 to y. Walk against it to push it, in any of the four directions.
- Unfinished boxes are listed as story steps with way and distance. Auto-walk goes to the far side and pushes until the box is in place, or gives up after 2.5 seconds without movement.
- An invisible box (otyp 4) seems to answer only from the middle of a side. The storeroom rope at (168,218), 16x16, did nothing from (167,218) and answered from (167,220). Such objects are now announced at their middle.
- A step in another room on the same map now goes through the exit that leads there.

### World maps (2026-12-31, tested in play in both games)
- Suikoden II: the world map is area 12 and its region letter is the town number. The player is moved by `EVENTCON.EventPlayerMove2` (captured by NavProbe). Towns are ordinary exits of the region. `Gsd2Rooms.OnWorldMap`. NavProbe.Tick says "World map" on arrival.
- Suikoden II exits carry the story flags of their scripts (`Exit.Ways`, `Exit.Open`). An exit that only a story scene can use is hidden while its flags do not fit. The fortress has one to the world map (166/32).
- Suikoden I: `Fmain_c` runs the world map, not Village_c; `Gsd1World` captures it from `fieldMain`. All rules are read from the game's own code:
  - `FIELD_WORK.field_index` is 160 cells wide. The player at (map_offsetX, map_offsetY) stands on cell (x + 15, y + 9). x ends at 129, y at 102.
  - On foot a cell is open when its number is `FIELD_DATA.atari` or more; in regions 0 and 11 also 0x4c and 0xa1. Aboard ship (`field_apx` 1) only up to 0x14, plus the whirlpools once they can be crossed.
  - `map_info` lists the places. One covers cells (villageZX + 10, villageZY + 8), two by two. `VillageEnterCheck(inCheck)` says whether it is open; the first open one at a spot wins (the castle has one per size, the elves' village two).
  - Exits: 254 and 255 stay in the region, 251 = region number, x, y, 250 = place n of region r. Region numbers 0 to 10 are the letters a to k, 11 is z (Gregminster at the end), 9 is the lake.
- In the story lists a region is a room, "wa.0" and so on, so the next step is found across regions. `tools/story/g1a.py` holds the places of each region.
- Every other place swallows whoever steps on it, so routes go around them. A random battle ends an auto-walk.
- Not checked in play: ships and the lake in Suikoden I, and every region but the first in both games.

### Shops, inns and other counters (2026-12-31, tested in play in both games)
- One reader for both: `UI/WindowReader.cs`. The windows are children of `UI_Root/UI_Canvas_Root` named `window_*`. The selected row is the one under the bar `boxtile(Clone)`; texts are `text/index_N` (II) or `text/sprt_N` (I).
- Suikoden I keeps closed windows with their old words. Their `text` child is switched off.
- Suikoden II marks headings #FFEA6B and unavailable rows #5E5E5E. The purse is the small window with "potch", the price the big one. Suikoden I has neither colors nor the word; its purse is the window that holds only a number, the keeper speaks in style `_17`.
- Tested: armor shop, item shop and inn (II), item shop buying and selling (I). Same windows but not opened yet: blacksmith, rune shop, appraiser, trading post.

### Battles (2026-12-31, tested in play in both games)
- `UI/BattleNarrator.cs` watches `battle_work.pm_data` ten times a second: party first (`player_kazu`), then enemies (`monster_kazu`). Suikoden II works out a round before showing it, so its hits come from `disp_damage` (top bit = healing); in Suikoden I hp itself changes, and entry 0 of the list is empty.
- The party window follows the places, and in Suikoden I the back row steps forward when somebody falls. Fighters are tied to names once, at the start.
- Suikoden I keeps the battle screen object after the fight. Having control again is what ends a battle here.
- **Never hook one native address twice.** The compiler gives identical methods of the two games one shared address (`UIBattleManager.OpenDialogWindowUI`). Hooking it for each game crashed the game in coreclr on the first message. `BattleReader.One` checks the address. All 83 hooks were compared with every method address of the four game DLLs: no other is hooked twice.
- `UI/BattleActions.cs` says who does what to whom. Header comment there explains the hooks and the AD_/RAD_ codes.
- Suikoden I fighters overlap: the next one rolls its blow before the last one's number shows. So a blow is stored with its target (`_blows`), never read from "whose turn is it".
- Suikoden I shows what an item could heal (100), not what it did, so the healed amount is worked out from the health before.
- Status effects: `BattleNarrator` watches `status` (Suikoden I) and `disp_status` (Suikoden II, changes when the effect is shown). The bits come from each game's `status_henkan_table`; the Suikoden I names from the developers' own `DebugBadStatusSetting`, the Suikoden II ones from `SC_*` and the item texts. Off balance passes by itself, so its end is not told. Not named on purpose, because their meaning is unknown or told already: SC_HP_REF, SC_TARGET, SC_DEATH, SC_HINSI, SC_JIZOU.
- In Suikoden II, reaction 8 on a spell means it had no effect.
- Seen in play (2027-01-01), both games: hits, misses, critical hits, counterattacks, Medicine, one attack spell or status spell and one healing spell, poison damage, effects starting and ending. Runes and most effects were given by a test plugin. UNTESTED in play: unites, covering, and the Suikoden II effects from food and late enemies (toasty, shrunk, rusty, countdown and so on).
- Reaching a Suikoden I battle for a test: a prefix on `Event_c.SetEventMap` that swaps `eventComTMP` for 250, area, town, room, x, y (index 0) makes any door lead there; 250,0,3,1,25,59 is Magician's Island. Suikoden II: the world map outside Ryube. In a fight, `BattleBase.set_status` / `PM_DATA.StatusSet` cause effects. A second Harmony patch on the `BattleBase` checks was followed by a crash. The test plugin is not in the repository.
- `Village_c.BLDAtariCheck` throws while a door is loading. That used to switch off the building walls for the whole session; it now rests for a second.

### Descriptions of scenes, places and people (2027-01-01, tested in play in the opening of both games)
- Code: `src/Core/SceneNarrator.cs`. Texts: `src/Suikoden1/suikoden1_scenes.txt` and `src/Suikoden2/suikoden2_scenes.txt`; the format is explained at the top of the second. Our own words only, no game text, nothing that gives the story away.
- Scenes go by room and story flags, people by the number in the portrait's picture name (`fp_080`, `fp_gsd1_105`), so they work in any game language.
- A scene often sets its own "done" flag in its first step. A flag set less than 4 seconds ago therefore does not rule the scene out.
- A `place` without a room number holds for every room of the area. In towns use the outdoor room (`.0`), or it is told inside houses too.
- What was told is kept in `BepInEx/config/SuikodenAccess.seen.txt` and cleared for a game when a new playthrough begins. It is one list per game, not per save.
- Heard in play: S2 tent, camp, burning camp, forest path, Ryube; Jowy and Rowd. S1 palace; Kasim Hazil, Teo, Barbarossa, Windy. Everything later is UNTESTED in play.
- The test driver's keys only reach the title screen if the game window got the focus when it started (`focus=True` in the log); otherwise start it again.

### Opening movies (2027-01-01)
- Code: `src/Core/MovieNarrator.cs`. Texts and times: `src/Core/movies.txt`; the full description is `docs/opening-movies.md`.
- The film plays in `SoundManager.criMovie.player` (CriMana). `moviePath` is empty, so the film is recognised by its number of pictures: 3711 in Suikoden I, 4761 in Suikoden II, 30 a second. Time comes from `frameInfo.frameNo`.
- The movie files are encrypted. They were left alone; the pictures were looked at in the running game.
- The classic movies are 1690 (`GS1_OP_CL`) and 2381 pictures (`GS2_OP_CL`, the same film as the HD one: `also 2381`). The story films of Suikoden II (`DEMO1` to `DEMO6`, `BOSS1`, `BOSS2`) and two rune spells (`once`: described one time per session) have text too. For any other film the log line `[Movies] film of N pictures` gives the number to add.

### Shortcuts without Shift (2027-01-01)
- The games' own keyboard map (in `globalgamemanagers.assets`): Cancel = Z, Shift, Escape; Triangle = C, Ctrl; Circle = X, Enter, Space; Square = V; Start and Select = Tab; WASD, arrows, 2 4 6 8 and the number pad are taken too, and B in minigames. Never use these in a mod shortcut.
- The mod's keys: J and L previous and next target, K the target again, U and O previous and next category, P route, G walk there, T name the target, H where am I, R looks of the last speaker, F9 surroundings. The old Shift+J, L, K, P and M still work in both games; Shift+F9 is gone. F4 now also writes the Suikoden II walk dump that was on O.

### Duels, army battles, stars, dice (2027-01-02, started by hand in the running game, not met in the story)
- Duels: `src/UI/DuelReader.cs`. Army battles: `Gsd1Army.cs`, `Gsd2Army.cs`. Tablet and person pages: `src/UI/StarReader.cs`, `MenuDetailReader.cs`.
- Dice: `src/UI/DiceReader.cs`. Suikoden II: `EventOverlayClass.ch_main`, hooked; step 4 stake, 5 throw. In `dice_val` each hex digit is a die, 15 is out of the bowl; player 0 is the opponent. The digit cursor of the stake exists only as `cpos.vx` (184 hundreds, 179 thousands).
- Suikoden I: `TurugaiFunc_c`, read from `GlobalWork.turugai_func_c` without a hook. `btc.bstep`: 1 stake, 5 throw, 6 dice lie, 7 paying out coin by coin; steps 0, 2, 8, 9, 11, 12 ask yes or no with `wketa` 1 = yes. Side 1 is the opponent there, the other way round from Suikoden II. `deme` counts from 0. The needle `metr.sx` swings between about 0x75 and 0xCB, best at 0x90 to 0xB0. The opponent's words stand in a `Q_window_c` window, which the dialogue reader does not see.
- The hooks on the `_duel` line of `TitleProbe` are tried again together until all return true. So each must return true after its one try, or the others get patched again and again.
- `NavProbe.Live` is also true during scenes and movies.

### Keys, directions, guiding sound, map tour (2027-01-02, tried in play in both games)
- `src/Core/HotKey.cs` holds every key. Code names a key by its standard; `[Keys]` in the settings replaces it. New shortcuts must be added to that table.
- `src/Core/Directions.cs` words every direction. `src/Core/Guide.cs` has the guiding sound (Y) and the map tour (E); both ask `Gsd1Path` or `Gsd2Path` for the next leg.
- A download is packed with `tools/pack.ps1` into `dist/`, which is ignored by git.

### Minigames and moments inside scenes (2027-01-02 and 03, started by hand in the running game)
- `beat <room>; <event>; <step> = text` in the scene files: told once per playthrough when that event script is at the step or up to 120 past it; if several are due, only the latest. Suikoden I reads `Village_c.event_c` (`eventNo`, `eventComTMPindex`) in `Gsd1Script.cs`, Suikoden II the same in `NavProbe`.
- The opening of Suikoden II as it is really played: cliff `va09.0` event 17, then a battle, then 19 and 22. Event 8 there is another version of the same scene that the normal way does not reach. The credits run over `va04.0` event 5, `va13.0` event 4, then `va04.0` event 29 up to `vb01.0`.
- Flag 1.128 is set in the woods `va01.3`, before the way back; from then on the dead lie on the path `va01.2`.
- Travel for a test: Suikoden II, script command 13. Suikoden I, command 250 with area and town. The later palace `vad` is area 11, town 8, and the later capital `vac` area 11, town 0; the Suikoden I town numbers are the order of the loaded villages in an area.
- Suikoden II minigames: `src/UI/MinigameReader.cs`. Text goes through shared window functions. The cooking contest needs its recipes and two party members, or it never ends.
- Suikoden I minigames: `src/Suikoden1/Gsd1Minigames.cs`, in `MinigameChapter.content`, chosen by war number: 11 cups, 12 window, 13 melody, 14 sound, 15 cards. Cards: `card` is 8 by 6, and its column comes first. `henkan_table[card_no]` is the character number.
- Card states: 0 open, 1 covered, 2 to 9 on the way out, 10 gone; count only when none is between. Game steps 16 and 17 mean the time (60 seconds) ran out: the game then clears the table itself, which is no win.
