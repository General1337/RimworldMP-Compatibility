using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace RimatomicsMultiplayer;

/// <summary>
/// Rimatomics.ReactorControl keeps two per-instance caches (slotmats, fuelGrid) whose
/// length follows CoreLink.FuelCells, but advances SlotToUpdate against CoreLink.SlotCount.
/// In multiplayer the local replica can have a CoreLink of a different reactor class
/// (21/37/89 slots), so DrawAt indexes slotmats out of range every frame.
///
/// This adapter patches only the local draw path. It binds members by name, verifies the
/// native members exist, and does not touch gameplay fields or the save. No Tick polling,
/// no RPC, no world state changes.
/// </summary>
[StaticConstructorOnStartup]
internal static class ReactorControlDrawFix
{
    private const string Tag = "[Rimatomics Multiplayer] ";
    private const string TypeName = "Rimatomics.ReactorControl";

    private static readonly Type? Control = AccessTools.TypeByName(TypeName);
    private static readonly FieldInfo? SlotMats = AccessTools.DeclaredField(Control, "slotmats");
    private static readonly FieldInfo? FuelGrid = AccessTools.DeclaredField(Control, "fuelGrid");
    private static readonly FieldInfo? SlotToUpdate = AccessTools.DeclaredField(Control, "SlotToUpdate");
    private static readonly FieldInfo? PowerComp = AccessTools.DeclaredField(Control, "powerComp");
    private static readonly FieldInfo? CoreLink = AccessTools.DeclaredField(Control, "CoreLink");
    private static readonly Type? GraphicsCacheType = AccessTools.TypeByName("Rimatomics.GraphicsCache");
    private static readonly Type? ReactorCoreType = AccessTools.TypeByName("Rimatomics.reactorCore");
    private static readonly FieldInfo? FuelCellsField = ReactorCoreType == null ? null : AccessTools.DeclaredField(ReactorCoreType, "FuelCells");
    private static readonly FieldInfo? SlotStatusField = ReactorCoreType == null ? null : AccessTools.DeclaredField(ReactorCoreType, "SlotStatus");

    private static Material? ledBlack;
    private static bool lookedUpLedBlack;
    private static bool loggedFaultState;

    static ReactorControlDrawFix()
    {
        if (Control == null || SlotMats == null || FuelGrid == null || SlotToUpdate == null
            || SlotMats.FieldType != typeof(List<Material>) || SlotToUpdate.FieldType != typeof(int)
            || FuelGrid.FieldType != typeof(Vector3[]))
        {
            Log.Warning(Tag + "ReactorControl members changed; draw fix skipped.");
            return;
        }

        // Verify the two methods we patch still have the expected shape.
        var update = AccessTools.DeclaredMethod(Control, "updateSlotMatAt", new[] { typeof(int) });
        var drawAt = AccessTools.DeclaredMethod(Control, "DrawAt", new[] { typeof(Vector3), typeof(bool) });
        if (update == null || update.IsStatic || update.ReturnType != typeof(void) || drawAt == null)
        {
            Log.Warning(Tag + "Rimatomics draw methods changed; draw fix skipped.");
            return;
        }

        // These fields are local presentation caches: never let the host overwrite them.
        if (Multiplayer.Available)
        {
            Multiplayer.RegisterLocalField(Control, "slotmats");
            Multiplayer.RegisterLocalField(Control, "fuelGrid");
            Multiplayer.RegisterLocalField(Control, "SlotToUpdate");
        }

        var harmony = new Harmony("rimworldmultiplayer.rimatomics.drawfix");
        try
        {
            harmony.Patch(update, prefix: new HarmonyMethod(typeof(ReactorControlDrawFix), nameof(BeforeUpdateSlotMatAt)));
            harmony.Patch(drawAt,
                prefix: new HarmonyMethod(typeof(ReactorControlDrawFix), nameof(BeforeDrawAt)),
                finalizer: new HarmonyMethod(typeof(ReactorControlDrawFix), nameof(AfterDrawAt)));
            Log.Message(Tag + "ReactorControl draw cache guard installed.");
        }
        catch (System.Exception e)
        {
            harmony.UnpatchAll("rimworldmultiplayer.rimatomics.drawfix");
            Log.Warning(Tag + "failed to install draw fix: " + e.Message);
        }
    }

