# Kindred: a side for each colony

This explains how Kindred's side choice (vampires, humans, Garou or independent) works with Rimworld Multiplayer's separate colonies, and how Kindred can take it over in its own code. It is written for Kindred's author. Rimworld Multiplayer already does all of this for Kindred through a built-in patch; once Kindred does it natively, that patch stands aside.

## What players saw

In a multiplayer game with separate colonies, every colony was on the vampires' side. A colony that wanted to play the hunters started at -100 with the vampire hunters, so their progression was almost impossible to reach. Kindred's "Your standing" page also showed one shared standing for all colonies.

## Why

- Kindred keeps one side for the whole world: `GameComponent_KindredAllegiance.side`, read through `KindredAllegiance.Side`. Without a pick it is deduced, and that comes out as the vampires.
- `KindredAllegiance.Apply` sets goodwill only for `Faction.OfPlayer`. On the host, outside a colony's own work, that is the host's colony.
- A colony founded later copies the first colony's goodwill with every other faction, so it inherited the host colony's -100 with the hunters.

## What Rimworld Multiplayer does now (API 11)

A new public API lets any mod ask each colony a one-time choice: `RegisterColonyStartChoice`, `ColonyStartChoice` and `AnswerColonyStartChoice` in `src/RimworldMultiplayer.Api/Multiplayer.cs`. The built-in Kindred patch uses it like this:

1. It registers the choice `kindred.side` with Kindred's four sides as options, using Kindred's own labels (`KindredAllegiance.Label`).
2. Each colony's own player gets a menu titled with `Kindred_SideTitle` once the colony has pawns on a map. Picking a side shows Kindred's own description (`Kindred_SideAbout_<side>`) and confirmation (`Kindred_SideConfirm`).
3. The pick is saved per colony and sent to every player's game. On the host, `KindredAllegiance.Apply(true)` then runs while that colony is `Faction.OfPlayer`, so the colony gets its own starting goodwill (for example 20/30 with the mortal orders for the humans' side).
4. `KindredAllegiance.Side` returns the acting colony's pick (a Harmony postfix), so everything that reads the side reads that colony's side.
5. After Kindred's own daily `Apply(false)` for the host's colony, it runs again for every other colony that picked, each as that colony.

Single player is unchanged: nothing is asked and `ColonyStartChoice` returns -1.

## Doing it natively in Kindred

Ship `RimworldMultiplayer.Api.v11.dll` (built from `src/RimworldMultiplayer.Api`, netstandard2.0, no dependencies) and call it at startup. Every call does nothing without Rimworld Multiplayer.

```csharp
using RimworldMultiplayer.Api;

[StaticConstructorOnStartup]
static class KindredMultiplayerSides
{
    const string Choice = "kindred.side";

    static KindredMultiplayerSides()
    {
        // Rimworld Multiplayer's built-in Kindred side patch stands aside.
        Multiplayer.RegisterCompatibilityFor(typeof(KindredMultiplayerSides), "tanyavonhart.kindred");

        var sides = (KindredSide[])Enum.GetValues(typeof(KindredSide));
        Multiplayer.RegisterColonyStartChoice(typeof(KindredMultiplayerSides), Choice, "Kindred_SideTitle".Translate(),
            sides.Select(KindredAllegiance.Label).ToArray(),
            // Host, while that colony is Faction.OfPlayer: its own start goodwill.
            chosen: (faction, option) => KindredAllegiance.Apply(start: true),
            // The picking player's game: Kindred's own window, given a new constructor that takes
            // the callback. On confirm it calls answer(index) instead of KindredAllegiance.Choose,
            // which writes the one world value.
            open: answer => Find.WindowStack.Add(new Dialog_KindredSideChoice(answer)));
    }

    // Use this wherever Kindred reads its side (KindredAllegiance.Side).
    public static KindredSide SideOf(Faction colony)
    {
        int pick = Multiplayer.ColonyStartChoice(Choice, colony);
        return pick >= 0 ? (KindredSide)pick : KindredAllegiance.Comp?.side ?? KindredSide.Vampires;
    }
}
```

Things to handle in Kindred's own code:

- **Read the side per colony.** Make `KindredAllegiance.Side` return `SideOf(Faction.OfPlayerSilentFail)`. On the host, a colony's own work (its pawns, orders, incidents, the `chosen` callback) runs with that colony as `Faction.OfPlayer`, and each player's game always has its own colony there.
- **Apply goodwill for every colony.** The daily `GameComponent_KindredAllegiance` tick runs once for the world, as the host's colony. Loop over the player colonies there and run `Apply(false)` inside `using (Multiplayer.ColonyScope(colony))` for each.
- **The sect, renouncing and the masquerade** are still one value for the whole world (`GameComponent_KindredSect`, `renounceTo`, `GameComponent_KindredMasquerade62`). Keying them by colony the same way fixes the shared "Your standing" page. `KindredMp1212.Colony` already gives the acting colony's id.
- **Don't write the world value from a player's window.** In multiplayer the window should call `answer(index)` (or `Multiplayer.AnswerColonyStartChoice(Choice, index)`); the host saves the pick and runs `chosen`.

## Checking it

`Multiplayer.Declarations()` lists the choice with `installed|applied` once Rimworld Multiplayer accepted it. In a game with two separate colonies, pick different sides on the host and on a joined player: the Factions tab of each shows its own goodwill with the hunters.
