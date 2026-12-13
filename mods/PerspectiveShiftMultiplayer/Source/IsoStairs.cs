using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace PerspectiveShiftMultiplayer;

// IsoRimZ stairs in first person (ISORIM FPS Control Bridge), for every player.
//
// The bridge climbs stairs only for the avatar on its own game: its stair step
// sits behind "is this my avatar". On the host, a player's colonist is moved
// by Perspective Shift's plain walking, which cannot reach another floor, so
// the colonist stayed on its floor. Here the host runs the bridge's own stair
// step for a player's colonist too, with that player's walk direction, and
// keeps the host's own viewed floor where it was. On the player's game the
// viewed floor follows that player's colonist when the host moves it to
// another floor.
//
// All bound by name; without the bridge or IsoRimZ nothing here is active.
internal static class IsoStairs
{
    static MethodInfo? tryStep, band, layoutViewFloor;
    static FieldInfo? bandLevel;
    static PropertyInfo? floorsApi;
    static bool quiet;
    internal static int Steps;

    internal static void Patch(Harmony harmony)
    {
        var stairs = AccessTools.TypeByName("HSK.FpsBridge.ProjectZStairs");
        var layout = AccessTools.TypeByName("ProjectZ.FloorLayout");
        if (stairs == null || layout == null) return;
        tryStep = AccessTools.Method(stairs, "TryStep", new[] { typeof(Pawn), typeof(object), typeof(Vector3) });
        layoutViewFloor = AccessTools.Method(layout, "ViewFloor", new[] { typeof(Map), typeof(int) });
        var floorSpace = AccessTools.TypeByName("HSK.FpsBridge.FloorSpace");
        band = floorSpace == null ? null : AccessTools.Method(floorSpace, "Band", new[] { typeof(Map), typeof(IntVec3) });
        bandLevel = band == null ? null : AccessTools.Field(band.ReturnType, "Level");
        floorsApi = AccessTools.Property(AccessTools.TypeByName("IsoRim.Api"), "Floors");
        var move = AccessTools.Method(Ps.Avatar, "ProcessMovement");
        if (tryStep == null || layoutViewFloor == null || band == null || bandLevel == null || floorsApi == null || move == null)
        {
            Log.Warning("[Perspective Shift - Multiplayer] IsoRimZ stairs in first person stay host-only: the FPS Control Bridge or IsoRimZ changed.");
            tryStep = null;
            return;
        }
        harmony.Patch(move, prefix: new HarmonyMethod(typeof(IsoStairs), nameof(StepForPlayer)) { priority = Priority.First });
        harmony.Patch(layoutViewFloor, prefix: new HarmonyMethod(typeof(IsoStairs), nameof(KeepHostView)) { priority = Priority.First });
        Log.Message("[Perspective Shift - Multiplayer] IsoRimZ stairs in first person work for every player.");
    }

    // Host: a player's colonist takes the stairs with the bridge's own step.
    static bool StepForPlayer(object __instance)
    {
        if (tryStep == null || Remote.Current is not { } r || !ReferenceEquals(__instance, r.Avatar)) return true;
        var pawn = r.Pawn;
        if (pawn?.Map == null) return true;
        var move = (Vector3)Ps.MoveInput.GetValue(__instance)!;
        if (move.sqrMagnitude < 0.01f) return true;
        bool stepped = false;
        quiet = true;
        try { stepped = (bool)tryStep.Invoke(null, new object[] { pawn, __instance, move })!; }
        catch (Exception e) { Problem(e); }
        finally { quiet = false; }
        if (stepped)
        {
            Steps++;
            Log.Message("[Perspective Shift - Multiplayer] PLAYER_STAIR_STEP pawn=" + pawn.thingIDNumber + "; slot=" + r.Slot + "; level=" + LevelOf(pawn));
        }
        return !stepped;
    }

    // The host's view stays on its own floor when a player's colonist steps.
    static bool KeepHostView() => !quiet;

    // Player's game: the viewed floor follows this player's own colonist.
    static Pawn? followed;
    static int followedLevel = int.MinValue;
    internal static void FollowOwnFloor(Pawn? pawn)
    {
        if (tryStep == null || pawn is not { Spawned: true } || pawn.Map == null) { followed = null; return; }
        int level = LevelOf(pawn);
        if (level < 0) return;
        if (pawn == followed && level == followedLevel) return;
        bool changed = pawn == followed;
        followed = pawn; followedLevel = level;
        if (!changed && level == 0) return;
        try
        {
            var floors = floorsApi!.GetValue(null);
            if (floors == null) return;
            AccessTools.Method(floors.GetType(), "ViewFloor", new[] { typeof(Map), typeof(int) })?.Invoke(floors, new object[] { pawn.Map, level });
            Log.Message("[Perspective Shift - Multiplayer] PLAYER_VIEW_FLOOR pawn=" + pawn.thingIDNumber + "; level=" + level);
        }
        catch (Exception e) { Problem(e); }
    }

    static int LevelOf(Pawn pawn)
    {
        try { return (int)bandLevel!.GetValue(band!.Invoke(null, new object[] { pawn.Map, pawn.Position }))!; }
        catch (Exception e) { Problem(e); return -1; }
    }

    static bool warned;
    static void Problem(Exception e)
    {
        if (warned) return;
        warned = true;
        Log.Warning("[Perspective Shift - Multiplayer] IsoRimZ stairs: " + (e.InnerException ?? e));
    }
}