    /// <summary>
    /// Rebuild the local presentation caches (fuelGrid and slotmats) from CoreLink.FuelCells
    /// when the client never ran Tick/UpdateGraphicsCache. Mirrors the native algorithm:
    /// fuelGrid[i] = FuelCells[i].ToVector3() * 0.1f and every slot starts as LEDblack.
    /// Only local caches are written; gameplay fields and the save are untouched.
    /// </summary>
    private static void BeforeDrawAt(object __instance)
    {
        var grid = FuelGrid!.GetValue(__instance) as Vector3[];
        if (grid == null)
        {
            object? core = GetCore(__instance);
            if (core == null || !TryBuildFuelGrid(core, out grid))
                return;
            FuelGrid.SetValue(__instance, grid);
        }
        var mats = SlotMats!.GetValue(__instance) as List<Material>;
        if (mats == null || mats.Count != grid.Length)
            Rebuild(__instance, mats, grid.Length);
    }

    private static object? GetCore(object instance)
    {
        if (CoreLink == null)
            return null;
        try { return CoreLink.GetValue(instance); }
        catch { return null; }
    }

    private static bool TryBuildFuelGrid(object core, out Vector3[] grid)
    {
        grid = Array.Empty<Vector3>();
        try
        {
            if (FuelCellsField?.GetValue(core) is not List<IntVec3> cells)
                return false;
            var built = new Vector3[cells.Count];
            for (int i = 0; i < cells.Count; i++)
                built[i] = cells[i].ToVector3() * 0.1f;
            grid = built;
            return true;
        }
        catch (Exception e)
        {
            Log.WarningOnce(Tag + "failed to rebuild ReactorControl.fuelGrid: " + e.Message, 52397);
            return false;
        }
    }

    /// <summary>
    /// The native DrawAt dereferences CoreLink many times for the status LEDs. On a
    /// multiplayer client CoreLink can be null or half-initialized, throwing
    /// NullReferenceException after base.DrawAt has already drawn the building. Suppress
    /// only that presentation error so the outer DrawFaultBoundary never reaches five
    /// failures and stops drawing the whole thing. Every other exception is left intact.
    /// </summary>
    private static Exception? AfterDrawAt(object __instance, Exception? __exception)
    {
        if (__exception is not NullReferenceException)
            return __exception;
        LogFaultState(__instance, __exception);
        Log.WarningOnce(
            Tag + "suppressed a null-reference in ReactorControl.DrawAt (status panel only; the building is still drawn).",
            52399);
        return null;
    }

    /// <summary>
    /// One-time diagnostic: record which member of ReactorControl was null when the
    /// draw fault fired, so the guard can be narrowed to that member.
    /// </summary>
    private static void LogFaultState(object instance, Exception exception)
    {
        if (loggedFaultState)
            return;
        loggedFaultState = true;
        try
        {
            var sb = new StringBuilder();
            sb.Append(Tag).Append("DrawAt fault state:");

            object? power = PowerComp == null ? null : SafeGet(PowerComp, instance);
            sb.Append(" powerComp=").Append(power == null ? "null" : "set");

            object? core = CoreLink == null ? null : SafeGet(CoreLink, instance);
            sb.Append(" CoreLink=").Append(core == null ? "null" : core.GetType().FullName);
            if (core != null)
            {
                sb.Append(" core.Spawned=").Append(SafeMember(core, "Spawned"));
                sb.Append(" core.GreekID=").Append(SafeMember(core, "GreekID"));
                sb.Append(" core.SlotCount=").Append(SafeMember(core, "SlotCount"));
                sb.Append(" core.FuelCells=").Append(DescribeCount(SafeMember(core, "FuelCells")));
                sb.Append(" core.SlotStatus=").Append(DescribeCount(SafeMember(core, "SlotStatus")));
            }

            object? mats = SlotMats == null ? null : SafeGet(SlotMats, instance);
            sb.Append(" slotmats=").Append(DescribeCount(mats));
            object? grid = FuelGrid == null ? null : SafeGet(FuelGrid, instance);
            sb.Append(" fuelGrid=").Append(DescribeCount(grid));
            sb.Append(" SlotToUpdate=").Append(SlotToUpdate == null ? "?" : SafeGet(SlotToUpdate, instance));
            sb.Append(" Graphics=[").Append(DescribeGraphics()).Append("]");
            sb.Append("\n").Append(exception);
            Log.Warning(sb.ToString());
        }
        catch (Exception e)
        {
            Log.Warning(Tag + "DrawAt fault-state log failed: " + e);
        }
    }

