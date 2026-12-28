# Rimworld Multiplayer compatibility

<a href="https://ko-fi.com/general1337"><img src="workshop-images/ko-fi.png" alt="Ko-fi" width="186" align="middle"></a>
<a href="https://afdian.com/a/General1337"><img src="workshop-images/afdian.png" alt="Afdian" width="111" align="middle"></a>
<a href="https://discord.gg/92jb2ZQAaC"><picture><source media="(prefers-color-scheme: dark)" srcset="workshop-images/discord.png"><img src="readme-images/discord-light.png" alt="Discord" width="180" align="middle"></picture></a>&nbsp;&nbsp;
<a href="https://github.com/General1337/RimworldMP-Compatibility/"><picture><source media="(prefers-color-scheme: dark)" srcset="workshop-images/github.png"><img src="readme-images/github-light.png" alt="GitHub" width="128" align="middle"></picture></a>

Make your mod, or someone else's, work in [Rimworld Multiplayer](https://steamcommunity.com/sharedfiles/filedetails/?id=3825809806). This repository has the
library mods use to talk to Rimworld Multiplayer, an example and a growing set of
compatibility add-ons for popular mods.

**[Mod compatibility list](COMPATIBILITY.md)**

Mod creators that want to build multiplayer compatiblity natively into their mod should use this library
Building separate compatibility should also use this library to make compatibility patches for a mod. Either give your players your compatibility mod, or upload it yourself to Steam Workshop and have them subscribe to it.
Please submit your compatibility patches to this github, where it will be reviewed and if accepted become apart of the main mods compatibility list.

License: MIT (see LICENSE).

## What is here

| Folder | What it is |
|---|---|
| `src/RimworldMultiplayer.Api` | The library. Reference it and ship its DLL with your mod.  (If you are a mod creator, this will allow your mod to hook into RimWorld Multiplayer) |
| `examples/ExampleCompat` | The smallest working mod: one button that syncs. |
| `mods/` | Compatibility add-ons for other mods. |
| `packs/LayerViews` | Keeps the As Above, So Below II stair view and selected level on the game of the player using it. |
| `packs/AAAA` | Lets every player use the emergency speaker of AAAA (Allowed Area Automatic Adapter). The speaker needs a Rimworld Multiplayer version newer than 0.58. |

For the layer-view pack, copy `packs/LayerViews` to the host's
`RimworldMultiplayerPacks` folder inside RimWorld's save-data directory. Every
player runs As Above, So Below II and Rimworld Multiplayer. The host loads the
pack and sends its declarations to the other games.


## How it works

### 1. Make your mod compatible

- **Your own mod:** add `src/RimworldMultiplayer.Api` to your project and ship
  the generated `RimworldMultiplayer.Api.v11.dll` with your mod.
- **Someone else's mod:** copy `examples/ExampleCompat` to `mods/<ModName>Multiplayer` and build a
  small add-on that targets that mod by name. Its author doesn't need to change anything.
- **Not sure what to declare:** turn on developer mode and press Ctrl+Backslash to open the
  modder helper ([CONTRIBUTING.md](CONTRIBUTING.md)).

Then declare what the mod does, for example a button that changes the world:

```csharp
if (Multiplayer.Available)
    Multiplayer.RegisterSyncMethod(typeof(MyComp), nameof(MyComp.SetMode));
```

