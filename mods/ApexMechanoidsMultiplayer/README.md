# Apex Mechanoids Multiplayer

Install this add-on on the host and on every joined game, loaded after Apex Mechanoids, Harmony and Rimworld Multiplayer. It targets RimWorld 1.7.

Build from the repository root with `dotnet build mods/ApexMechanoidsMultiplayer/Source -c Release`.

## How it works

Apex Mechanoids changes the world directly from its gizmos, float menus, targeter callbacks and custom gizmo drawing. On a joined game the add-on stops each of those native calls inside the UI event and sends a host action with plain arguments: the subject thing, an operation number, and target IDs or cells. The host checks `ControlRefusal` (or `UseRefusal` for food and stasis containers) and the mod's own rules, such as `CanRemoteConnect`, implant presence, shield cooldown, `CanAcceptPawn` and `TryOrderShot`, before it runs the original Apex method. Toggles send the value they would set, so a repeated request cannot flip a setting back.

The add-on does not reference the Apex Mechanoids DLL. Each feature looks up the native members it needs and finds compiler-generated callbacks by what their IL does. A feature whose target has changed is skipped with a warning, and the other features still install. The startup log lists the features that installed and the Apex assembly's module version ID.

### Command casket ability panel

`CommandCasketAbilityGizmo` is a custom gizmo, not a `Command`. Rimworld Multiplayer handles such gizmos by capturing a widget click on the joined game and redrawing the gizmo on the host to replay it. In a host and joined-player test, that replay was refused for the casket's Eject mechanitor button with "This changed before your choice reached the host". The host problem log showed the refusal coming from `ValidateSettlementCommand` → `SettlementThing` inside `DrawGizmoChoices`. On joined games the add-on shows the panel through a plain `Command` that draws the original panel unchanged. The selected thing then offers no gizmo of the panel's own type, so the generic replay leaves it alone. The panel's clicks reach `Finish`, `EndActionWithSound` and `StartTo*`, which the add-on sends as checked host actions. The host checks control of the casket and that the linked mechanitor is that casket's occupant. It does not run the ownership check on the held mechanitor itself.

The host's own clicks run the panel's native callbacks directly, with no host action to check them. On every game, the host's included, the add-on therefore asks `ControlRefusal` for the local player before showing a casket's gizmos. When that player does not control the casket, for example in separate colonies where it belongs to another player, the ability panel (Eject mechanitor and the ability slots) is left out. The casket's plain commands stay visible but disabled, with the refusal as the reason. Dev mode and god mode do not lift this check, so the host cannot eject another player's mechanitor or use their casket panel.

## Audit of Apex Mechanoids (1.7 assembly)

| Area | Native entry point | Handling |
|---|---|---|
| Command casket ability gizmo and per-mech gizmo (custom `GizmoOnGUI`) | `CompRemoteMechCasketAbilities.StartTo{Connect,Disconnect,Repair,Shield,HackStasisContainer}`, `AddQuedAction*`, `EndActionWithSound`, `ForceSetTarget*`, `Building_MechCommandCasket.Finish` | Host action `CasketOrder` / `CasketStop` |
| Mech Reconnect menu, stasis container Hack/Open menus | Same casket methods | Same |
| Gazer auto laser, Ravager auto artillery, Ingestor strip / marked-only, repair station Auto repair | Toggle callbacks | Host action `ApexSetting` |
| Javelin rocket choice, toxic purifier mode | Float menu option callbacks | `ApexSetting` |
| Gazer emplacement Stop, Dynamo mobile mode, repair station Cancel | Command callbacks and `ClearForcedTarget` | `ApexSetting` |
| Repair station Insert mech | `Building_RepairStation.SelectPawn` | Host action `RepairInsert` |
| Gazer emplacement Sun ray | `Building_GazerEmplacement.TryOrderShot` | Host action `GazerShot` |
| Frostivus Pick up all / Pick up some | `FloatMenuOptionProvider_PickUp_Frostivus.TryOrderTakeFood` | Host action `FrostivusTake` |
| Frostivus unload and release, Tinker repair, Siren capture, container Choose mech, Pulse longjump and Ravager artillery orders | `TryTakeOrderedJob`, vanilla abilities and verbs | Rimworld Multiplayer's native order handling |
| Ingestor corpse marking | `Designator_IngestorAbsorbCorpse` | Native designator handling |
| Boss summons (`CompUseEffect_CallMulBossgroup`), auto-cast controllers, duels, map gas components | Ticks, jobs and incidents on the host | Nothing needed |
| Dev gizmos, `Dialog_OffsetEditor`, `Dialog_RepairStationArmEditor` | Dev mode only | Not covered; use them on the host |

## Tested scope

RimWorld 1.7.5028, Workshop Multiplayer 0.54, host and one joined player in separate colonies on two maps (December 2026). Every control in the "Host action" rows above passed, including Eject mechanitor. The host could not eject or command another player's casket, with dev mode and god mode on as well. The host problem log recorded no gizmo-choice refusals.

Not verified separately: the rows that rely on Rimworld Multiplayer's native handling, save and reload, late joiners and observer seats. See `compat.json`.