    private static string DescribeCount(object? value)
    {
        if (value == null)
            return "null";
        if (value is ICollection collection)
            return "count=" + collection.Count;
        return value.GetType().Name;
    }

    private static object? SafeGet(FieldInfo field, object instance)
    {
        try { return field.GetValue(instance); }
        catch (Exception e) { return "<" + e.GetType().Name + ">"; }
    }

    private static object? SafeMember(object target, string name)
    {
        try
        {
            var type = target.GetType();
            var prop = AccessTools.Property(type, name);
            if (prop != null)
                return prop.GetValue(target);
            var field = AccessTools.Field(type, name);
            return field == null ? null : field.GetValue(target);
        }
        catch (Exception e)
        {
            return "<" + e.GetType().Name + ">";
        }
    }

    private static string DescribeGraphics()
    {
        if (GraphicsCacheType == null)
            return "type-missing";
        string[] names =
        {
            "LEDblack", "GaugeMat", "controlPanelBG", "Disconnected", "miniRedLed",
            "radiation", "overheat", "damage", "coremeltscreen1", "coremeltscreen2"
        };
        var sb = new StringBuilder();
        foreach (string name in names)
        {
            bool ok;
            try
            {
                var field = AccessTools.DeclaredField(GraphicsCacheType, name);
                ok = field != null && field.GetValue(null) != null;
            }
            catch
            {
                ok = false;
            }
            sb.Append(name).Append(ok ? "=ok " : "=NULL ");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Never let the native setter run with an index outside the local cache or without a
    /// matching CoreLink.SlotStatus entry (the native setter indexes the dictionary directly
    /// and would throw KeyNotFoundException). Early return keeps the original slot untouched.
    /// </summary>
    private static bool BeforeUpdateSlotMatAt(object __instance, int i)
    {
        var mats = SlotMats!.GetValue(__instance) as List<Material>;
        if (mats == null || i < 0 || i >= mats.Count)
            return false;
        object? core = GetCore(__instance);
        if (core == null)
            return false;
        if (SlotStatusField != null)
        {
            object? status;
            try { status = SlotStatusField.GetValue(core); }
            catch { return false; }
            if (status is not IDictionary dict || !dict.Contains(i))
                return false;
        }
        return true;
    }

    private static void Rebuild(object instance, List<Material>? mats, int count)
    {
        var black = GetLedBlack();
        if (black == null)
            return;

        var list = mats ?? new List<Material>(count);
        list.Clear();
        for (int i = 0; i < count; i++)
            list.Add(black);

        SlotMats!.SetValue(instance, list);

        int cursor = 0;
        if (SlotToUpdate!.GetValue(instance) is int current && count > 0)
            cursor = current % count;
        SlotToUpdate.SetValue(instance, cursor);
    }

    private static Material? GetLedBlack()
    {
        if (lookedUpLedBlack)
            return ledBlack;
        lookedUpLedBlack = true;
        var graphics = AccessTools.TypeByName("Rimatomics.GraphicsCache");
        ledBlack = graphics == null ? null : AccessTools.DeclaredField(graphics, "LEDblack")?.GetValue(null) as Material;
        if (ledBlack == null)
            Log.WarningOnce(Tag + "GraphicsCache.LEDblack missing; draw cache not rebuilt.", 52398);
        return ledBlack;
    }
}