Without Rimworld Multiplayer every call does nothing, so one build works in single player too.
[How to make a mod work](CONTRIBUTING.md#how-to-make-a-mod-work) explains which call to use for what.

### 2. Share it however you like

A built add-on is an ordinary RimWorld mod. Give the folder to your friends, or upload it to the
Steam Workshop yourself. Everyone in the game installs it. See
[Sharing your add-on](CONTRIBUTING.md#sharing-your-add-on).

### 3. Optional: send it in

Open a pull request with your add-on. Once it's reviewed and accepted it becomes a permanent part of
the official compatibility list.

## Build

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). The game and Harmony
references come from NuGet packages, so you don't need RimWorld installed to build.

```
dotnet build src/RimworldMultiplayer.Api/RimworldMultiplayer.Api.csproj -c Release
dotnet build mods/RunAndGunMultiplayer/Source -c Release
```

Each add-on's DLLs land in its `Assemblies/` folder.

## Compatible mods

Install an add-on on the host and on every player's game, loaded after the mod it supports and
Rimworld Multiplayer.

- [MANA Odyssey Multiplayer](mods/ManaOdysseyMultiplayer) covers selected spell actions tested on MANA ODYSSEY 1.0.4 and Workshop Multiplayer 0.54.
- [Perspective Shift - Multiplayer](mods/PerspectiveShiftMultiplayer) lets players inhabit their own pawns in the same session.

### Additional checks for Multiplayer 0.54

These checks used Multiplayer 0.54 development builds. The Fishing and Hair examples are available as source and require a host build that supports the APIs they use.

| Mod | Tested workflow | RimWorld |
|---|---|---|
| [Replace Stuff - Continued](https://steamcommunity.com/sharedfiles/filedetails/?id=3526354009) | A paid wood-to-steel replacement resumes after rejoin and finishes the original wall once. | 1.7.5028 rev893 |
| [Smarter Construction](https://steamcommunity.com/sharedfiles/filedetails/?id=2202185773) | Separate colonies finish their interior walls before their entrances after rejoin. | 1.7.5028 rev893 |
| [Vanilla Temperature Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=3202046258) | Separate AC networks retain setpoints and allow the original unit to be unlinked and relinked after rejoin. | 1.7.5028 rev48 |
| [Vanilla Textures Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=2016436324) | Architect, Work and Schedule textures draw on all seats. Architect and Schedule presses stay local through rejoin. | 1.7.5028 rev893 |
| [Vanilla Fishing Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=1914064942) | Native catches without Odyssey need the [Vanilla Fishing add-on](mods/VanillaFishingMultiplayer) and a Multiplayer build with API 8. | 1.7.5028 rev893 |
| [Vanilla Hair Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=1888705256) | Guest barber jobs need the [Vanilla Hair add-on](mods/VanillaHairMultiplayer). Hairstyle preview, Confirm, Cancel and waiting-job recovery passed. | 1.7.5028 rev893 |
| [Quality Colors (Continued)](https://steamcommunity.com/sharedfiles/filedetails/?id=3513846773) | Both players see the correct colors for legendary and awful weapon grades in Inspect after rejoin. | 1.7.5028 rev893 |

### Recent compatibility checks

These checks used RimWorld 1.7.5028 rev48 and Rimworld Multiplayer 0.54. Each result covers the listed workflow. A fix that passed in testing may still be awaiting release.

| Mod | Workflow tested | Result |
|---|---|---|
| [Biome Transitions](https://steamcommunity.com/sharedfiles/filedetails/?id=2814391846) | A guest settles on a Temperate Forest and Desert border. The same two cell grids and original pawn are present on all three seats through native save and rejoin. | Passed in testing |
| [Cash Register](https://steamcommunity.com/sharedfiles/filedetails/?id=2506046833) | On first selection of their newly replicated register, the guest sees Radius and Stand by and opens the Shop tab with Storefront installed | Fix passed in testing |
| [Geological Landforms](https://steamcommunity.com/sharedfiles/filedetails/?id=2773943594) | A guest inspects a Caldera tile in the real Terrain tab. The host and second guest keep their River selection and agree on both landform identities. | Passed in testing |
| [Hospitality: Casino](https://steamcommunity.com/sharedfiles/filedetails/?id=2939292644) | A joined player sets their slot machine to Low stake and the original visitor pays the same wager on all seats | Passed in testing |
| [Hospitality: Casino](https://steamcommunity.com/sharedfiles/filedetails/?id=2939292644) | After a guest changes the stake, the host and both guests display the same native spinning and settled slot-machine faces and agree on the wager and payout, including a first-time guest who joins during the spin | Fix passed in testing |
| [Hospitality: Storefront](https://steamcommunity.com/sharedfiles/filedetails/?id=2952321484) | A joined player opens their own shop and the original shopper buys the fine meal for fifteen silver | Fix passed in testing |
| [Map Preview](https://steamcommunity.com/sharedfiles/filedetails/?id=2800857642) | Select a tile privately as a guest, then reroll the same tile from host and guest. Match the final seed and preview pixels on all three games through reconnect and native save reopen. | Passed in testing |
| [Vanilla Animals Expanded — Endangered](https://steamcommunity.com/sharedfiles/filedetails/?id=2366589898) | Guest confirms the original conservation release and only their colony earns plus two from each eligible faction | Fix passed in testing |
| [Vanilla Animals Expanded — Endangered](https://steamcommunity.com/sharedfiles/filedetails/?id=2366589898) | Guest releases one owned quagga for conservation goodwill | Issue reproduced |
| [Vanilla Animals Expanded — Royal Animals](https://steamcommunity.com/sharedfiles/filedetails/?id=2858079457) | Native guest Undraft, live upstream target selection, exact reciprocal relation and skill XP, foreign control, save and rejoin | Passed in testing |
| [Vanilla Animals Expanded — Waste Animals](https://steamcommunity.com/sharedfiles/filedetails/?id=2962126499) | Guest allows their own wastepack for a Megatardi and its natural AI leaves the other colony wastepack intact | Passed in testing |
| [Vanilla Apparel Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=1814987817) | Wear, drop and rewear the original doctor scrubs. The wearer, host, and observer agree on the garment, its texture and surgery bonus through save and rejoin. | Fix passed in testing with the [Doctor Scrubs API add-on](mods/DoctorScrubsMultiplayer) |
| [Vanilla Apparel Expanded — Accessories](https://steamcommunity.com/sharedfiles/filedetails/?id=2521176396) | Equip the original host and guest resurrector belts and observe them protect the original wearers. Both guests reconnect to the same survivors, and the returned guest can draft and move their pawn. | Passed in testing |
| [Vanilla Armour Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=1814988282) | Use the native Equip as shield order as host and guest, draft both original wearers, and verify matching off-hand draws before and after a saved-world rejoin. | Passed in testing |
| [Vanilla Backstories Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=2861806869) | The guest Watchman cannot take the native firefighting order. The Housecarl extinguishes the exact target, and the second original fire remains through save and rejoin. | Passed in testing |
| [Vanilla Base Generation Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=3209927822) | A guest attacks the original pirate site and opens its generated base from the native arrival letter. The other screens stay on their colonies. | Passed in testing |
| [Vanilla Brewing Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=2186560858) | Drink the original host and guest energy drinks. Both guests reconnect during the energy boost and see it change to the native crash for the same two pawns. | Passed in testing |
| [Vanilla Events Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=1938420742) | Accept the original private wanderer offer as host and guest, verify the exact recruits belong to their respective colonies, and reopen the saved world with both guests returning. | Passed in testing |
| [Vanilla Furniture Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=1718190143) | Use Change visual on two original modular couches as host and guest. Verify both native graphic variants, the untouched observer couch, and both returning guests. | Passed in testing |
| [Vanilla Furniture Expanded - Architect](https://steamcommunity.com/sharedfiles/filedetails/?id=2608762624) | Use Hold open on the original normal and flipped single doors as guest and host, order drafted pawns to open them and move clear, and verify a third door stays closed through both rejoins. | Passed in testing |
| [Vanilla Furniture Expanded - Art](https://steamcommunity.com/sharedfiles/filedetails/?id=1968134023) | Use Select base and the original power designation to turn the guest and host holograms off and restore the powered artwork. | Fix passed in testing |
| [Vanilla Furniture Expanded - Farming](https://steamcommunity.com/sharedfiles/filedetails/?id=1957158779) | The original enabled scarecrow continues deterring its owner animals after native save and rejoin | Fix passed in testing |
| [Vanilla Furniture Expanded - Farming](https://steamcommunity.com/sharedfiles/filedetails/?id=1957158779) | A joined player enables their own scarecrow and the original alpaca flees beyond its ten-cell radius on all seats | Passed in testing |
| [Vanilla Furniture Expanded - Power](https://steamcommunity.com/sharedfiles/filedetails/?id=2062943477) | A joined player removes one real wind obstruction and the original advanced turbine recovers to the control output | Passed in testing |
| [Vanilla Furniture Expanded - Power](https://steamcommunity.com/sharedfiles/filedetails/?id=2062943477) | An operating advanced turbine draws a moving native rotor on the host and both guests | Fix passed in testing |
| [Vanilla Furniture Expanded - Props and Decor](https://steamcommunity.com/sharedfiles/filedetails/?id=2102143149) | Place a paid Farm food-box prop through Architect as a host or guest. Watch the purchasing colony lose exactly 5 silver and preserve the other shelf through save, rejoin, and a fresh purchase after a late join. | Fix passed in testing |
| [Vanilla Furniture Expanded - Security](https://steamcommunity.com/sharedfiles/filedetails/?id=1845154007) | The owner uses the original Hold fire control; all seats see the same dazzled pawn and a sustained native beam that expires when the owner returns the searchlight to hold | Fix passed in testing |
| [Vanilla Furniture Expanded - Spacer Module](https://steamcommunity.com/sharedfiles/filedetails/?id=2028381079) | Change Auto-forbid on the original repair shelves and use the native power switch. The powered shelves restore the original shirts to full durability and the unpowered shelf keeps its original shirt damaged through save and rejoin. | Passed in testing |
| [Vanilla Ideology Expanded - Hats and Rags](https://steamcommunity.com/sharedfiles/filedetails/?id=2567387768) | Native guest Force wear, exact owned role apparel and mood stage, unchanged foreign guide, save and rejoin | Passed in testing |
| [Vanilla Ideology Expanded - Icons and Symbols](https://steamcommunity.com/sharedfiles/filedetails/?id=2552609458) | Each seat picks its own doctrine in the Ideology tab. All three original Workshop symbols and doctrine identities survive a native save and rejoin. | Passed in testing |
| [Vanilla Ideology Expanded - Memes and Structures](https://steamcommunity.com/sharedfiles/filedetails/?id=2636329500) | Guest starts the native Fire Worship bonfire. The private window stays on the acting seat. The guest retains the exact lasting bonfire and all three seats agree on participant memories after save and rejoin. | Passed in testing |
| [Vanilla Ideology Expanded - Relics and Artifacts](https://steamcommunity.com/sharedfiles/filedetails/?id=2564895018) | Guest installs one original modded orb while the other colony retains its own ceremonial mask and doctrine | Passed in testing |
| [Vanilla Ideology Expanded - Sophian Style](https://steamcommunity.com/sharedfiles/filedetails/?id=3194606539) | Native guest Build copy, settlement doctrine, exact styled blueprint and completed texture, untouched foreign table, save and rejoin | Passed in testing |
| [Vanilla Ideology Expanded - Splits and Schisms](https://steamcommunity.com/sharedfiles/filedetails/?id=2573138902) | Native Fluid and Next, exact edited proposal, independent live ritual links and precept IDs, save/rejoin | Fix passed in testing |
| [Vanilla Ideology Expanded - Splits and Schisms](https://steamcommunity.com/sharedfiles/filedetails/?id=2573138902) | Native colony scheduler, exact eligible believer, private proposal and native Accept, pending and completed saves | Fix passed in testing |
| [Vanilla Outposts Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=2688941031) | Choose different crops for the original host and guest farming outposts. All three games show the same planned yields, control crop and outpost crews through native rejoin. | Passed in testing |
| [Vanilla Plants Expanded - Mushrooms](https://steamcommunity.com/sharedfiles/filedetails/?id=3006389281) | Guest places the four-cell mushroom zone, chooses Healtruffle on the original zone, and cannot place it on unshared host land | Passed in testing |
| [Vanilla Races Expanded - Archon](https://steamcommunity.com/sharedfiles/filedetails/?id=3067715093) | Guest uses native Leapjump to reach a chosen cell and the original inner target receives the impact | Passed in testing |
| [Vanilla Races Expanded - Custom Icons](https://steamcommunity.com/sharedfiles/filedetails/?id=2917311689) | Select a pinned modded icon in the private native guest editor, submit the original genepack, then preserve the exact custom product and the other colony input through save and rejoin. | Passed in testing |
| [Vanilla Races Expanded - Fungoid](https://steamcommunity.com/sharedfiles/filedetails/?id=3042690053) | Guest attacks the original hostile Fungoid wreck and observes the same released crew through save and rejoin | Passed in testing |
| [Vanilla Races Expanded - Genie](https://steamcommunity.com/sharedfiles/filedetails/?id=2901424072) | Two guests use separate original antibiotics and get the native Genie and baseliner treatment and tolerance outcomes | Passed in testing |
| [Vanilla Races Expanded - Highmate](https://steamcommunity.com/sharedfiles/filedetails/?id=2995385834) | Native psychic bonds preserve each guest pair and its own visible trait effect and reciprocal partner IDs across host, both guests, and native save/rejoin. The fixture invokes the native bond trigger. | Passed in testing |
| [Vanilla Races Expanded - Hussar](https://steamcommunity.com/sharedfiles/filedetails/?id=2893586390) | Both guests draft their own Hussar and only the original guest undraft after rejoin releases the deferred break | Passed in testing |
| [Vanilla Races Expanded - Phytokin](https://steamcommunity.com/sharedfiles/filedetails/?id=2927323805) | Guest plants the Polux bush with the native ability, only their caster enters cooldown, and another guest cannot operate the foreign caster. All three seats see the original bush at the chosen cell. | Passed in testing |
| [Vanilla Races Expanded - Pigskin](https://steamcommunity.com/sharedfiles/filedetails/?id=3164798809) | The native Pigskin tick restores the original missing kidney in the intended guest pawn and leaves the other guest control unchanged. The fixture shortens the timer. All three seats agree after save and rejoin. | Passed in testing |
| [Vanilla Races Expanded - Sanguophage](https://steamcommunity.com/sharedfiles/filedetails/?id=2963116383) | Cast native Strigoi Hemosmosis with a separate local XML correction to preserve the selected radius | Fix passed in testing |
| [Vanilla Races Expanded - Sanguophage](https://steamcommunity.com/sharedfiles/filedetails/?id=2963116383) | Cast native Strigoi Hemosmosis at a selected ground cell | Issue reproduced |
| [Vanilla Races Expanded - Saurid](https://steamcommunity.com/sharedfiles/filedetails/?id=2880990495) | Guest-laid Saurid eggs and hatchlings retain their own colony and parents on host land. Verified new eggs through save and rejoin, and the exact saved pre-fix ownerless eggs hatch their two original babies into the correct guest colonies. | Fix passed in testing |
| [Vanilla Races Expanded - Waster](https://steamcommunity.com/sharedfiles/filedetails/?id=2983471725) | Manually refuel the owned burn barrel with a wastepack and observe toxic gas | Passed in testing |
| [Vanilla Social Interactions Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=2439736083) | Observe native Teaching for host and guest colony pairs. The original learners gain the expected skills and XP through save and rejoin, and the third pair stays unchanged. | Passed in testing |
| [Vanilla Traits Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=2296404655) | Use the native Consume order on separate poisoned meals. Iron Stomach protects the host and guest pawns on all games, and the control pawn gets food poisoning that persists after both guests return. | Passed in testing |
| [Vanilla Weapons Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=1814383360) | Use an original single-use launcher from each acting seat. Confirm one actual projectile and spent item removal per use, then verify both originals stay gone after both guests rejoin. | Passed in testing |
| [Vanilla Weapons Expanded - Frontier](https://steamcommunity.com/sharedfiles/filedetails/?id=2454918139) | Guest ranged order, exact launched projectiles and two-target isolation, three-seat injury results, save and rejoin | Passed in testing |
| [Vanilla Weapons Expanded - Non-Lethal](https://steamcommunity.com/sharedfiles/filedetails/?id=2454918354) | Guest fires a native dart and ceases fire, the original pawn is alive and sedated on all three seats, and another guest cannot control the foreign shooter. Host direct speed changes limit its run to a control. | Passed in testing |
