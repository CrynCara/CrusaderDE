# UcpDE

Functions of the Unofficial Crusader Patch (UCP 2.15 / UCP3, plus a few store modules and own ideas) ported to
Stronghold Crusader: Definitive Edition, each one switchable on its own in `xcara.ucpde.cfg`.

| | |
|---|---|
| Version | 0.23.2 (csproj, info.json, `[BepInPlugin]`) |
| BepInEx GUID | `xcara.ucpde` |
| Type | gameplay mod / AI mod (native patches + C# modules) |
| Public | beta, prepared for `CrynCara/CrusaderDE` |
| Status | beta; 144 functions, 11 on by default (the AI fixes of the original UCP), everything else is off |
| License | **GPL-3.0** (see [LICENSE](LICENSE)); unlike most other xCara plugins this one is not MIT |

*Deutsch: siehe [Kurzfassung auf Deutsch](#kurzfassung-auf-deutsch) am Ende.*

## Before you play

- **Beta.** Switch functions on one by one, not all at once.
- **Multiplayer: this version is untested.** The older 0.21.2 ran twice for 10 game minutes in a local two-player game (two game copies on
  one PC, two AI lords, 12 functions on, same settings on both sides) without going out of sync. Never tested: a game over Steam, different
  settings, saving and loading in multiplayer, and all other functions. Functions that change the simulation need the same UcpDE version and the same settings for every player;
  otherwise the game will very likely go out of sync.
- **Savegames from an older UcpDE version are untested.** Finish a running battle before you update. The same goes for switching
  functions on or off in the middle of a saved battle.
- A game update changes `CrusaderDE.dll`: the functions then stay off (warning in the log) until there is a new UcpDE version.

## Purpose

UCP3 only runs on Stronghold Crusader HD 1.41. UcpDE brings its functions (and the UCP2 legacy options, several UCP store
modules and the AI ideas of aic-tactics) to SHC DE 2.8.0.2 (build 24816905, `CrusaderDE.dll` MD5
`c720717d140e1919230420a903a09362`). Almost every function was rebuilt for DE: the addresses were located in the DE code,
and many functions are own implementations written only from the description of the original module (noted per function
below). Every function can be switched on or off individually; nothing changes the game files on disk.

## How it works

UcpDE combines four techniques:

1. **Native byte patches and code caves (`patches.json`).** The file next to the DLL lists for every function its byte
   patches (`rva`, `orig`, `neu`), code-cave hooks (`hooks`: `rva`, `orig`, `code`) and optional Script Extender values
   (`se_werte`). It is parsed without a JSON library (fixed format, see `Plugin.Lesen`).
   - A background thread waits up to 10 minutes until Unity has loaded `CrusaderDE.dll`, then checks **all** original
     bytes of a function. If one does not match (other game build, other mod), the whole function stays off and a warning
     is logged.
   - Hooks: the original bytes (at least 5, position-independent) are replaced by a `JMP` into a 64 KB executable cave
     allocated within ±2 GB of the module. The cave runs `code`, then the original bytes, then jumps back. In `code`,
     `@RVA` is a rel32 jump target inside the module and `%NAME` a rel32 reference to an own zero-initialised 64-byte data
     block (used for counters and for C# callbacks such as `TURMFN`, `FEUERFN`, `TUNFN`, `EINFALLFN`, `TUNNELFN`, `OELST`,
     `ANGRHIER`, `ENGZ`, `ZELTFEHL`). A code with own jump targets returns by itself.
2. **APIShared `NativeSiteRegistry`.** Before writing, every function registers its written spans (owner `xcara.ucpde`,
   name = function key, mode `Exclusive`). If the registry reports a conflict with another mod, the function stays
   vanilla. Called game functions (0xB58B0, 0x29650, 0xD5030, 0xB7D80) are registered as `CallOnly`. Final log line:
   `UcpDE: n of 144 functions active (registry: a registered, k conflicts).`
3. **Script Extender values (`se_werte`).** For values the Script Extender computes itself (popularity), UcpDE sets
   `GameGlobalsManager` values via `ManagedValue.Push` and re-checks them every 2 s.
4. **C# modules** (one `.cs` file per area). They run
   - in the APIShared simulation tick (`SimTakt.cs`, `SimulationTickEvents.TryRegister` via reflection),
   - via APIShared APIs: `BuildingPanelSections`, `TroopActionHud`, `AllyGoodsPanelExtensions`, `AllyTransfers`,
     `AllyTransferEvents`, `AiRaidAdmission`, `AiMarketEvents`, `AiMarketSellPolicies`, `ChickenPopulationModifiers`,
     `ConstructionCostModifiers`, `WorkerProductionModifiers`, `UnitRelocationService`, gatehouse timing/distance origin,
     `VersionedSaveData` (`Spielstand.cs`: per-function data in savegames and maps),
   - via Script Extender events/API (`OnBuildWall`, `OnBuildStructure`, `OnPlacementValidation`, `OnProjectileSpawn`,
     `OnUnitTakeProjectileDamageEx`, `OnGatehouseQuery`, `OnTannerStoreCowHides`, `GameTribeManagerAPI.SetStance`,
     `CreateUnitWorld`, `IssueMoveHereCommand`, `AttackUnit`, `UnassignUnit`, `GameBuilding` production fields),
   - via Harmony on game UI classes (each module has its own Harmony ID `xcara.ucpde.<module>`):
     `PerfectPixelWithZoom` (zoom), `GameMap.processTestMap` (farm soil), `MainViewModel.ButtonBuySell` /
     `ButtonCreateTroop` / `EngineInterface.GameAction` / `MainControls.Update` (auto-click, map screenshot),
     `EditorDirector.Update` / `loadMapIntoEditor` / `createNewMap` / `SaveSaveGameOrMap` / `mapEditorInteraction`,
     `EngineInterface.PlaceMapperItem` (editor), `HUD_LoadSaveRequester.Update` (recycle bin),
     `FRONT_Multiplayer.StartCustomTrailMission` / `FrontendMenus.UpdateTrailCampaignSelectedButton` (trail missions).

Per-AI values: several AI functions read a block `"aictactics": { ... }` next to `"lord"` in a custom lord's `.lordjson`
(field names as in aic-tactics, with or without the prefix `AICTactics_`). If a field is missing, the value from the cfg
section `[AiTactics]` (or the function's own section) is used.

Additional text files (all optional, re-read when changed where noted):

| File | Used by | Content |
|---|---|---|
| `BepInEx\config\xcara.ucpde.projectiles.txt` | `o_projectile_modifier`, `o_projectile_target_bias` | one line per unit type, e.g. `Type=22; Volley=3; Spread=2; Ammo=7; AiOnly=0`; further keys `Reload`, `Standing`, `Moving`, `Tower`, `Wall`, `Hold`, `CowAmmo`, `CowVolley`, `AmmoByTarget=<target type>:<ammo>`, `Prefer=<target type>:<tiles>,...` |
| `BepInEx\config\xcara.ucpde.outposts.txt` | `o_outpost_control` stage 2, `o_outpost_jobs` | one line per outpost, e.g. `Map=*; X=400; Y=300; Radius=6; Player=0; Type=27; Count=4; Ticks=600; Interval=1000; Recruits=10; Growth=50`; also `Tasks=0/1`, `Join=0/1`. Missing/0 values use the global `[Outposts]` values. Re-read in game when changed. |
| `<trail folder>\ucpde_missions.txt` | `o_trail_missions` | e.g. `Mission=3; Player=1; Gold=4000; wood=50; archer=10` or `Mission=3; Title=...` (no `Player` = human, 0 = all AIs) |
| `.lordjson` block `aictactics` | AI tactics functions | see `[AiTactics]` and the function tables |

Files written by UcpDE: recordings in `Saves\Recordings\*.shcrec` (`o_recorder`), deleted saves in `Saves\RecycleBin`
(`o_save_recyclebin`), `Saves\Autosave_Rotation_1..N` (`o_autosave_rotation`), `<map>_autosave.map` (`o_editor_autosave`),
map PNGs in `Pictures\SHC_DE` (`o_map_screenshot`).

## Functions

All 144 keys live in section `[Functions]` of `BepInEx\config\xcara.ucpde.cfg`, `true`/`false`, effective after a game
restart. Buttons and on-screen texts are German
when the game runs in German, otherwise English. "Own implementation" means: written for DE from the
module description only, no code taken over. Addresses are RVAs in `CrusaderDE.dll`; "HD" = the matching address in SHC HD
1.41. "Test" names the step of the acceptance plugin UcpAbnahme (U-number, private test plugin) where one exists.

### Economy, buildings, citizens

| Key | Default | What it does | Technique | Test |
|---|---|---|---|---|
| `o_shfy_religion` | off | Strongholdify: no popularity bonus from church (+25) and cathedral (+50). | SE values `ChurchPopModifier`/`CathedralPopModifier` = 0 (native site 0xCB3CB is NOPed by the SE) | U3: values set; popularity effect not measured |
| `o_shfy_beer` | off | Strongholdify: ale bonus like Stronghold (coverage <25/50/75/100 %: 0/25/50/100/100 instead of 0/50/100/150/200). | SE values `AlePopModifierTierOne..Four` = 25/50/100/100 | U3: values set; effect not measured |
| `o_shfy_resourcequantity` | off | Strongholdify: production amount like Stronghold (Crusader gives a fixed +50 % in game mode 0x8574B90, function 0x18D940 = HD 0x530D70). | APIShared `WorkerProductionModifiers`, fixed bonus 0 (the site belongs to APIShared `Economy.WorkerProduction`) | U28 PASS: woodcutter 100 → 100 (off: 100 → 150) |
| `o_shfy_peasantspawnrate` | off | Strongholdify: peasants appear at the campfire like in Stronghold (values from Firefly's Stronghold 1). | Campfire function 0xD2C40 (= HD 0x45B4A0): both mode checks 0xD2CB6, 0xD2CC5 → `cmp r14d,r14d` | U0 bytes; U52 measurement: 55 instead of 181 new peasants in 120 s with 4 AIs |
| `o_firecooldown` | off | Cooldown after a fire 2000 → 4000 (a building does not catch fire again as soon). | 0xC3CA9 in 0xC3C80 (= HD 0x4109F0) | effect not individually verified |
| `w_church_priests` | off | UCP3 `workers`: new churches employ 2 priests instead of 1. | Required-workers table 0x2E5DE0, entry 0x25 (read when the building is created, 0xB4C30); existing churches keep their value | U4: 2 instead of 1 |
| `w_cathedral_priests` | off | UCP3 `workers`: new cathedrals employ 2 priests. | Same table, entry 0x26 | U4: 2 instead of 1 |
| `c_no_child` | off | UCP3 `citizens` (gynt): no children. | Call to create-unit 0x17FEF0 (= HD 0x53E440) at 0xD329A → `xor eax,eax` (game takes its own failure path) | U5: 0 instead of 81 |
| `c_no_mother` | off | No mothers. | Same at 0xD312E | U5: 0 instead of 40 |
| `c_no_drunk` | off | No drunkards. | Same at 0xCD11B | U5: 0 instead of 8 |
| `c_no_chicken` | off | No chickens (existing ones disappear gradually). | APIShared `ChickenPopulationModifiers`, target 0 per player (until 0.10: call 0xD2B5C). Registered before the first mission, needs a game restart | U5: 0 instead of 18 |
| `c_no_jester` | off | No jester. | Create-unit call at 0xC29FF → `xor eax,eax` | U5: 0 instead of 4 |
| `o_start_resources` | off | Idea: UCP3 `startResources` (gynt): extra start goods for the local human player, from `[StartResources] ExtraGoods_Player`. Start troops: use the Crusader DE Tweaker. | Booked 1 s after mission start through the game function 0xB58B0 (needs storage space) | U8/U44: +100 wood arrived |
| `o_stable_rework` | off | UCP3 idea "Stable Rework": each knight returns his stable slot `[Stable] ReleaseSeconds` after recruiting, so a stable can supply more than 4 living knights (vanilla frees a horse only when the knight dies). | C# only (`Stallpferde.cs`): booking as on death (0x16F47B), knight +0xA2E = 0; stable max 4 horses +0x2F3, given +0x303, knight list +0x33C/+0x344. Needs APIShared | U14 PASS: 4 knights bound, all 4 slots free after the wait, stable hand refills |
| `o_blacksmith_maces` | off | UCP3 Smarter Buildings (idea Monsterfish_), own implementation: a new blacksmith starts with maces instead of swords (once, only while nothing was produced; also pre-built castles). All players. | SE `GameBuilding.r_NextProducedGoodId`/`r_ProducedGoodId` in the sim tick. Needs APIShared | U18 PASS |
| `o_tannery_meat` | off | UCP3 Smarter Buildings, own implementation: when a tanner stores cow hides, a deer carcass appears at the tannery door that hunters can collect (max `[Tannery] CarcassesPerTannery`). | SE `OnTannerStoreCowHides` (post) → wild deer created and killed in the next tick (owner 0, type 44); hunters' carcass search 0x18B640 finds it | U43 PASS |
| `o_cows_stay` | off | UCP3 Smarter Buildings, own implementation: cows no longer delete themselves when their dairy farm has no farmer. | 2 bytes 0x15884A `74 56` → `90 90` in the cow function 0x158780; the farm 0xA3A70 refills only dead cows, no duplicates | U36 PASS: farmer killed, after 10 s 2/2 cows alive |
| `o_dairy_thin_scrub` | off | UCP3 Smarter Buildings, own implementation: dairy farms may be built on thin scrub (every tile must still be fertile). | Placement checker 0x77E60 requires ≥ 50 "good" tiles for farms (0x798B4); hook skips the threshold for mapper 0x49. Preview, player and AI | U31 PASS |
| `o_farm_soil_red` | off | UCP3 Smarter Buildings, own implementation: in the placement preview of a farm, tiles without fertile soil are red. Display only. | Harmony prefix `GameMap.processTestMap` (Logic2 0x4A312B0 without 0x01/0x10/0x80) | U38 PASS |
| `o_doors_relocate` | off | UCP3 Smarter Buildings, own implementation: if the door of a standing building is built over, the game picks a new door; stage B also moves a door out of a walled-in pocket and moves stuck workers there. | C# in the sim tick calls game function 0xC90E0 when the door tile (+0x15A/+0x15C) is blocked (flags & 0x50501481); stage B: reachability from the keep 0xE2610, worker move via APIShared `UnitRelocationService` (`[Doors] Pocket`) | U37 PASS; U57: door moved (moving workers not exercised) |
| `o_hunter_targeting` | off | Store hunter-targeting-fix, own implementation: hunters shoot near deer (vanilla ignores deer closer than 20 tiles once a farther one exists) and walk towards deer with blocked line of sight in the same path area. | Byte 0x18AF7F: minimum distance 3 instead of 20; hook 0x18B0A7 in 0x18AF50 (blocked deer: distance + 32 tiles) | U66: deer at 8 tiles chosen (blocked-sight part not tested separately) |
| `o_moat_first_reservation` | off | Store map-layer-fixes (rest): the moat choice 0x69D60 skipped entry 0 when reserving, so all diggers went to the first moat. | 1 byte at 0x69F33 (`JLE` → `JL`) | effect not measured |
| `o_firemen_spread` | off | UCP3 Smarter Buildings, own implementation: firemen spread over several fires. | Hook at the start of the fire choice 0xB8F40 (only called by the fireman 0x159C30), C# callback via data block `FEUERFN`: original choice, then score = tile distance + `[Firemen] PenaltyPerFireman` × firemen already heading there, only fires up to `MaxDetour` farther | U20 PASS: distribution 10×2, 23×1 |
| `o_repair_all_buildings` | off | UCP3 Smarter Buildings, own implementation: "Repair: … wood … gold" button in the building panel for every damaged own building without vanilla repair (not gates 45–48, towers 74–78). Single player only. | APIShared `BuildingPanelSections`; click → order → sim tick re-checks owner/ID/damage; cost = damage share of build cost; game function 0xD5030 repairs and books wood/stone, gold via 0xB7D80 (`[Repair] CostsGold`) | U19 PASS: blacksmith 75/300 → 300/300 |
| `o_ally_deliveries` | off | UCP3 Ally Deliveries (idea Krarilotus), own implementation: "Repeat: never/monthly/quarterly/yearly" button in the send-goods dialog; repeated deliveries with optional tax. Single player. | APIShared `AllyGoodsPanelExtensions`, `AllyTransferEvents` (post), `AllyTransfers.TryExecute` in the sim tick; rules stored in the savegame | U22 PASS (10 wood delivered); U162 save round trip PASS |
| `o_trail_missions` | off | UCP3 Custom Skirmish Trails (only the gaps of DE), own implementation: own trails (Trail Maker) get per mission a title, start gold per player, extra goods and troops from `ucpde_missions.txt`. | Harmony on `FRONT_Multiplayer.StartCustomTrailMission` and `FrontendMenus.UpdateTrailCampaignSelectedButton` | U163 PASS |

### AI economy and building

| Key | Default | What it does | Technique | Test |
|---|---|---|---|---|
| `ai_tethers` | **on** | No ox tether spam (no automatic extra ox tether per quarry). | byte patch | effect not individually verified |
| `ai_ox_tethers_dynamic` | off | Own rewrite (idea gynt): every quarry gets its tether first, more by stone load; on losing a quarry, surplus tethers are demolished. Limits in `[OxTethers]`, per AI `AIOxTethers_*` in `aictactics`. | Hook at 0x2DD30 + table filled in the sim tick (`OxTethers.cs`). Needs APIShared | limits hold; demolition seen with an artificially lowered limit; U94 per-AI values; stone output not compared with vanilla |
| `ai_demolish_eco` | **on** | AI demolishes no buildings for money (covers all categories incl. fortifications). | Demolish function 0x2D810 returns at once | not individually verified |
| `ai_demolish_walls` | **on** | AI demolishes no fortifications for money. | Category 3 in 0x2D810 skipped | not individually verified |
| `ai_demolish_trapped` | off | AI keeps enclosed buildings. | `JNZ` → `JMP` at 0x57495 | not individually verified |
| `ai_rebuild` | **on** | Better rebuilding: the AI demolishes ruins, quarry platforms and engine spots that are in the way of its castle plan. | Hook 0x5D055 (types 0x15, 0x4F, 0x56–0x59, 0x33, 0x35, 0x3B) | not individually verified |
| `ai_rebuild_walls` | **on** | Better wall rebuilding: the AI also rebuilds low damaged walls (height from 1 instead of 12). Own switch since 0.23.0, so it keeps working next to BugfixesAndQoL, which owns 0x5D055. | Value byte 0x77D4C in 0x77D45 | not individually verified |
| `ai_access` | **on** | AI keeps inaccessible buildings. | 0xC8FD9 `JNZ` → `JMP` in 0xC8F50 (= HD 0x424270) | not individually verified |
| `ai_keep_stores` | off | Store worker-delivery-fix (AI part, own implementation): AI does not demolish granaries and armouries that are unreachable from the keep (also the cases `ai_access` misses). | Hook 0xC8FD2 in 0xC8F50, next to the APIShared site 0xC8FB6 | U143 PASS |
| `ai_housing_delete` | off | UCP `delete_housing`: AI demolishes no hovels. | 0x3B1F3 `JZ` → `JMP` in 0x3B1D0 (= HD 0x4CB810) | not individually verified |
| `ai_housing_build` | off | UCP `build_housing`: AI builds hovels as soon as fewer than 5 places are free (minimum capacity 12 dropped as in UCP). **Not together with `ai_housing_campfire`.** | 0x414A0 (= HD 0x4CB5B0): capacity +0x12EC34 − 5 against residents +0x130D40 | not individually verified |
| `ai_housing_campfire` | off | UCP `campfire_housing`: AI builds hovels while fewer than 8 peasants wait at the campfire. **Not together with `ai_housing_build`.** | 0x414CC threshold 5 → 8, second campfire/gold check skipped as in UCP | not individually verified |
| `ai_resources_rebuy_flour` | **on** | AI restocks flour after 2 instead of 36 time units (1/12 month) without stock. | 0x2ADEB in 0x2AA20 | not individually verified |
| `ai_resources_rebuy_iron` | off | Same for iron (UCP `ai_noiron_maxtime`). | 0x2ADC1 counter +0x1316EC → order +0x131648; value byte 0x2ADC9 | not individually verified |
| `ai_resources_rebuy_wood` | off | Same for wood (UCP `ai_nowood_maxtime`). | 0x2AD9F counter +0x1316E8 → order +0x131638; value byte 0x2ADA7 | not individually verified |
| `ai_improved_resource_purchase` | off | Own rule: AI buys workshop resources by the number of consuming workshops N: stock < 0.5·N → wish amount 0.8·N. Wood: fletcher + pole turner; iron: blacksmith + armourer; flour: baker (halved with a mill); wheat: mill × 3 and hops: brewery (× 1.5 each); ale: inn only without brewery. Only from 200 gold. Replaces the old workshop restock and the three `ai_resources_rebuy_*` (they have no effect while this is on), and the wheat/hops minimum. Also applies to the intermediate goods of the xCara mods (wax, rawhide and every good registered later) through `AiPurchases` of xCara Core. Values in `[BetterPurchase]`. | C# (`Rohstoffkauf.cs`) sets the wish table +0x131630 every 2 s; buying via the AI purchase loop 0x3EC90 (market, storage, price; without gold: request to allies 0x300F0). Patches: 0x2AD99 → jump 0x2AE27 (`ai_nosleep` keeps working), write instructions 0x2A4D0/0x2A4F4. Needs APIShared | U10; effect seen |
| `ai_nosleep` | **on** | AI does not put processing workshops to sleep when raw materials are missing. | At the end of 0x2AA20 the same 11 sleep flags as UCP are set to 0 (+0x130D57/59/5A/60–66/6A) | effect confirmed in game |
| `ai_repair` | off | UCP3 Smarter Buildings (AI repair), own rewrite: every `[AiRepair] IntervalSeconds` each AI repairs its most damaged building (from `DamagePercent`, not burning, no enemy within `EnemyDistance`) if gold > `MinGold`; missing wood/stone is bought (`BuyMissing`). | `AiRepair.cs`: cost like the player repair (0xB6F70, table 0x67E5B8C), game function 0xD5030 Repair, gold 0xB7D80, purchase via AI buy function 0x29650 (= HD 0x4CC000). Needs APIShared | U9 PASS: 4/4 damaged AI buildings repaired and paid; REP4: 3/3 with wood bought |
| `ai_storage_max` | off | aic-tactics idea (own implementation): maximum stock per good per AI (`MaxHops`, `MaxIron`, `MaxPitch`, `MaxBows`, `MaxCrossbows`, `MaxSpears`, `MaxPikes`, `MaxMaces`, `MaxSwords`, `MaxLeatherArmor`, `MaxMetalArmor` in `aictactics`); above it the AI sells. | APIShared `AiMarketSellPolicies`, no own patch | U110 PASS |
| `o_ai_ally_goods` | off | aic-tactics ally help (goods/gold), own implementation: an AI that cannot pay for a good on its wish list (+0x2A70, price 0xCEB10) gets it from a calm AI ally with surplus; a threatened poor AI gets gold. DE lets AIs ask only humans (0x300F0). Limits in `[AiAllyGoods]`, per AI `Ally*` fields. | C# in the sim tick, APIShared `AllyTransfers` | U62: B gave A 15 stone (30 % of 50); vanilla 0 |

### AI military and tactics

| Key | Default | What it does | Technique | Test |
|---|---|---|---|---|
| `ai_towerengines` | **on** | AI uses up to 10 instead of 5 spots per defence engine type (mangonel, ballista, trebuchet, fire ballista), also after loading. Since 0.21.2 the spots 6–10 have own states saved in the savegame (before, the 6th+ fire ballista overwrote other AI values). | 0x29B40 and 0x40DB0 run a second time for spots 5–9 (`Turmgeraete.cs`), states via `VersionedSaveData` | U170 PASS: 10 ballistae + 9 fire ballistae, save/load, nothing overwritten (saves from ≤ 0.21.1 untested) |
| `ai_recruitstate_initialtimer` | **on** | AI starts recruiting after 15 s instead of 6 min (game-time threshold 4800 → 200; 800 = 1 minute). | 0x2F2CB | not individually verified |
| `ai_assaultswitch` | **on** | AI does not switch target during a running attack (DE's own target holder applied only to target-choice kinds 0/1). | 0x2F771 `JA` removed in 0x2F670 (= HD 0x4D4680) | not individually verified |
| `ai_defense` | off | UCP `ai_defense`: AI replaces missing wall defenders even while enough patrols live (DE counts groups 1 and 4 together in +0x379DEB8). | Own counter for group 1; hook 0x40C9F raises the threshold by (total − wall defenders) because 0x40CA6 belongs to APIShared (`ai-military-recruitment-quotas`) | not individually verified |
| `ai_engineer_count` | off | aic-tactics fix, own implementation: engineers are counted in their role (vanilla counts them only in role 10, so the recruitment quota for engineer defenders/raiders is never met). Not counted inside towers, tents, oil or engines. | Hook in role counting 0x182B00 (0x1837A9), counter `ENGZ`. Fixed in 0.20.0 (jumped into the middle of an order → crash) | U60: 548 counts in 3 s for 3 engineers, vanilla 0; recruitment effect not measured |
| `ai_breach_orders` | off | After the breach: if the first attack group finds no path to the lord (0x11B520 = 0), vanilla 0x3B450 cancels all groups and the army stands. Here that group loots buildings like the others, then the next group is tried. Since 0.23.0 also next to SHCDE Fixes. | Failure exit 0x3B7F3 → padding 0x3B811 → 0x3B67C (until 0.22.0: 0x3B639, owned by Fixes); return value 0x3B7F7 | U114 PASS with SHCDE Fixes (on 3 of 3 groups, off 0) |
| `ai_idle_attackers` | off | AI melee troops that stand around for 10 s during a storm (20 s after the breach) get a wall or else a building they can reach: attack diggers when the enemy has no moat, groups whose walls can only be climbed by some, groups without a military target, patrols with a blocked waypoint. Archers, healers, ladder carriers, engineers and the reserve stay. | `KiSturm.cs` in the sim tick, storm states 5/6, group slots 11, 12, 15–17, 190–199; searches 0x111620 and 0x111D90 (the game's own target lists), fields as in 0x122F57. Needs APIShared | U180 PASS (on 10 of 10 get a target, off 0; different line-ups) |
| `ai_ladder_retry` | off | AI ladder carriers without an order try again every 10 s during the storm; the game sends them only once. Spot choice by the game or by SHCDE Fixes "SmarterSiegeLaddermen". | `KiSturm.cs` calls 0x2B2C0 again (slot 13, order 0x3F4) | U181 PASS (on 8 of 8 set off, off 0) |
| `ai_sortie_groups_protect` | off | Game bug: guard spots 5–8 of Arabian swordsmen share the group slots 164–167 with the lord's bodyguard and the sorties. Those four spots then get no group and no guard orders; spots 1–4, 9 and 10 stay. With more than 10 spots per type (SHCDE Fixes) the groups are handed out by Fixes, not here. | Hooks 0x2BD30 in 0x2BC40 and 0x3DF89 in 0x3DEE0 | U182 PASS (slots 164–167: on 0, off 4 taken) |
| `ai_moat_repair` | off | The AI digs its own moat again where an enemy filled it in, once no enemy was near the keep for `[MoatRepair] QuietSeconds`. The game then recruits moat diggers up to the lord's quota by itself, so fallen diggers are replaced too. Only lords with moat diggers; tiles filled in before loading a game are not known. | `KiGraben.cs`: remembers finished tiles from the moat list (0x5F9DBE0), plans lost ones again (0x59210, flag 0x4000) | U183 PASS (on 6 of 6 tiles dug again, off 0) |
| `ai_target_choice` | off | aic-tactics (schema only), own implementation: enemy choice per AI (`AttackTargetPolicy`: Inherit, LowestPopulation, FewestTroops, LowestCombatPower, Random, LastAggressor; `UntilDefeated`), attack/raid only after provocation (`AttackActivation`, `ThreatPower`, `CombatTicks`, `LossPower`, `WindowTicks`), raid enemy (`RaidEnemyScope`), `RaidMinGroupSize`. Running counters (KiAngriffDE) and ally help stay untouched. | Hooks 0x2B012, 0x3C380, 0x3E37A | U111 PASS |
| `ai_wall_assault` | off | aic-tactics (guide only), per AI in `aictactics`: `BuildingParts` N = in the wall storm, of every 6+N target choices 4 walls, 2 towers/gates, N buildings; after the breach all groups except the backup go to the lord; `CrossFords` = AI distances over fords. `ai_breach_orders` recommended. | 0x122D56/0x122D60, 0x3B5D9, 0xD9438 | U113 PASS |
| `ai_attackwave` | off | UCP2 "more active attacks" (description only): several AI attackers may attack the same wall piece; with `ai_wall_assault` attack rounds for all AIs (`AttackWave`, default 7). | Wall list 0x10DF60 skips tiles already targeted (0x10ECC3) | U91 PASS |
| `ai_recruit_policy` | off | aic-tactics (guide only), per AI in `aictactics`: `RecruitPolicy` `WeightedRoles` with `RecruitProbDef/Raid/Attack/Sortie` `Default/Weak/Strong`, `RecruitConditions`, `RecruitInitialDefenseMonths`, `DefRecruitComposition` `PreserveSlots`. | Role per occasion via APIShared `AiMarketEvents`; sortie priority 0x2AEB2/0x2AEBC per player; reads KiAngriffDE's saving lock and profile by reflection | U112 PASS |
| `ai_raid_targets` | off | aic-tactics (schema only), per AI: `RaidTargetPolicy` (NearestReachable/Opportunistic/RandomNearby), `RaidFocus` (Food/Industry/HighValue), `RaidRiskTolerance`, `RaidGroupCount`. | C# (`KiRaub.cs`); also sets the marker of xCara_NearestRaidTargetDE so both do not redirect each other | U115 PASS |
| `ai_lord_hunt` | off | aic-tactics `LordHunt` (guide only), against humans only: if the lord hides in an ally's castle, the AI attacks it (`LordHuntRetarget`); a share of troops hunts the reachable lord (`LordHuntShare`); the castle counts as open only when a unit reaches the lord or he stands on a keep. Further: `LordHuntSplitShare`, `LordHuntSiege`, `LordHuntBreachBuildings`. | Checks 0xCF360/0xCF400 and breach orders 0x3B450 in the attack controller 0x3C2E0 | U75 PASS |
| `ai_rally_distance` | off | aic-tactics `DefenceDistances` (guide only): AI army gathers outside the range of manned walls and towers of the target castle. | Call 0x3BDD2 into C#, then 0xD9190 | U116 PASS |
| `ai_siege_screen` | off | aic-tactics `EngineApproach` (guide only): AI siege guards (slots 190/191, AIC `AttUnitSiegeDef`, DE `siege_reserve_*`) spread over catapults/trebuchets/fire ballistae, melee in front, ranged `SiegeScreenForward` tiles behind; guard tents while no engine stands. | Hook 0x3CC47 | U72 |
| `ai_siege_harass_together` | off | aic-tactics `CoordinatedSiegeHarassment` (guide only), stage 1: AI catapults and fire ballistae (role 21) wait until `SiegeHarassMinEngines` are ready and leave together. Since 0.21.3 the waiting/firing spot counts from the outermost wall instead of the keep. | C# (`KiBedraengen.cs`) | U117 PASS |
| `ai_defender_behaviour` | off | Behaviour part of aiv-troops-behaviour (guide only): start role of role-less AI troops (defend/dig) and movement of castle defenders between their AIV spots (hold/patrol) per troop type. Per AI `InitialRole_<Type>`, `Movement_<Type>` in `aictactics`, else `[CastleDefenders]`. | Hooks 0x29601, 0x2960D in collector 0x29520; 0x3DADD, 0x3DFDC, 0x3DCB0. Needs APIShared | U93 PASS |
| `ai_running_units` | off | running-units (guide only): macemen, spearmen, slingers and slaves run; per AI `RunningUnits_<Type>` in `aictactics`, else `[RunningUnits]`. Slaves have no running animation. | Hook 0x184203 in the movement tick, behind the Tweaker's site 0x1841E6. Needs APIShared | U94 PASS |
| `o_ai_ally_relief` | off | aic-tactics ally help (troops), own implementation: if an AI ally is threatened, an idle AI of the same team sets help mode 2 (DE sets it only when a human asks); the attack controller 0x3C2E0 then sends its army, mode 0 brings it home. Only its own entry is ended; KiAngriffDE's counter (mode 1) stays untouched. Per-AI fields `AllyRelief*`, `AllyArmySharePercent`. | Player block +0x384C, requester +0x38E4, threat +0x3820 / +0x38E0; C# in the sim tick | U61: mode 2 with the right requester, then 0; U74; an actual army marching not yet seen |
| `ai_raid_tunnelers` | off | UCP3 Improved Tunnelers (AI raids): tunnelers in `harrasment_troops` join a melee raid group; without a tunneler guild the AI continues with the next unit instead of aborting the recruitment pass. Only matters for lords with tunnelers (type 5) in their raid troops. | APIShared `AiRaidAdmission.TryRegister(… TUNNELER, Melee …)` (needs game restart); hook 0x40BF3 → 0x40CE4 in recruiting 0x40740 (= HD 0x4D3E02) is left out (since 0.23.1) when the installed APIShared handles the missing guild itself | U11: tunneler → raid group (missing-guild case unverified) |

### Siege engines, siege towers, tents, oil

| Key | Default | What it does | Technique | Test |
|---|---|---|---|---|
| `ai_siege_scatter` | off | AI catapults/trebuchets hit better (half the scatter, catapult centred on the target first). Own rewrite. | Hook 0x1974FD in `setRandomShootLocation` 0x1971A0 (= HD 0x5330A0), counter `%SCATTER` | war run S3 PASS (60 AI shots reduced); catapults only |
| `ai_siege_drop_destroyed` | off | UCP3 Improved Siegeengines (ruins): an AI engine with a building target (kind 9) drops it once the building no longer stands. | Hook 0x18FCC6 in `harassBuildingsWithSiegeAI` 0x18FC00 (= HD 0x53D030), building +0x12C ≠ 2 → kind 3 (search again, 0x18FD8E) | not individually verified |
| `ai_catapult_targets` | off | UCP3 Improved Siegeengines (main part), own rewrite: AI catapults/trebuchets search the nearest enemy target all around within range; walls, towers, gatehouses before civil buildings, the besieged player before others (`[Catapults] OtherEnemies`). `ShootOnTheWay` (on): moving, manned engines with ammo stop and shoot when a target is in range. | Hook 0x18FE13 fills the search structure 0x60AD660 and jumps to the shot 0x18FFB7; range table 0x2DA8F0; stop routine 0x196FD0 (`SiegeTargeting.cs`) | seen in a test build; U7 did not reproduce it (engines never shot); U17 PASS (stop and shoot: ammo 16 → 3) |
| `ai_siege_harass_together` | – | see AI military | | |
| `ai_siege_tent_retry` | off | aic-tactics `SafeSiegePlacement` (guide only): if an AI siege tent finds no place or is rejected, the builders look for a new one up to three times (placement check like xCara_RaidTentSpawningFixDE). | Hook 0x2B275 in 0x2B080 | U76 PASS |
| `o_siege_tent_range` | off | UCP3 Improved Siegeengines, own implementation: for catapult (190) and trebuchet (191) tents, choose the free tent spot whose distance to the nearest enemy fortification lies between range − `[SiegeTents] RangeBand` and range. | Hook at the tent spot search call 0x113822 (`CALL 0xEB690` in 0x1137C0) | U42 PASS (logic probe) |
| `o_siege_tent_spots_free` | off | UCP3 Improved Siegeengines, own implementation: used tent spots (state 3, never reset by the game) become free when their troop is gone, the 3×3 tiles are empty and no enemy is within `[SiegeTents] EnemyDistance`. | Tent spot list 0x2EA946C, C# in the sim tick | U34 PASS |
| `o_siege_tent_engineers` | off | UCP3 Improved Siegeengines, own implementation: missing engineers per AI tent are sent from idle engineers without troop within `EngineerRadius`; AI engineer troops without a tent are released after `TroopReleaseSeconds`. | Need 0xBCE20 − inside +0x1F6 − underway; order 8 to a free door neighbour; SE `UnassignUnit` | U35 PASS; U64 3/3 |
| `o_siege_tower_dock` | off | UCP3 Improved Siegeengines (docking), own implementation: if `findFreeTileNearby` 0x181E30 (= HD 0x5371F0) finds no place, the tower docks with its corner at a diagonal wall or follows the wall up to `[SiegeTowers] WallSteps` tiles. Since 0.21.1 the transition tower → wall also works over the corner. All towers. | Hook at function start (14 bytes), C# callback via `TURMFN`; hook 0xE0777 in 0xE0770 (direction bits 0x51890D0) | U15 PASS |
| `ai_siege_tower_walls` | off | UCP3 Improved Siegeengines (tower orders), own implementation: a manned AI tower without wall order searches every 2 s the nearest wall of the besieged player (else any enemy) within `SearchRange`, probes up to `Probes` spots and drives there; no progress for 30 s → wall blocked 2 min. Without a wall it drives with the army (`FollowArmy`). No orders while the AI sounds retreat. | C# (`Belagerungstuerme.cs`), target 0x196280, fields as at 0x1602A0. Needs APIShared | U15 PASS (tower docks by itself), U16 PASS (drives 19 tiles to the troops) |
| `o_siege_tower_escort` | off | UCP3 Improved Siegeengines (foot troops on towers), stage 1: ranged units (archers, crossbows, Arab bows, slingers) within `[TowerEscort] Radius` of a moving siege tower (type 58) of the same owner are bound (max `MaxEscorts`), follow it and walk onto the wall after docking. Default AI towers only (`AiOnly`); AI siege guards join (`SiegeTowerCrew`). Visible riding is impossible in DE. | C# in the sim tick, target 0x196280, wall tile +0xA40/+0xA42; since 0.21.1 nearest reachable wall tile within 6 | U58: 5/5 archers on the wall (off: 0); 3/3 runs |
| `o_siege_tower_escort_order` | off | Player button "Escort tower" for selected foot troops: they follow the nearest own siege tower and go onto the wall after docking; press again to release. Needs `o_siege_tower_escort`; single player. | APIShared `TroopActionHud` (`Turmknopf.cs`) | U99: 8/8 runs (0.21.1); 3/3 again with 0.21.3 (docked, escort on the wall) |
| `o_oil_amount` | off | UCP3 Improved Siegeengines (oil amount), own implementation: poured oil strength `[Oil] Strength` (2–5 → 5/13/25/41 fields; vanilla 5). | Hook 0x993A3 in the oil-pot impact 0x99240, data block `OELST` | U54: 17–29 oil fields vs 30–55 vanilla |
| `o_oil_building_damage` | off | UCP3 Improved Siegeengines (oil damage), own implementation: buildings set on fire by oil also lose hit points, at most `[Oil] DamagePercent` per `Window`, never below 1. Walls, gates, towers, keep are never set on fire by the game and stay untouched. | Hooks at both ignite calls 0x9C2BC and 0x9DDF6 (ignite 0xC4D30), damage in the sim tick | seen in an AI battle (mercenary post 500 → 497 → …); no own test (artificial oil pots ignite nothing, also in vanilla) |
| `o_oil_ground_only` | off | UCP3 Improved Siegeengines (oil on ground only), own implementation: an engineer pouring oil (state 0xA) at a wall/building gets the nearest free ground tile on the line as target, else he aborts (pot stays full). All players. | C# in the sim tick (+0xA40/+0xA42) | U41 PASS |

### Tunnelers

| Key | Default | What it does | Technique | Test |
|---|---|---|---|---|
| `ai_raid_tunnelers` | – | see AI military | | |
| `ai_tunnel_meeting` | off | UCP3 Improved Tunnelers (tunnels meet / spread / continue through the breach), own implementation: one meeting point per target player (within `[Tunnels] MeetingDistance`); if it falls, the next one towards the campfire (`NextTowardsCampfire`, `NextRadius`); with `Spread` each tunnel digs to its own tile (`SpreadRadius`); the last search attempt accepts any hit. AI and player. | Hook 0xF17C4 at the hit point of the area search 0xF1400, C# callback `Tunnelziel.Treffer` (`TUNFN`); rejected hits continue at 0xF1626 so the tunnel path 0x196280 stays valid. Needs APIShared | U50 PASS: 3 tunnels → 3 different target tiles; stage 1 (TUN2) is obsolete |
| `o_tunnel_collapse_damage` | off | UCP3 Improved Tunnelers (collapse damages instead of deleting), own implementation: damage `[Tunnels] CollapseDamage` via the game's damage path; gatehouses fall with their partner part, towers become ruins. | Hook 0x12F07B in collapse state 4 of the tunneler function 0x12E400 (instead of 0xC4290/0x71FE0, damage 0x7EB00, continue 0x12F0B9), `TUNNELFN` | U29 PASS |
| `o_tunnel_targets` | off | UCP3 Improved Tunnelers (better targets): the tunnel area search also queues gates 45–48 and towers 74–78 (vanilla only towers 74–76). **Only together with `o_tunnel_collapse_damage`** (else gatehouses are deleted without their partner). Also affects placing the tunnel site. | Hook 0xF16CC in 0xF1400 | U0 bytes; U88 |
| `o_tunnel_cave_in` | off | UCP3 Improved Tunnelers (tunnel falls in from behind / ground back), own implementation: the tunnel collapses from target to entrance (`CaveInSpeed` tiles per tick), raised ground sinks exactly to base height, enemy economy buildings within `CaveInRadius` take `CaveInDamage` once. | Hook 0x185240, `EINFALLFN` | U89 PASS |
| `o_tunnel_under_town` | off | UCP3 Improved Tunnelers (dig under the town), own implementation: the area search passes under ordinary buildings (never under keep, gates, towers, ruins); targets stay walls, gates 45–48, towers 74–78. | Hooks 0xF16B7 (spread) and 0xF15C9 (hit) | U95: 4/4 runs (0.21.1; earlier 1/3 was a test fault); 3/3 again with 0.21.3 |
| `o_tunnel_stop_at_walls` | off | UCP3 Improved Tunnelers (no tunnel under standing fortifications), own implementation: a digging tunnel (state 3) that reaches an enemy wall, gate or tower collapses there if its target is more than `[Tunnels] StopDistance` fields away. | C# in the sim tick | U96 PASS |
| `o_tunneler_stance` | off | UCP3 Improved Tunnelers (stances), own implementation: troops made only of idle tunnelers (state 5/6) of a human attack the nearest enemy within `RadiusDefensive`/`RadiusAggressive` (vanilla 0x12E400 never searches enemies); defensive troops walk back. | SE command `AttackUnit` every `[Tunnelers] Ticks` ticks | U51 PASS |
| `o_tunneler_protect` | off | UCP3 Improved Tunnelers (diggers are left alone), own implementation: tunnelers in state 8 (digging entrance) or 109 (creating entrance) keep full hit points. All players. | +0xA20 = +0xA24 every sim tick. Needs APIShared | U24 PASS |
| `o_tunneler_unpickable` | off | UCP3 Improved Tunnelers, own implementation: a human's tunnelers digging the entrance are deselected and removed from their troop. | C# in the sim tick | U97 PASS |
| `o_tunneler_attack_button` | off | UCP3 Improved Tunnelers, own implementation: a selection of only tunnelers also gets the "Attack here" button. | APIShared `TroopActionHud`; hook 0x906D3 in 0x90510 (data block `ANGRHIER`) | U98 (button only) |
| `o_breach_no_build` | off | UCP3 Improved Tunnelers (breach stays open), own implementation: where a tunneler collapsed, nothing can be built within `[Tunnels] BreachRadius` for `BreachBlockSeconds` (ruins, tunnels, campfire, siege engines excepted). Player and AI. | SE `OnPlacementValidation` at the placement checker 0x77E60 | U39 PASS |

### Units, recruits, combat

| Key | Default | What it does | Technique | Test |
|---|---|---|---|---|
| `o_recruit_stance` | off | UCP3 Smarter Recruits (start stance), own implementation: new combat units of the player get `[Recruits] RangedStance` (Defensive) / `MeleeStance` (Aggressive) once. Plus a "Start stance" button in barracks, mercenary post (`STRUCT_CAMPGROUND`), Bedouin camp, cathedral and engineer guild, cycling Hold → Defensive → Aggressive → as configured until the end of the game. | SE `GameTribeManagerAPI.SetStance` (troop +0x930) in the sim tick; button via APIShared `BuildingPanelSections`. Needs APIShared | U21, U25, U160 PASS; U161 (0.21.3): engineers get the chosen guild stance (20/20), the test recruited no tunnelers, so the tunneler guild is unchecked |
| `o_recruit_run` | off | UCP3 Smarter Recruits (recruits run): recruits with stance Aggressive run to the rally point (archer, spear, mace, knight, monk; Arab bow, slinger, slave already do). Needs a start stance (`o_recruit_stance`). | Run flag +0x916 in rally state 0x69 per sim tick; running frames via hook 0x18411A | U78 PASS |
| `o_recruit_ranged_fight` | off | UCP3 Smarter Recruits (ranged): the player's ranged recruits with stance Defensive/Aggressive stop and shoot on the way to the rally point, then continue; afterwards they still belong to the rally point. | C# in the sim tick | U77 PASS (aborts when a real battle is raging along the way) |
| `o_recruit_fight_through` | off | UCP3 Smarter Recruits (fight through): own melee recruits on the way to the rally point (0x69) with stance Defensive/Aggressive check every 16 instead of 64/128 ticks for enemies and keep fighting on the way back. | `Kampfmarsch.cs`, +0xA94, 0x65 → 0x69 | U47 PASS; vanilla manages the same setup, difference only in reaction time |
| `o_recruit_terrain_speed` | off | UCP3 Smarter Recruits (terrain slows recruits): in rally state 0x69, 26 soldier type functions reset the step time +0x9A2 to +0x9A4 every tick and so erase the terrain brake (0x19B260). Also AI recruits. | 26 write instructions (9 bytes each) → NOP | U55: 10 slowed ticks vs 0 |
| `o_attack_move` | off | UCP3 Attack Move (melee on routes): troops with a shift-click route and stance Defensive/Aggressive check every 16 ticks for enemies; the waypoint counter pauses during combat, afterwards the troop resumes the waypoint. | `Kampfmarsch.cs`, counter +0x56, SE `IssueMoveHereCommand` | U48 PASS (vanilla aborts the route in combat) |
| `o_shift_waypoints` | off | UCP3 Attack Move (fix shift-click waypoints): DE does not reset the point counter 0x7CC6740 at the route end, so the next shift-click replays the old route. | Hook 0x8FCF4 computes the counter from the troop (append / start new route) | U100 PASS |
| `o_rally_buttons` | off | UCP3 Smarter Recruits (rally button): button row "Rally point: 1 2 3 …" in barracks, mercenary post, Bedouin camp, guilds and cathedral; a click acts like the digit key, then click on the map. UI only. | APIShared `BuildingPanelSections`; `EditorDirector.placeBuildingInteraction` (mapper 332+/360+/391+/367–370) | U40 PASS |
| `o_horsearcher_rally_shoot` | off | UCP3 Smarter Recruits: horse archers (type 74) shoot on the way to the rally point. | State 0x69 → 0x65 (target stays the rally point), recruit marker +0x708 = 1 | U32 PASS (600 damage on the way) |
| `u_assassins_resume` | off | Store smarter-pathing (description only): assassins resume their order after a fight, even over a wall. | Hooks 0x196379 in 0x196280, 0x185EC9 in 0x1855A0 | U83 PASS |
| `u_assassins_shortcut` | off | Store smarter-pathing: assassins take the wall route on long walks (from `[Paths] ClimbFromSteps`) when it is at least `ClimbSavingPercent` % shorter. | Hook 0xF4ACF in 0xF4930 | U107 PASS |
| `o_worker_unstuck` | off | Store smarter-pathing: workers that endlessly find no path get free – in the break they pick another target or go to work; on the way to work they are replaced after `WorkerTries` failures. | Hooks 0x185FA8, 0x185714 in 0x1855A0 | U82 PASS |
| `o_path_rebuild_limit` | off | Store smarter-pathing: the full path-network rebuild after a failed path runs at most every `[Paths] RebuildTicks` ticks. | Hook 0xE1BFB in 0xE1640 | U83 PASS |
| `o_increase_path_update_tick_rate` | off | UCP: paths are re-checked every 50 instead of 200 ticks – units notice sooner that a destroyed gate/tower opened the way. | 0xE49D0 (= HD 0x4995E0), value byte 0xE4A09 | not individually verified |
| `o_projectile_modifier` | off | Store projectileModifier (stages 1–3), own implementation: per unit type swap ammunition, volleys (extra projectiles, deterministic offset), AI-only; fire interval in % (`Reload`, `Standing`, `Moving`, `Tower`, `Wall`, 0 = hold fire); cows (`CowAmmo`, `CowVolley`); ammo by target (`AmmoByTarget`). Ranges stay with SE/Tweaker. Rules in `xcara.ucpde.projectiles.txt`. | SE `OnProjectileSpawn`, `CreateProjectile`; reload step +0x69C in reload state 4 (horse archer sub-state +0xA7C) | U70: 95 shots → 183 extra projectiles; U71: reload 45–58 → 134–357 ticks at 300 %; U87 |
| `o_projectile_target_bias` | off | Store Custom Projectiles (target bias), own implementation: `Prefer=<type>:<tiles>` lowers an enemy's distance score by 8 per tile. Needs `o_projectile_modifier`; no effect on catapult/trebuchet. | Hook 0x18F49D in the target search 0x18E9A0 | U87 PASS |

### Walls, gatehouses, keep

| Key | Default | What it does | Technique | Test |
|---|---|---|---|---|
| `o_wall_any_angle` | off | UCP3 Smarter Walls (any angle): walls follow a Bresenham line instead of diagonal-then-straight. Wall and wooden wall only. Set the same for all players in multiplayer. | Hooks 0x6F854 (build loop 0x6F230), 0x7A82C (line check 0x7A3B0), 0x61466 (preview 0x61210); start/end from SE `OnBuildWall` (pre) and 0x60AD484…490 | U68 PASS (real mouse drag not watched) |
| `o_wall_flow` | off | UCP3 Smarter Walls (flow around obstacles), needs `o_wall_any_angle`: a building, rock, tree or intact wall on the line is walked around (`FlowAroundTrees`, `FlowAroundWalls`). Same in multiplayer. | C# A* (`Mauerfluss.cs`), free tiles from 0x7A3B0 | U80 PASS |
| `o_wall_repair_only` | off | UCP3 Smarter Walls (repair only), needs `o_wall_any_angle`: a wall drag starting on an own damaged wall repairs only damaged wall tiles. | Hook 0x941D8 in the preview 0x94120 | U81 PASS |
| `o_wall_repair_keep` | off | UCP3 Smarter Walls: dragging a wall over a damaged crenel repairs the crenel; over a damaged stair restores the step height. Costs, units, path net as vanilla. `KeepStairsLowWall` (wooden wall) untested. AI walls (0x6CB20) unchanged. | Hook 0x6F450 in 0x6F230, crenel branch 0x6F4B7, continue 0x6F53D | U46 PASS |
| `o_wall_over_workers` | off | Store build-over-workers (walls), own implementation: DE removes own peasants/workers under a new wall; here they step aside first. Human players only. | SE `OnBuildWall` (pre) defers the wall, APIShared `UnitRelocationService` moves the units, then 0x6F230 builds with the original values | U90 PASS (0.20.0): wall and control wall built 5/5, the peasants live and stand 1–4 tiles beside the line, relocation counter ≥ 1; off = peasants removed. The older step U59 is superseded (its wall setup was unreliable). 0.21.3: 2/2 again |
| `o_crenel_heights` | off | UCP3 Smarter Walls (crenel height): a new or repaired crenel becomes 8 higher than the highest wall next to it (stairs: upper three steps high crenel). Player wall drag only, not in the editor. | Hook 0x6F4E7 (`Zinnenhoehe.cs`) | U81 PASS |
| `o_wall_paths` | off | UCP3 Smarter Walls (path parts): `NoTowerOneWay`, `NoCrenelToTower`, `NoDiagonalStuck` (see `[WallPaths]`). Same in multiplayer. | Hook 0xD8CA4 at the end of the path-bit computation 0xD86F0 (`Mauerwege.cs`) | U81 PASS |
| `o_crenel_walkable` | off | UCP3 Smarter Walls (crenels walkable), use with `o_wall_paths`: troops walk over raised crenels; who stays there moves to the next wall tile after `WaitSeconds`. Not included: ladders, towers and assassins directly at raised crenels. | Path bits 0xD8870, 0xD8A03 | U81 PASS |
| `o_gatehouse_enemy_routes` | off | UCP3 Gatehouse Fixes: troops never plan a path through an open enemy gate. Captured gates stay vanilla. | Hooks 0x18E455, 0x196679 (calls of the path builder 0xF4930) | U79 PASS |
| `o_gatehouse_reachable_only` | off | UCP3 Gatehouse Fixes: enemies on cut-off ground (plateau, behind water, walled in) no longer close a gate. Drawbridge gates stay vanilla, assassins always count. | SE `OnGatehouseQuery` | U79 PASS |
| `o_gatehouse_centred` | off | UCP3 Gatehouse Fixes: the closing distance is measured from the gatehouse centre instead of its corner. | APIShared `TryGetGatehouseDistanceOrigin`, no own patch | U106 PASS |
| `o_gatehouse_ranged_damage` | off | UCP3 Gatehouse Fixes: units on a large gatehouse (type 45) take `[Gatehouse] RangedDamagePercent` (50) of ranged damage. | SE `OnUnitTakeProjectileDamageEx` | U33 |
| `o_gatehouse_capture_fix` | off | Store gatehouse-capture-fix: capture counts only living, not dying units; the lord gets weight 10 instead of 0 and can capture alone. | Hooks 0xB7549, 0xB7575 in 0xB73D0; SE site 0xB757A untouched | U65: holder changes 11 ticks after the defender dies (vanilla 152); lord part not tested |
| `o_player_keep_rotation` | off | ucp2-legacy keep rotation, own implementation: at game start the player's keep faces the map centre like an AI keep instead of fixed 0xF; falls back to 0xF if the rotated footprint is rejected. Not in the editor. | SE `OnBuildStructure` (pre), rule as 0x77C0 | U56 PASS |

Gate timing (`o_responsivegates`) was removed in 0.11.0; [GatehouseDE](../GatehouseDE) (formerly TorhausDE) handles it via APIShared.

### Outposts

| Key | Default | What it does | Technique | Test |
|---|---|---|---|---|
| `o_outpost_control` | off | UCP3 Outpost Control, own implementation. Stage 1 (all outposts): defender type per culture, defender count 1–8 and interval, wave interval without the 600 minimum, recruit interval, wave growth % (`[Outposts]`, 0 = game). Stage 2: values per outpost in `xcara.ucpde.outposts.txt`, saved in map and savegame. | Hooks 0xAC02D, 0xAC51B, 0xAC8D4, 0xAC805; fields +0x303/+0x2F6 | U49 PASS (3 spearmen, waves 26 → 197 at 50 %); U69 PASS; U162 save round trip |
| `o_outpost_jobs` | off | UCP3 Outpost Control (wave tasks), own implementation: outpost waves split by troop type into groups (fill moat, break wall, fire, flank, hunt lord, firing position, escort, round the castle), pick the next enemy when the target lord is dead, optionally join the AI army (`JoinAi`). Needs `o_outpost_control`. | Hooks 0xACD7E (departure), 0x30B61 (steering per troop) | U84, U85 PASS |
| `o_outpost_wall_guards` | off | UCP3 Outpost Control: foot troops defending an outpost go onto free, reachable walls, towers and gatehouses of the owner within `[Outposts] WallRadius`. | C# in the sim tick | U118 PASS |

### Interface, saves, replays, map tools

| Key | Default | What it does | Technique | Test |
|---|---|---|---|---|
| `o_smooth_zoom` | off | UCP3 Smooth Zoom, own implementation: mouse-wheel zoom towards the mouse, larger zoom level in game (`[Zoom] MaxLevel`), glide time. No simulation change. | Harmony on `PerfectPixelWithZoom` | U30 PASS (zoom 1.0 → 2.0) |
| `o_unique_preview` | off | UCP3 Interface Fixes: after placing a market, barracks, mercenary post, Bedouin camp, engineer or tunneler guild the build tool is dropped. | Hook 0x92224 in placing 0x90CD0 → vanilla branch 0x92287 | U101 PASS |
| `o_fast_placing` | off | UCP2 continuous placing (description only): hold the left button and drag to place more killing pits, woodcutters, good/bad things, mills, water pots, bakeries, hovels. Pause in `[FastPlacing]`. | input-side | U103 PASS |
| `o_shop_autoclick` | off | Idea like the UCP "Auto Clicker" module (description only): after a shift-click on buy, sell or a recruit button the click repeats while shift is held and the mouse stays on the button. | Harmony on `MainViewModel.ButtonBuySell`, `ButtonCreateTroop`, `EngineInterface.GameAction`, `MainControls.Update` | U104 PASS |
| `o_save_recyclebin` | off | UCP3 Autosave (recycle bin part, MIT), own implementation: in the load/save dialog Del moves the selected save/map into `RecycleBin` (timestamp prefix), Ctrl+Z restores the last one, Ctrl+O opens Explorer at the file; final deletion after `[RecycleBin] DaysUntilDelete` (0 = never). Not in multiplayer lists. | Harmony on `HUD_LoadSaveRequester.Update`; own list maintenance (the game's file watcher reports moves as renames) | U53 PASS (key press itself not simulated) |
| `o_autosave_rotation` | off | UCP3 Autosave (MIT), own implementation without game patch: every finished `autosave*` file is copied in turn to `Autosave_Rotation_1..N` (`[Autosave] Count`); the copies appear in the load dialog. | File watcher on the saves folder, 2 s quiet time | U23 PASS (with test files; real single-player autosave name not yet confirmed in game) |
| `o_random_seed` | off | UCP2 `o_seed_modification`, own implementation: logs the random seed of every mission; with `[RandomSeed] Seed` ≠ 0 sets it and rebuilds the random table at the first sim tick. For reproducible games/tests. | Random object 0x856A6D0 (+4 seed, 20 000 numbers from +8), rebuild via 0x8600 (= HD 0x46A760) | U26 PASS |
| `o_recorder` | off | Idea like UCP3 recorder (description only): records every single-player battle (lobby, seed, all player commands with tick, checksums) to `Saves\Recordings` and replays it (`[Recorder] Replay`, or Ctrl+Shift+F9 before the battle start). Own commands are blocked during replay, deviations are reported. Same game and mod state required. Direct plugin buttons are not recorded; no multiplayer. | `Rekorder.cs` | U150–U153 PASS (replay without deviation over 6 checksums) |
| `o_map_screenshot` | off | UCP map-screenshot, own implementation: Ctrl+F11 saves the whole map as one PNG without UI (`[MapScreenshot]`). Single player, editor and pause; the game halts briefly, camera and zoom stay. | Harmony postfix `MainControls.Update` | U130, U132 PASS |
| `o_weather` | off | UCP map-weather, own implementation: rain, snow or dust over the map, display only (`[Weather]`). Speed follows the game speed; not in the editor. | `Wetter.cs` | U131 PASS |
| `o_map_bans` | off | Store scenario-settings-fix (description only): bans set in the map editor (troops, weapons, trade goods) also apply in skirmish and multiplayer, in addition to lobby bans; fletchers/pole turners switch to the allowed weapon; AI does not recruit banned troops (`[MapBans] AiRespectsBans`). Same setting for all in multiplayer. | Hooks 0x94B15, 0x96E6E in 0x94350 and 0x40B84 in 0x40740 | U140–U142 PASS |

### Map editor

All editor functions are UI-only and are tested in the real map editor by UcpAbnahme (U120–U126 PASS); shortcuts cannot be
simulated, so the tests set the switches directly.

| Key | Default | What it does | Technique |
|---|---|---|---|
| `o_editor_tools` | off | UCP3 Map Editor Improvements (parts): Ctrl+Shift+F foam, +1…4 shrubs 1B–1E, +P gravel, +T stones (tools DE has in code but without a button); `[Editor] LockMap` locks the map on save. | `EditorDirector.mapEditorInteraction`; Harmony prefix `SaveSaveGameOrMap` |
| `o_editor_counts` | off | Small text box with plants, rocks, units+animals, herds+troops and buildings against the game limits, plus per plant/animal kind. Ctrl+Shift+I toggles. Read-only. | Harmony postfix `EditorDirector.Update` |
| `o_editor_plants` | off | Ctrl+Shift+B tree growth (as game, by brush size, random, felled, felled random), +A tree kind (as chosen, apple, random), +S mixed shrub colours; `[Editor] FelledTrunks`. | Script Extender events |
| `o_editor_herds` | off | Ctrl+Shift+H: herd size by brush size (2 × brush − 1 animals). | Hook 0x11E415 (herd size in EBX) |
| `o_editor_eraser` | off | Ctrl+Shift+R: the eraser removes everything or only animals, units, buildings and walls, plants or rocks. ("buildings only" limited: the game's eraser does not delete the test hovel either.) U124 (0.21.3): animals, units, rocks and plants filters correct; the hovel stays in every mode. | Hooks in the eraser 0x62AB0 |
| `o_editor_autosave` | off | UCP3 Autosave (editor part): a loaded or saved map is backed up every `[Autosave] EditorMinutes` as `<name>_autosave.map` when changed; the backup disappears after an own save. Own maps are never overwritten or deleted. | Harmony on `loadMapIntoEditor`, `createNewMap`, `SaveSaveGameOrMap`, `EngineInterface.PlaceMapperItem` |

### Notes on combinations and overlaps

- Use only one of `ai_housing_build` and `ai_housing_campfire`.
- `ai_improved_resource_purchase` skips the code the three `ai_resources_rebuy_*` change.
- Requires another function: `o_tunnel_targets` → `o_tunnel_collapse_damage`; `o_wall_flow`, `o_wall_repair_only` →
  `o_wall_any_angle`; `o_crenel_walkable` → with `o_wall_paths`; `o_recruit_run` → `o_recruit_stance`;
  `o_projectile_target_bias` → `o_projectile_modifier`; `o_siege_tower_escort_order` → `o_siege_tower_escort`;
  `o_outpost_jobs` → `o_outpost_control`; `ai_attackwave` rounds → `ai_wall_assault` (warning in the log otherwise).
- Use the [Crusader DE Tweaker](https://github.com/Ensrick/crusader-de-tweaker) for values; UcpDE leaves them out:
  free market place (`[STRUCT_TRADEPOST] WoodCost = 0`, formerly `o_freetrader`), start troops (`Skirmish Starting Troops`),
  running units for everyone (`Running = "always"`; `ai_running_units` only adds running per AI lord), health, damage, speed, range.
  The Tweaker's `[Peasant Spawning]` values and `o_shfy_peasantspawnrate` change the same thing in different ways - use one of them.
- `ai_repair` only repairs above `[AiRepair] MinGold` (2000). With 2000 start gold the AI is soon below that; lower the value
  if it should repair earlier.
- **BugfixesAndQoL and Pathfinding (Serpens66)** do several of the same things. Tested together (BugfixesAndQoL 1.0.246, Pathfinding 0.1.17, APIShared 0.84.1, four AI lords, spectator): 5 game minutes with the defaults and 30 with nearly everything on, no exceptions from UcpDE, no crash. With the defaults `ai_demolish_eco`, `ai_access` and `ai_rebuild` stay off; the effect of each function in that mix was not checked. Where both use the
  same place in the game, the one that comes second leaves that single function off (message in the log): `ai_demolish_eco`,
  `ai_demolish_walls`, `ai_access`, `ai_rebuild` (on by default), `ai_keep_stores`, `ai_defense`, `ai_attackwave`,
  `ai_improved_resource_purchase`, `o_gatehouse_capture_fix`, `o_firemen_spread`, `ai_running_units`, `u_assassins_shortcut`.
  Use only one of the two for: `o_gatehouse_enemy_routes`, `o_gatehouse_reachable_only`, `o_gatehouse_centred`, `o_shift_waypoints`,
  `u_assassins_resume`, `o_recruit_run`, `o_recruit_terrain_speed`, `o_moat_first_reservation`, `o_crenel_heights`, `o_crenel_walkable`,
  `o_fast_placing`, `o_ally_deliveries`, `o_farm_soil_red`, `ai_engineer_count`, `o_siege_tent_engineers`.
- Removed in 0.22.0: `ai_patrol_ring` (troops never reached a ring point), `ai_siege_costs`, `o_wall_repair_people` and
  `o_recorder_diagnose` (never proven in the game), `ai_siege_tent_check` (the game checks this itself), `o_freetrader` (Tweaker),
  the per-mode tables of `o_start_resources` (no effect in DE). Old cfg entries of these keys are ignored.
- Moved out of UcpDE: spearmen/laddermen damage tables (`u_spearmen`, `u_laddermen`) and running (`run_*`) → RebalanceDE /
  the Tweaker; gate timing (`o_responsivegates`) → GatehouseDE; AI hop farm counting → BienenstockDE
  (`KI.HopfenZaehltAlsFarm`, same counting function 0xB81A0). Old cfg entries of these keys are ignored.
- Removed: `u_spearmen_run` (hit the monk function, not the spearman), `ai_siege_guard_spread` (game redirects single
  orders), `o_gamespeed` (Script Extender `MaxGameSpeed`), `o_lobby_load` (DE shows the button itself).
- DE's own skirmish options "Improved spearmen/laddermen" (flags 0x87EE304 / 0x87EE300) stack with RebalanceDE's values –
  use one of them.
- Coexistence: reads KiAngriffDE's saving lock (`Plugin.Sparsperre`) and profiles by reflection and never touches its
  counter mode 1; keeps xCara_NearestRaidTargetDE's raid marker in sync; `ai_running_units` hooks behind the Tweaker's site.

## Settings

File `BepInEx\config\xcara.ucpde.cfg`. Section `[Functions]` holds the 144 on/off keys above. The option sections below
are generally created when the corresponding function is switched on (the module binds them when it starts), so they may
be missing from the file until then. A cfg file of UcpDE 0.21 or older
(German names) is converted at the first start; the old file is kept as `xcara.ucpde.cfg.german.bak`. The text files still accept the old
German file and field names.

| Section | Key | Default | Meaning |
|---|---|---|---|
| `AiRepair` | `IntervalSeconds` | 60 | `ai_repair`: at most one repair per AI in this time (game seconds) |
| | `DamagePercent` | 20 | repair from this damage |
| | `MinGold` | 2000 | only if the AI has more gold |
| | `EnemyDistance` | 15 | no repair if an enemy unit is closer (fields) |
| | `CostsGold` | true | also pay the gold share of the build cost |
| | `BuyMissing` | true | buy missing wood/stone at the market |
| | `Log` | true | log repairs (max 300 lines) |
| `BetterPurchase` | `MinGold` | 200 | `ai_improved_resource_purchase`: only with at least this much gold |
| | `BuyBelow` | 0.5 | restock when stock < value × consuming workshops |
| | `FillUpTo` | 0.8 | fill up to value × workshops (rounded) |
| | `FlourFactorWithMill` | 0.5 | flour factor if the AI has a mill |
| | `WheatHopsFactor` | 1.5 | factor for wheat and hops |
| | `MillCountsAs` | 3 | a mill counts as this many workshops for wheat |
| | `AleWithoutBrewery` | true | buy ale for inns only without brewery |
| | `IntervalSeconds` | 2 | check interval per AI |
| | `Log` | true | log every wish amount (max 300 lines) |
| `OxTethers` | `MaxTethers` | 100 | `ai_ox_tethers_dynamic`: max tethers per AI (0–1000) |
| | `MinUpperLimit` | 9 | tethers allowed even with few quarries |
| | `TethersPerQuarryTotal` | 3 | otherwise at most quarries × this (the larger value counts) |
| | `MinPerQuarry` | 1 | tethers each quarry gets first |
| | `MaxPerQuarry` | 6 | max tethers at one quarry |
| | `StoneLoadThreshold` | 20 | extra tether when stored stone per tether exceeds this (vanilla 20) |
| | `DecisionLog` | false | log "new tether" decisions |
| | `NoFirstTether` | false | no tether right away with a new quarry |
| `Catapults` | `OtherEnemies` | true | `ai_catapult_targets`: also shoot other enemies (besieged player first while his lord lives) |
| | `ShootOnTheWay` | true | moving manned engines with ammo stop and shoot when a target is in range |
| | `TargetLog` | false | log new targets |
| `StartResources` | `ExtraGoods_Player` | "" | extra goods for the local human, booked 1 s after start |
| `Stable` | `ReleaseSeconds` | 90 | `o_stable_rework`: knight returns his slot after this many game seconds (0 = at once) |
| | `Log` | true | log releases |
| `SiegeTowers` | `SearchRange` | 80 | `ai_siege_tower_walls`: search radius per axis (tiles) |
| | `Probes` | 24 | wall spots probed per search |
| | `FollowArmy` | true | without a wall, drive to the centre of the AI's attack troops |
| | `WallSteps` | 4 | `o_siege_tower_dock`: tiles to follow the wall |
| | `Log` | false | log docking spots and orders |
| `Repair` | `CostsGold` | true | `o_repair_all_buildings`: also pay gold |
| | `Log` | false | log repairs |
| `Firemen` | `PenaltyPerFireman` | 12 | `o_firemen_spread`: extra tiles per fireman already heading to a fire |
| | `MaxDetour` | 40 | fires at most this much farther than the nearest |
| | `Log` | false | log redirected firemen |
| `Recruits` | `RangedStance` | Defensive | `o_recruit_stance`: Hold, Defensive, Aggressive or Game (unchanged) |
| | `MeleeStance` | Aggressive | same for melee |
| | `Log` | false | log stances |
| `AllyDeliveries` | `DeliveryTax` | 0 | `o_ally_deliveries`: % lost per repetition (first delivery tax-free) |
| | `Log` | false | log deliveries |
| `Autosave` | `Count` | 5 | `o_autosave_rotation`: rotating copies (1–20) |
| | `Log` | true | log copies |
| | `EditorMinutes` | 5 | `o_editor_autosave`: backup interval (1–60 min) |
| `RandomSeed` | `Seed` | 0 | `o_random_seed`: fixed seed (0 = game) |
| `Tunnels` | `CollapseDamage` | 2500 | `o_tunnel_collapse_damage`: damage (large gatehouse has 2000 HP) |
| | `CollapseLog` | false | log collapses |
| | `BreachBlockSeconds` | 120 | `o_breach_no_build`: no-build time |
| | `BreachRadius` | 3 | no-build radius (tiles) |
| | `BreachLog` | false | log breaches |
| | `CaveInSpeed` | 2 | `o_tunnel_cave_in`: tiles per sim tick (1–100) |
| | `CaveInRadius` | 2 | damage radius for enemy economy buildings (0–8) |
| | `CaveInDamage` | 60 | damage per building, once per tunnel |
| | `CaveInLog` | false | log |
| | `StopDistance` | 4 | `o_tunnel_stop_at_walls`: target this close may be reached under the fortification (0–20) |
| | `MeetingLog` | true | `ai_tunnel_meeting`: log meeting points |
| | `NextTowardsCampfire` | true | next meeting point towards the campfire when one falls |
| | `NextRadius` | 12 | search radius for the next fortification |
| | `Spread` | true | each tunnel gets its own tile |
| | `SpreadRadius` | 3 | radius for free tiles (0–8) |
| | `MeetingDistance` | 80 | meeting point only within this distance per axis (10–200) |
| `Tunnelers` | `Ticks` | 16 | `o_tunneler_stance`: ticks between enemy searches (4–128) |
| | `RadiusDefensive` | 5 | search radius stance Defensive |
| | `RadiusAggressive` | 25 | search radius stance Aggressive |
| | `Log` | false | log attacks |
| `Zoom` | `MaxLevel` | 4 | `o_smooth_zoom`: 3 = 100 % (game), 3.5 = 150 %, 4 = 200 %, 4.5 = 300 %, 5 = 400 % |
| | `GlideSeconds` | 0.2 | glide time (s) |
| | `ToCursor` | true | zoom keeps the point under the cursor |
| `Tannery` | `CarcassesPerTannery` | 2 | `o_tannery_meat`: carcasses per tannery |
| | `Log` | false | log |
| `Doors` | `Pocket` | true | `o_doors_relocate` stage B |
| | `Log` | false | log moved doors |
| `SiegeTents` | `RangeBand` | 12 | `o_siege_tent_range`: distance band below range |
| | `RangeLog` | false | log |
| | `EnemyDistance` | 15 | `o_siege_tent_spots_free`: no enemy closer |
| | `Log` | false | log freed spots |
| | `EngineerRadius` | 40 | `o_siege_tent_engineers`: fetch radius |
| | `EngineerLog` | false | log |
| | `TroopReleaseSeconds` | 60 | release AI engineer troops without tent |
| | `RetryEnemyDistance` | 8 | `ai_siege_tent_retry`: min distance of a new spot to enemies (0–40) |
| | `RetryLog` | true | log |
| `Oil` | `Strength` | 4 | `o_oil_amount` (2–5) |
| | `DamagePercent` | 33 | `o_oil_building_damage`: max % HP per window (1–100) |
| | `Window` | 300 | window in sim ticks (20–5000) |
| | `Log` | false | `o_oil_ground_only` / `o_oil_building_damage` logging (two entries share this key) |
| `Gatehouse` | `RangedDamagePercent` | 50 | `o_gatehouse_ranged_damage` (game 100) |
| `Walls` | `KeepCrenel` | true | `o_wall_repair_keep`: crenel stays crenel |
| | `KeepStairs` | true | stair keeps its height |
| | `KeepStairsLowWall` | true | also with the wooden wall (untested) |
| | `FlowAroundTrees` | true | `o_wall_flow`: walls go around trees |
| | `FlowAroundWalls` | true | around intact walls, stairs, crenels |
| | `Log` | false | log repairs |
| `WallPaths` | `NoTowerOneWay` | true | `o_wall_paths`: no one-way paths from tower tiles to the ground |
| | `NoCrenelToTower` | true | no direct step from crenels into tower/keep/gatehouse |
| | `NoDiagonalStuck` | true | no sticking at the corner of two low diagonal walls at a stair |
| | `CrenelOnlyAtWall` | true | with `o_crenel_walkable`: raised crenel walkable only while it touches a walkable wall |
| | `WaitSeconds` | 10 | `o_crenel_walkable`: max standing time on a raised crenel |
| `MoatRepair` | `QuietSeconds` | 30 | `ai_moat_repair`: quiet time before filled-in moat is planned again (5–600 game seconds) |
| | `Log` | true | log moat tiles planned again |
| `WallWorkers` | `Log` | false | `o_wall_over_workers` |
| `Outposts` | `DefenderType_European` | 0 | `o_outpost_control`: unit type (0 = game: archer 22) |
| | `DefenderType_Arabian` | 0 | (0 = Arab bow 70) |
| | `DefenderType_Bedouin` | 0 | (0 = skirmisher 82) |
| | `DefenderCount` | 0 | defenders per outpost (0 = game 6–7; 1–8) |
| | `DefenderTicks` | 0 | ticks between new defenders (0 = 1200) |
| | `WaveInterval` | 0 | ticks between waves (0 = game: 2000, shrinking, min 600) |
| | `RecruitTicks` | 0 | ticks between recruits of a wave |
| | `WaveGrowthPercent` | 0 | each wave this % larger |
| | `WallRadius` | 16 | `o_outpost_wall_guards`: search radius (4–30) |
| `OutpostWaves` | `Tasks` | true | `o_outpost_jobs`: waves split into task groups |
| | `NextEnemy` | true | pick the next enemy when the target lord is dead |
| | `JoinAi` | false | waves of an AI outpost join its army |
| | `MinGroup` | 3 | smallest split group (1–20) |
| | `FireDistance` | 14 | firing position in front of the outermost fortification (6–30) |
| | `FireTime` | 2400 | ticks the firing position is held |
| | `Share_Slaves` 50, `Share_Spearmen` 40, `Share_Macemen` 40, `Share_Swordsmen` 60, `Share_ArabSwordsmen` 60, `Share_Knights` 50, `Share_Archers` 60, `Share_Crossbowmen` 100, `Share_ArabArchers` 60, `Share_Slingers` 40 | see key | % of a troop type for its first task, the rest for the second (slaves dig/fire, spear dig/escort, mace flank, sword and Arab sword wall/escort, knight lord/round, bows fire/escort, crossbow fire, slinger flank/fire) |
| `Paths` | `WorkerBreak` | true | `o_worker_unstuck`: break part |
| | `ReplaceWorkers` | true | replace stuck workers on the way to work |
| | `WorkerTries` | 5 | failures before replacement (1–50) |
| | `RebuildTicks` | 200 | `o_path_rebuild_limit` (10–5000) |
| | `ClimbFromSteps` | 30 | `u_assassins_shortcut`: shorter walks always on foot |
| | `ClimbSavingPercent` | 25 | wall route must be this % shorter |
| | `Log` | false | log |
| `TowerEscort` | `Radius` | 3 | `o_siege_tower_escort`: binding radius (1–10) |
| | `MaxEscorts` | 9 | max escorts per tower (1–20) |
| | `AiOnly` | true | only AI towers |
| | `Log` | false | log |
| `AiAllyGoods` | `Interval` 1200, `MinKeep` 20, `SharePercent` 30, `GoldThreshold` 300, `GoldKeep` 1000, `GoldSharePercent` 25, `Log` true | see key | `o_ai_ally_goods`: ticks between helps to the same AI; amount the giver always keeps; max % of stock per help; threatened AI below this gold gets gold; gold the giver keeps; max % of gold above that |
| `AllyRelief` | `Threshold` 100, `MinTroops` 10, `CalmTicks` 1200, `MinTicks` 2400, `MaxTicks` 24000, `PauseTicks` 4800, `Log` true | see key | `o_ai_ally_relief`: threat value (+0x38E0); min attack troops of the helper; calm time before going home; min/max duration; pause afterwards (40 ticks = 1 s) |
| `CastleDefenders` | `InitialRole` | "" | `ai_defender_behaviour`: e.g. `Pikeman=dig, Spearman=defend` (native, defend, dig) |
| | `Movement` | "" | e.g. `Spearman=hold, Archer=patrol` (native, hold, patrol) |
| `RunningUnits` | `AiDefault` | "" | `ai_running_units`: running units for AIs without own value (Macemen, Spearmen, Slingers, Slaves) |
| `MapBans` | `AiRespectsBans` | true | `o_map_bans`: AI also respects map bans |
| `FastPlacing` | `PauseMs` | 100 | `o_fast_placing`: min time between two buildings (25–2000) |
| `AutoClick` | `StartMs` | 500 | `o_shop_autoclick`: hold time before repeating (200–3000) |
| | `RepeatMs` | 200 | repeat interval (50–2000) |
| `RecycleBin` | `DaysUntilDelete` | 0 | `o_save_recyclebin`: delete older files at game start (0 = never) |
| `Recorder` | `Record` | true | `o_recorder`: record every single-player battle |
| | `MaxRecordings` | 20 | recordings kept (renamed files always kept) |
| | `ChecksumTicks` | 1000 | checksum interval (800 ticks = 1 month) |
| | `Replay` | "" | empty = play normally; `latest` = replay the latest; or a file name |
| `MapScreenshot` | `Key` | F11 | `o_map_screenshot`: key, together with Ctrl |
| | `Folder` | "" | target folder; empty = Pictures\SHC_DE |
| | `Scale` | 0.5 | 1 = 64 px per field (0.1–1) |
| | `MaxMegapixels` | 100 | upper limit (2–400) |
| `Weather` | `Type` | changing | `o_weather`: off, rain, snow, dust, changing |
| | `Strength` | 50 | particles 1–100 |
| | `Duration` | 180 | seconds per weather at speed 40 (0 = permanent) |
| | `Pause` | 120 | clear seconds between two weathers |
| `Editor` | `ShowBox` | true | `o_editor_counts`: show the box |
| | `BoxX`, `BoxY` | 12, 110 | box position (px) |
| | `FelledTrunks` | 0 | `o_editor_plants`: trunks of a felled tree (0 = by size) |
| | `LockMap` | false | `o_editor_tools`: lock map on save |

### Section `[AiTactics]` (defaults for the per-AI `aictactics` fields)

Each value applies to every AI whose `.lordjson` has no own field of that name.

| Key | Default | Used by | Meaning |
|---|---|---|---|
| `TestBlock` | "" | all | tests only: content of an `aictactics` block for AIs without own block |
| `TestPlayers` | "" | all | tests only: player slots for `TestBlock` (e.g. `1,3`) |
| `AttackTargetPolicy` | Inherit | `ai_target_choice` | Inherit, LowestPopulation, FewestTroops, LowestCombatPower, Random, LastAggressor |
| `UntilDefeated` | false | `ai_target_choice` | keep the target until defeated |
| `AttackActivation` | Immediate | `ai_target_choice` | Immediate or AfterProvocation |
| `ThreatPower` | 100 | `ai_target_choice` | enemy combat value near the castle that counts as attack |
| `CombatTicks` | 200 | `ai_target_choice` | or this many ticks of combat |
| `LossPower` | 100 | `ai_target_choice` | or this much lost own combat value |
| `WindowTicks` | 800 | `ai_target_choice` | how long someone counts as last aggressor |
| `RaidEnemyScope` | PrimeTarget | `ai_target_choice` | PrimeTarget or AnyEnemy |
| `AttackWave` | 7 | `ai_attackwave` | of this many target choices 4 walls, 2 towers/gates, rest buildings (`BuildingParts` of an AI wins) |
| `CrossFords` | true | `ai_wall_assault` | distances over fords |
| `LordHuntRetarget` | true | `ai_lord_hunt` | attack the hiding ally's castle |
| `LordHuntShare` | 0 | `ai_lord_hunt` | % of troops hunting the lord (0 = off) |
| `LordHuntSplitShare` | 50 | `ai_lord_hunt` | % of the main army attacking the abandoned home castle |
| `LordHuntSiege` | HidingCastle | `ai_lord_hunt` | HidingCastle or HomeCastle gets the full siege |
| `LordHuntBreachBuildings` | false | `ai_lord_hunt` | building share keeps attacking buildings after the breach |
| `CoordinatedSiegeHarassment` | true | `ai_siege_harass_together` | engines gather and attack together |
| `SiegeHarassMinEngines` | 3 | `ai_siege_harass_together` | engines needed at the waiting spot (0–20) |
| `SiegeScreen` | EngineApproach | `ai_siege_screen` | EngineApproach or Native |
| `SiegeScreenForward` | 4 | `ai_siege_screen` | tiles in front of the engine (0–10) |
| `SiegeScreenExtraGroups` | 0 | `ai_siege_screen` | extra guard troops split off (0–6) |
| `DefenceDistances` | true | `ai_rally_distance` | keep away from manned walls and towers |
| `PatrolMinSize` | 4 | `ai_siege_screen` | smallest remaining troop when splitting |
| `SiegeTowerCrew` | true | `o_siege_tower_escort` | AI siege guard escorts towers |
| `AllyGoods` | true | `o_ai_ally_goods` | this AI trades goods/gold with AI allies |
| `AllyGoldKeep` | -1 | `o_ai_ally_goods` | gold the giver keeps (-1 = `[AiAllyGoods] GoldKeep`) |
| `AllyRecruitGoldBuffer` | 300 | `o_ai_ally_goods` | threatened AI supported up to its recruit gold threshold plus this |
| `AllyGoldSharePercent` | 25 | `o_ai_ally_goods` | % of gold above `AllyGoldKeep` added to a goods help |
| `AllyMonthlyGivePercent` | 30 | `o_ai_ally_goods` | % of each good given per month |
| `AllyRelief` | true | `o_ai_ally_relief` | this AI helps threatened AI allies |
| `AllyArmySharePercent` | 75 | `o_ai_ally_relief` | % of the idle army sent (100 = whole army as in the game) |
| `AllyReliefGates` | false | `o_ai_ally_relief` | keep a gate open for the help |
| `AllyReliefTopUp` | true | `o_ai_ally_relief` | new recruits top up the help |
| `AllyReliefKeep` | false | `o_ai_ally_relief` | help stands on the keep instead of in front |
| `AllyReliefMinMonths` | 0 | `o_ai_ally_relief` | min duration (-1 = `MinTicks`) |
| `AllyReliefMaxMonths` | 12 | `o_ai_ally_relief` | max duration |
| `AllyReliefPauseMonths` | 3 | `o_ai_ally_relief` | pause afterwards |
| `AllyReliefEnds` | Threatened,WaveReady,AllyCalm | `o_ai_ally_relief` | what brings the help home |

Further `aictactics` fields without a cfg default (per AI only): `BuildingParts` (`ai_wall_assault`), the recruit fields of
`ai_recruit_policy`, `RaidTargetPolicy`/`RaidFocus`/`RaidRiskTolerance`/`RaidGroupCount`/`RaidMinGroupSize`, the `Max*`
goods of `ai_storage_max`, `InitialRole_<Type>`/`Movement_<Type>`, `RunningUnits_<Type>`, and `AIOxTethers_Logic`,
`DisableInitialOxTether`, `MaxOxTethers`, `DynamicMaxOxTethers`, `MinimumOxTethersPerQuarry`, `MaximumOxTethersPerQuarry`,
`ThresholdStoneLoad` (per-AI ox tethers, untested).

## Dependencies

- Stronghold Crusader: Definitive Edition 2.8.0.2 (build 24816905). The byte check protects against other builds.
- BepInEx 5, Script Extender (SHCDESE) 2.14 or newer (`info.json`), in use with 2.15.2.
- **APIShared (`APIShared_Serp`) 0.84.1 or newer, required** since 0.22.0 (if it is
  missing, the Script Extender shows a warning window at the start and UcpDE is not loaded). The public release **0.84.1** has everything except
  `AiRaidAdmission` and `UnitRelocationService`: with it `ai_raid_tunnelers` and `o_wall_over_workers` stay off and `o_doors_relocate`
  works without its stage B (`Pocket`); each case is a warning in the log. A newer APIShared switches them on automatically.
- Other plugins: none required. Aware of KiAngriffDE, xCara_NearestRaidTargetDE, RebalanceDE / the Tweaker,
  GatehouseDE, BienenstockDE (see notes above).

## Building

```
dotnet build -c Release
```

from this folder. `Directory.Build.props` in the repo root provides `GameDir`, `ApiSharedDir` and `XCaraBuildRoot`. Output:
`<XCaraBuildRoot>\UcpDE\bin\Release\net481\` with `UcpDE.dll`, `patches.json`, `info.json`. References: BepInEx, 0Harmony,
Assembly-CSharp, UnityEngine modules, Noesis.NoesisGUI, SHCDESE, R3, System.Memory and `APIShared.dll` from `ApiSharedDir`.
To build against an APIShared staging build use `/p:ApiSharedDir=...`.

Install: copy `UcpDE.dll`, `patches.json` and `info.json` to `BepInEx\plugins\UcpDE\`. `patches.json` must lie next to the
DLL, otherwise nothing is applied (`patches.json is missing` in the log).

## Testing

- **UcpAbnahme** (private acceptance plugin): automated in-game steps U0–U183 via APIShared
  Automation; U0 checks every function's bytes in memory (`neu` when on, `orig` when off). Most other steps set up a
  scenario, check the effect with the function on, and are run again with it off (`[Abnahme] Revert` or cfg) as
  counter-check. Results per function are in the tables above.
- 0.23.2 only changes `ai_raid_targets`: it reads at most 100 entries of the enemy's building list (before 200; the game never stores more
  than 100, so nothing changes in play). U115 with the function on, 0.23.2 and 0.23.1, six runs each with about 30 other mods: the raid
  group got a near target and was split in all 7 runs in which a building was reachable (in one of them it already had that target, which
  the step counts as failed). In the other 5 runs no building was reachable, so the step could not pass. Off: passed. The long battles
  below ran with 0.23.1 and 0.23.0.
- 0.23.2 installed like a player does it: the release ZIP unzipped into `BepInEx\plugins\`, next to only the Script Extender 2.15.2
  and APIShared 0.84.1 (built from the release tag). First start with no settings file: the file was created, 11 of 144 functions
  active, 20 game minutes, four AIs, no error. Then 12 more functions switched on in that file (the five AI options,
  `ai_raid_targets`, `ai_raid_tunnelers`, `o_wall_over_workers`, `o_doors_relocate`, `o_smooth_zoom`, `o_autosave_rotation`,
  `o_attack_move`): the two functions that need a newer APIShared stayed off with a warning, `o_doors_relocate` ran without its
  pocket part, 21 functions active, 20 game minutes, four AIs, no UcpDE error and no crash.
- 0.23.1 together with about 30 other mods and a development build of APIShared (0.94.1): the 11 default functions, the five new AI
  options, `ai_raid_tunnelers`, `o_wall_over_workers` and `o_doors_relocate`, 60 game minutes, four AIs, no UcpDE error and no crash.
  Step tests in the same setup: U11, U37, U57, U90, U114, U180–U183 PASS with the function on (U11, U57, U90 and U183 also off). U183
  failed once because enemies stood at the keep, where the function waits on purpose; alone it passed. The missing-guild case of
  `ai_raid_tunnelers` is not covered by a test. With APIShared 0.84.1 (built from the release tag) 0.23.1 ran 5 game minutes without
  UcpDE errors; the first two functions stayed off as intended.
- 0.23.0 with only the Script Extender 2.15.2, APIShared 0.84.1 and UcpDE: the 11 default functions plus the five new AI options
  (`ai_sortie_groups_protect`, `ai_breach_orders`, `ai_idle_attackers`, `ai_ladder_retry`, `ai_moat_repair`), 60 game minutes, four AIs,
  no UcpDE error and no crash. `ai_idle_attackers` gave orders 19 times, for three of the four AIs, every unit got a reachable target.
- 0.22.0 with only the Script Extender 2.15.2, APIShared 0.84.1 (built from the release tag) and UcpDE: defaults only (10 functions) and
  133 functions at once, 30 game minutes, four AIs, no error and no crash. Together with about 30 other mods: U0 (all bytes) PASS,
  apart from `ai_breach_orders` next to SHCDE Fixes (solved in 0.23.0); U8, U9, U37, U90, U94 PASS.
- U57 (doors out of walled-in pockets) is unreliable: 1 of 4 runs passed, 0.21.3 behaves the same.
- Stability runs: 30 game minutes with 142 of the then 145 functions on, four AIs, no crash and no error message; also 30 minutes
  with defaults only (0.21.0/0.21.1). Hook safety of all code caves is checked by an internal jump-test script.
- AI tactics comparison (0.21.3): per option 4 games Fertility 2v2, fixed start positions, 45 min. None of the options
  `ai_siege_harass_together`, `ai_siege_screen`, `ai_rally_distance`, `ai_raid_targets` etc. harmed
  measurably; all differences lie within the control games. Earlier statements ("makes the Wazir weaker", 0.20.0/0.21.0)
  were based on random start positions and are obsolete.
- Not tested: trebuchet shots. See also "Before you play".

## Status and open points

- In daily use; the eleven default functions are the original UCP AI fixes. Everything added since 0.5.0 is off by default.
- **Untested:** `[Walls] KeepStairsLowWall`, effect of per-AI `AIOxTethers_*` (U94 only checks that they are read), start stance of
  tunnelers (engineers are confirmed), savegame storage of `o_ally_deliveries` rules beyond U162.
- **Limited:** `ai_catapult_targets` (U7 not reproduced with the final plugin), `ai_tunnel_meeting` (current stage
  confirmed only in the artificial U50 setup), `o_ai_ally_relief` (army marching not seen), `ai_raid_tunnelers` (no vanilla
  or own lord has tunnelers in `harrasment_troops`).
- Open ideas: catapults' order state after stopping; foot troops riding on towers; outpost values editable in the editor.
- `ai_raid_tunnelers`: hook 0x40BF3 can go for good once the minimum APIShared version covers the missing-guild case itself.

## License

GNU General Public License v3.0, see [LICENSE](LICENSE).

## Credits

UcpDE exists because of the people who built the original patches and modules for Stronghold Crusader HD. Thank you!
If you play the HD version, get the originals from the
[Unofficial Crusader Patch 3](https://github.com/UnofficialCrusaderPatch/UnofficialCrusaderPatch3).

| Original | Authors | In UcpDE |
|---|---|---|
| **UcpDE**, the port to the Definitive Edition | **xCara** (UCP team) | everything here |
| [Unofficial Crusader Patch 2](https://github.com/UnofficialCrusaderPatch/UnofficialCrusaderPatch2) (MIT, Copyright (c) 2018 Torsten "Nere/Showdown" Strunck) and `ucp2-legacy` | UCP team | AI fixes, Strongholdify and the other legacy options |
| [AIC Tactics](https://github.com/UnofficialCrusaderPatch/extension-aic-tactics) (GPL-3.0) | Krarilotus, Monsterfish (Lord Hunt, Smarter Patrols, Ally Support), gynt | AI recruiting, raids, sieges, lord hunt, ally help |
| [Improved Siegeengines](https://github.com/Monsterfisch/ImprovedSiegeengines), [Improved Tunnelers](https://github.com/Monsterfisch/ImprovedTunnelers), [Smarter Buildings](https://github.com/Monsterfisch/smarter-buildings), [Smarter Walls](https://github.com/Monsterfisch/SmarterWalls), [Smarter Gatehouses](https://github.com/Monsterfisch/SmarterGatehouses), [Smarter Pathing](https://github.com/Monsterfisch/SmarterPathing), [Smarter Recruits](https://github.com/Monsterfisch/smarter-recruits), [Outpost Control](https://github.com/Monsterfisch/OutpostControl), [Attack Move](https://github.com/Monsterfisch/AttackMove), [Map Editor Improvements](https://github.com/Monsterfisch/MapEditorImprovements), [Smooth Zoom](https://github.com/Monsterfisch/SmoothZoom), [Autosave](https://github.com/Monsterfisch/Stronghold_Crusader_Autosave) | Monsterfish, Krarilotus | siege engines, tunnelers, walls, gates, recruits, outposts, editor, zoom, recycle bin |
| [ucp3-fixes](https://github.com/Krarilotus/ucp3-fixes) (AIV Troop Behaviour, Build over Workers and the fix modules; GPL-3.0) | Krarilotus, Daniel Fleger (Samurai), Monsterfish, UCP contributors | castle defenders, walls over workers, gate capture, hunters, map bans, workers |
| [ai-ox-tethers](https://github.com/gynt/ucp-extension-ai-ox-tethers), [citizens](https://github.com/gynt/ucp-extension-citizens) (GPL-3.0), [workers](https://github.com/Krarilotus/ucp-extension-workers) | gynt | ox tethers, citizens, priests |
| [startResources](https://github.com/gynt/ucp_startResources) (MIT, Copyright (c) 2023 gynt), [running-units](https://github.com/gynt/ucp-extension-running-units) (GPL-3.0) | gynt, Krarilotus | extra start goods, running AI units |
| [custom-skirmish-trails](https://github.com/gynt/ucp-extension-custom-skirmish-trails) (GPL-3.0) | gynt, Monsterfish, Heroesflorian, Krarilotus | trail missions |
| [recorder](https://github.com/Krarilotus/ucp_recorder) (GPL-3.0) | Corax, Krarilotus | battle recorder |
| [autoclick](https://github.com/Krarilotus/ucp-autoclick) | americanpotato | shop auto-click |
| [projectileModifier](https://github.com/Krarilotus/extension-projectileModifier), [map-layer-fixes](https://github.com/Krarilotus/extension-map-layer-fixes) (GPL-3.0), [ally-deliveries](https://github.com/Krarilotus/ucp-extension-ally-deliveries), [map-screenshot](https://github.com/Krarilotus/ucp-extension-map-screenshot) (GPL-3.0), [map-weather](https://github.com/Krarilotus/ucp-extension-map-weather) (GPL-3.0) | Krarilotus | projectiles, moat fix, repeated deliveries, map screenshot, weather |

Many of these modules are published without a license or with all rights reserved. Their functions were therefore rebuilt for DE from the
public descriptions only, without taking over code; the tables above say "own implementation" or "guide only" there.

Also thanks to Rawra (Script Extender), Serpens66 (APIShared) and Ensrick (Crusader DE Tweaker).

## Kurzfassung auf Deutsch

UcpDE bringt Funktionen des Unofficial Crusader Patch (UCP 2.15 / UCP3) und vieler UCP3-Module in die Definitive Edition: 144 Funktionen,
jede einzeln schaltbar. Elf sind von Haus aus an (die KI-Fehlerbehebungen des ursprünglichen UCP), alle anderen aus.

**Das ist eine Beta.**
- Funktionen nach und nach einschalten, nicht alle auf einmal.
- **Mehrspieler: Diese Version ist nicht getestet.** Die ältere 0.21.2 lief zweimal 10 Spielminuten lokal zu zweit (zwei Spielkopien auf
  einem PC, zwei KIs, 12 Funktionen an) ohne Auseinanderlaufen. Über Steam wurde nie getestet. Alle Spieler brauchen dieselbe Version und dieselben Einstellungen, sonst läuft das Spiel sehr
  wahrscheinlich auseinander.
- **Spielstände aus älteren UcpDE-Versionen sind nicht getestet.** Laufende Gefechte vor dem Aktualisieren beenden.
- Nach einem Spiel-Update bleiben die Funktionen aus (Warnung im Log), bis es eine neue Version gibt.

**Voraussetzungen:** Spielversion 2.8.0.2, BepInEx 5, Script Extender ab 2.14, APIShared ab 0.84.1. Mit APIShared 0.84.1 bleiben
`ai_raid_tunnelers` und `o_wall_over_workers` aus, und bei `o_doors_relocate` fehlt der Teil für zugemauerte Türen.

Fehlt APIShared, zeigt der Script Extender beim Start ein Warnfenster und UcpDE wird nicht geladen.

**Installation:** den Ordner `UcpDE` nach `BepInEx\plugins\` kopieren und das Spiel einmal starten.
**Einstellungen:** `BepInEx\config\xcara.ucpde.cfg`, Abschnitt `[Functions]`, `true`/`false`, danach das Spiel neu starten. Namen und
Beschreibungen sind englisch; eine alte Datei mit deutschen Namen wird beim ersten Start umgewandelt. Knöpfe und Anzeigen im Spiel sind deutsch, wenn das Spiel deutsch läuft.

Einheiten- und Gebäudewerte (Leben, Schaden, Tempo, Kosten, Starttruppen) stellt man mit Ensricks
[Crusader DE Tweaker](https://github.com/Ensrick/crusader-de-tweaker) ein; UcpDE lässt sie bewusst weg.
