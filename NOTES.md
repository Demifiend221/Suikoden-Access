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
- Build and deploy, with the game closed: `dotnet build src/SuikodenAccessibility.csproj -c Release`
- Layout: `src/Core` (plugin, Prism, speech), `src/UI` (shared readers), `src/Suikoden1`, `src/Suikoden2`
- Config, created on first launch: `<game>/BepInEx/config/suikoden.accessibility.prism.cfg`
- Every spoken line is logged as `[Speech]`, so a log shows what was said.
- Storage and pause sub-menus: every list is a `UIWindowList`; `MainMenuReader.CellCursor` reads them all.
- `MenuDetailReader`: descriptions (`UISummary.Set`), defense change (`UIMainEquipMenu.SetNewDefenseValue`), F2 reads the current sub-menu.
- [works] title-screen prompt and Prism speech. All readers' hooks attach.
- UNTESTED in play: everything past the title screen, including all ported readers.
- Next: shops. Their window class is not identified; find it from a log taken inside a shop.
