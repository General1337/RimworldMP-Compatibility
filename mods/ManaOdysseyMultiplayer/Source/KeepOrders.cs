using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace ManaOdysseyMultiplayer;

// The Shadow Keep's store, summon and dismiss run where the player clicks:
// a joined player's game changed nothing shared, so their soldier never
// entered or left the keep. The player's game now asks the host, which checks
// that player controls the holder and runs the same native call.
internal static class KeepOrders
{
    private const int Version = 1;
    private const int Store = 0, Summon = 1, Dismiss = 2;
    private static string? actionId;
    private static Type? compType;
    private static PropertyInfo? keep, soldiers;
    private static MethodInfo? store, summon, dismiss;
    [ThreadStatic]
    private static bool applying;

    internal static void Install(Assembly assembly, Harmony harmony)
    {
        var death = assembly.GetType("ManaOdyssey.DeathMagic");
        compType = assembly.GetType("ManaOdyssey.CompDeathMagic");
        if (death == null || compType == null) return;
        var args = new[] { typeof(Pawn), typeof(Pawn), compType };
        store = AccessTools.DeclaredMethod(death, "Store", args);
        summon = AccessTools.DeclaredMethod(death, "Summon", args);
        dismiss = AccessTools.DeclaredMethod(death, "Dismiss", args);
        keep = AccessTools.DeclaredProperty(compType, "Keep");
        soldiers = AccessTools.DeclaredProperty(compType, "Soldiers");
        if (store == null || summon == null || dismiss == null || keep == null || soldiers == null) return;
        actionId = Multiplayer.RegisterAction(typeof(KeepOrders), nameof(Apply), version: Version,
            policy: ActionPolicy.CancelNullArguments);
        if (string.IsNullOrEmpty(actionId)) return;
        harmony.Patch(store, prefix: new HarmonyMethod(typeof(KeepOrders), nameof(SendStore)));
        harmony.Patch(summon, prefix: new HarmonyMethod(typeof(KeepOrders), nameof(SendSummon)));
        harmony.Patch(dismiss, prefix: new HarmonyMethod(typeof(KeepOrders), nameof(SendDismiss)));
    }

    private static bool SendStore(Pawn mage, Pawn soldier, object army) => Send(mage, soldier, army, Store);
    private static bool SendDismiss(Pawn mage, Pawn soldier, object army) => Send(mage, soldier, army, Dismiss);

    private static bool SendSummon(Pawn mage, Pawn soldier, object army, ref bool __result)
    {
        if (Send(mage, soldier, army, Summon)) return true;
        __result = mage != null && Multiplayer.CanControl(Multiplayer.LocalPlayer, mage);
        return false;
    }

    // True runs the native call here: outside a session, on the host, or while the host applies a player's order.
    private static bool Send(Pawn mage, Pawn soldier, object army, int kind)
    {
        if (!Multiplayer.InSession || Multiplayer.IsHost || applying) return true;
        if (mage != null && soldier != null && Multiplayer.CanControl(Multiplayer.LocalPlayer, mage))
            Multiplayer.RequestAction(actionId!, Version, new object?[] { mage, soldier.thingIDNumber, kind, army != null });
        return false;
    }

    private static bool Apply(Pawn mage, int soldierId, int kind, bool artefact)
    {
        if (!Multiplayer.IsHost || mage.Dead || !Multiplayer.CanControl(Multiplayer.CurrentPlayer, mage)) return false;
        var army = artefact ? ArmyOf(mage) : null;
        if (artefact && army == null) return false;
        var comp = army ?? mage.AllComps.FirstOrDefault(compType!.IsInstanceOfType);
        if (comp == null) return false;
        var kept = ((IEnumerable<Pawn>)keep!.GetValue(comp)!).FirstOrDefault(pawn => pawn.thingIDNumber == soldierId);
        var field = ((IEnumerable<Pawn>)soldiers!.GetValue(comp)!).FirstOrDefault(pawn => pawn.thingIDNumber == soldierId);
        var soldier = kind == Store ? field : kind == Summon ? kept : kept ?? field;
        if (soldier == null) return false;
        applying = true;
        try
        {
            var call = kind == Store ? store! : kind == Summon ? summon! : dismiss!;
            var result = call.Invoke(null, new object?[] { mage, soldier, army });
            return result is not false;
        }
        finally
        {
            applying = false;
        }
    }

    // The army an artefact the holder carries brings (the Black Standard's), as the artefact's own button finds it.
    private static ThingComp? ArmyOf(Pawn mage) => mage.equipment?.AllEquipmentListForReading
        .Select(item => item.AllComps.FirstOrDefault(compType!.IsInstanceOfType)).FirstOrDefault(comp => comp != null);
}
