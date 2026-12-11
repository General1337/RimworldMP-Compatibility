using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace ApexMechanoidsMultiplayer;

// Orders that name a second thing or a cell: the repair station's Insert
// mech menu, the Gazer emplacement's Sun ray targeter and Frostivus food
// pickup (Pick up all and the Pick up some slider).
internal static class Orders
{
    static Type station = null!, emplacement = null!;
    static FieldInfo selected = null!;
    static MethodInfo select = null!, shot = null!, take = null!, isFrostivus = null!;
    static string? insertAction, shotAction, takeAction;

    internal static IEnumerable<(string Name, Action Install)> Features(Assembly apex, Harmony harmony)
    {
        Type T(string name) => apex.GetType("ApexMechanoids." + name, true)!;
        yield return ("Repair station insert mech", () =>
        {
            station = T("Building_RepairStation");
            select = Net.Method(station, "SelectPawn", typeof(Pawn));
            selected = AccessTools.Field(typeof(Building_Enterable), "selectedPawn") ?? throw new MissingFieldException("Building_Enterable", "selectedPawn");
            insertAction = Register(nameof(RepairInsert));
            harmony.Patch(select, prefix: new HarmonyMethod(typeof(Orders), nameof(BeforeInsert)));
        });
        yield return ("Gazer emplacement Sun ray", () =>
        {
            emplacement = T("Building_GazerEmplacement");
            shot = Net.Method(emplacement, "TryOrderShot", typeof(LocalTargetInfo), typeof(string).MakeByRefType());
            if (shot.ReturnType != typeof(bool)) throw new MissingMethodException(emplacement.FullName, "TryOrderShot");
            shotAction = Register(nameof(GazerShot));
            harmony.Patch(shot, prefix: new HarmonyMethod(typeof(Orders), nameof(BeforeShot)));
        });
        yield return ("Frostivus food pickup", () =>
        {
            take = Net.Method(T("FloatMenuOptionProvider_PickUp_Frostivus"), "TryOrderTakeFood", typeof(Pawn), typeof(Thing), typeof(int));
            isFrostivus = Net.Method(T("FrostivusFoodPreservationUtility"), "IsFrostivus", typeof(Pawn));
            if (!take.IsStatic || !isFrostivus.IsStatic || isFrostivus.ReturnType != typeof(bool)) throw new MissingMethodException("Frostivus pickup changed.");
            takeAction = Register(nameof(FrostivusTake));
            harmony.Patch(take, prefix: new HarmonyMethod(typeof(Orders), nameof(BeforeTake)));
        });
    }

    static string Register(string method)
    {
        var id = Multiplayer.RegisterAction(typeof(Orders), method);
        if (string.IsNullOrEmpty(id)) throw new InvalidOperationException(method + " host action was not registered.");
        return id!;
    }

    static bool BeforeInsert(Thing __instance, Pawn __0)
    {
        if (!Net.Intercept) return true;
        if (__0 != null) Net.Send(insertAction, __instance, __instance, __0);
        return false;
    }

    static bool BeforeShot(Thing __instance, LocalTargetInfo __0, ref string? __1, ref bool __result)
    {
        if (!Net.Intercept) return true;
        // The native caller shows a message only for a refusal; the host
        // checks the target and the player is told if it is refused there.
        __1 = null;
        __result = true;
        if (__0.IsValid) Net.Send(shotAction, __instance, __instance, Net.Id(__0), __0.Cell.x, __0.Cell.z);
        return false;
    }

    static bool BeforeTake(Pawn __0, Thing __1, int __2)
    {
        if (!Net.Intercept) return true;
        if (__0 != null && __1 is { Destroyed: false }) Net.Send(takeAction, __0, __0, __1.thingIDNumber, __2);
        return false;
    }

    public static void RepairInsert(Thing building, Thing mech)
    {
        if (!station.IsInstanceOfType(building) || !building.Spawned || building is not Building_Enterable enterable)
            throw new InvalidOperationException("Not a repair station.");
        if (mech is not Pawn pawn || !pawn.Spawned || pawn.Map != building.Map) throw new InvalidOperationException("The mech is not here.");
        Net.Require(building);
        Net.Require(pawn);
        if (enterable.Working || selected.GetValue(enterable) != null) throw new InvalidOperationException("The repair station is busy.");
        var report = enterable.CanAcceptPawn(pawn);
        if (!report.Accepted) throw new InvalidOperationException(report.Reason.NullOrEmpty() ? "The station cannot accept that mech." : report.Reason);
        Net.Invoke(select, building, pawn);
    }

    public static void GazerShot(Thing building, int targetId, int x, int z)
    {
        if (!emplacement.IsInstanceOfType(building) || !building.Spawned) throw new InvalidOperationException("Not a Gazer emplacement.");
        Net.Require(building);
        LocalTargetInfo target;
        if (targetId > 0)
            target = Net.Spawned(building.Map, targetId) is { } thing ? new LocalTargetInfo(thing) : throw new InvalidOperationException("The target is gone.");
        else if (new IntVec3(x, 0, z) is var cell && cell.InBounds(building.Map))
            target = new LocalTargetInfo(cell);
        else
            throw new ArgumentException("The target cell is outside the map.");
        var args = new object?[] { target, null };
        if (Net.Invoke(shot, building, args) is not true)
            throw new InvalidOperationException(args[1] as string ?? "The emplacement cannot fire at that target.");
    }

    public static void FrostivusTake(Thing mech, int foodId, int count)
    {
        if (mech is not Pawn pawn || !pawn.Spawned || Net.Invoke(isFrostivus, null, pawn) is not true)
            throw new InvalidOperationException("Not a Frostivus.");
        Net.Require(pawn);
        var food = Net.Spawned(pawn.Map, foodId) ?? throw new InvalidOperationException("The food is gone.");
        Net.RequireUse(food);
        if (count < 1 || count > food.stackCount) throw new ArgumentException("Bad pickup count.");
        Net.Invoke(take, null, pawn, food, count);
    }
}
