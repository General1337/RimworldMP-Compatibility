using System.Collections;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace ApexMechanoidsMultiplayer;

// Buttons and menu choices that set one value on a mech, comp or building.
// The joined player's native callback sends the value it would set; the host
// applies it through the same native callback or field.
internal static class Settings
{
    sealed record Entry(Type Owner, Action<object, int, string> Apply);
    sealed record Request(int Op, Type Owner, Func<object, (int Value, string Text)> Read);

    static readonly Dictionary<int, Entry> entries = new();
    static readonly Dictionary<MethodBase, Request> requests = new();
    static string? action;

    internal static IEnumerable<(string Name, Action Install)> Features(Assembly apex)
    {
        Type T(string name) => apex.GetType("ApexMechanoids." + name, true)!;
        yield return ("Gazer auto laser", () => Toggle(1, T("CompGazerLaserController"), "autoLaserEnabled", "AutoLaserEnabled"));
        yield return ("Ravager auto artillery", () => Toggle(2, T("CompRavagerArtilleryController"), "autoFireEnabled", "AutoFireEnabled"));
        yield return ("Ingestor strip corpses", () => Toggle(3, T("CompIngestorAbsorbSettings"), "stripCorpseBeforeAbsorb", null));
        yield return ("Ingestor marked corpses only", () => Toggle(4, T("CompIngestorAbsorbSettings"), "onlyProcessMarkedCorpses", null));
        yield return ("Repair station auto repair", () => Toggle(5, T("Building_RepairStation"), "autoRepairEnabled", "AutoRepairEnabled"));
        yield return ("Javelin rocket choice", () => Javelin(6, T("CompJavelinRocketRack"), T("JavelinRocketOption")));
        yield return ("Toxic purifier mode", () => Purifier(7, T("CompToxicPurifier"), T("PurifierMode")));
        yield return ("Gazer emplacement stop forced target", () => Method(8, T("Building_GazerEmplacement"), "ClearForcedTarget"));
        yield return ("Dynamo mobile mode", () => Button(9, T("CompPowerPlantDynamo"), "mobile mode",
            code => Net.Calls(code, AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.Destroy)))));
        yield return ("Repair station cancel", () =>
        {
            var station = T("Building_RepairStation");
            var eject = Net.Method(station, "EjectContents");
            var clear = Net.Method(station, "ClearQueuedRepair", typeof(bool));
            Button(10, station, "cancel", code => Net.Calls(code, eject) && Net.Calls(code, clear));
        });
    }

    internal static void Register()
    {
        action = Multiplayer.RegisterAction(typeof(Settings), nameof(ApexSetting));
        if (string.IsNullOrEmpty(action)) throw new InvalidOperationException("Setting host action was not registered.");
    }

    internal static void Patch(Harmony harmony)
    {
        var prefix = new HarmonyMethod(typeof(Settings), nameof(Before));
        foreach (var method in requests.Keys) harmony.Patch(method, prefix: prefix);
    }

    static void Add(int op, MethodInfo hook, Type owner, Action<object, int, string> apply, Func<object, (int, string)> read)
    {
        entries.Add(op, new Entry(owner, apply));
        requests.Add(hook, new Request(op, owner, read));
    }

    // Command_Toggle: the native callback flips the field. Send the desired
    // value so a repeated or late request cannot flip it back.
    static void Toggle(int op, Type owner, string fieldName, string? propertyName)
    {
        var field = Net.Field(owner, fieldName, typeof(bool));
        var property = propertyName == null ? null : Net.Property(owner, propertyName, typeof(bool));
        bool Current(object o) => (bool)(property != null ? property.GetValue(o) : field.GetValue(o))!;
        var lambda = Net.Lambda(owner, fieldName + " toggle", code => Net.Stores(code, field));
        if (lambda.DeclaringType != owner || lambda.IsStatic) throw new InvalidOperationException(owner.Name + ": toggle callback moved.");
        Add(op, lambda, owner,
            (o, value, _) => { if (value is not (0 or 1)) throw new ArgumentException("Bad toggle value."); if (Current(o) != (value == 1)) Net.Invoke(lambda, o); },
            o => (Current(o) ? 0 : 1, ""));
    }

    // Command_Action with a no-argument native callback.
    static void Button(int op, Type owner, string what, Func<List<CodeInstruction>, bool> body)
    {
        var lambda = Net.Lambda(owner, what, body);
        if (lambda.DeclaringType != owner || lambda.IsStatic) throw new InvalidOperationException(owner.Name + ": " + what + " callback moved.");
        Add(op, lambda, owner, (o, _, _) => Net.Invoke(lambda, o), _ => (0, ""));
    }

    static void Method(int op, Type owner, string name)
    {
        var method = Net.Method(owner, name);
        Add(op, method, owner, (o, _, _) => Net.Invoke(method, o), _ => (0, ""));
    }

    static void Javelin(int op, Type owner, Type option)
    {
        var loaded = Net.Field(owner, "loadedKey", typeof(string));
        var key = Net.Field(option, "key", typeof(string));
        var rockets = Net.Property(owner, "Rockets", typeof(List<>).MakeGenericType(option));
        var player = Net.Property(owner, "IsPlayerLauncher", typeof(bool));
        var canSelect = Net.Method(owner, "CanSelect", option);
        var canFire = Net.Method(owner, "CanFire", option);
        var lambda = Net.Lambda(owner, "rocket choice", code => Net.Stores(code, loaded));
        if (!Net.HasCapture(lambda, owner) || !Net.HasCapture(lambda, option)) throw new InvalidOperationException("Javelin rocket choice moved.");
        Add(op, lambda, owner, (o, _, text) =>
        {
            if (player.GetValue(o) is not true) throw new InvalidOperationException("Not a player launcher.");
            var pick = (rockets.GetValue(o) as IEnumerable)?.Cast<object>().FirstOrDefault(r => key.GetValue(r) as string == text)
                ?? throw new InvalidOperationException("Unknown rocket.");
            if (Net.Invoke(canSelect, o, pick) is not true || Net.Invoke(canFire, o, pick) is not true)
                throw new InvalidOperationException("That rocket cannot be loaded now.");
            loaded.SetValue(o, text);
        }, closure => (0, key.GetValue(Net.Captured(closure, option)) as string ?? ""));
    }

    static void Purifier(int op, Type owner, Type modeType)
    {
        var mode = Net.Field(owner, "mode", modeType);
        var invalidate = Net.Method(owner, "InvalidateCellToUnpolluteCache");
        var lambda = Net.Lambda(owner, "mode choice", code => Net.Stores(code, mode));
        if (!Net.HasCapture(lambda, owner) || !Net.HasCapture(lambda, modeType)) throw new InvalidOperationException("Purifier mode choice moved.");
        Add(op, lambda, owner, (o, value, _) =>
        {
            if (!Enum.IsDefined(modeType, value)) throw new ArgumentException("Unknown purifier mode.");
            mode.SetValue(o, Enum.ToObject(modeType, value));
            Net.Invoke(invalidate, o);
        }, closure => (Convert.ToInt32(Net.Captured(closure, modeType)), ""));
    }

    static Thing Subject(object owner) => owner as Thing ?? ((ThingComp)owner).parent;

    static bool Before(object __instance, MethodBase __originalMethod)
    {
        if (!Net.Intercept || !requests.TryGetValue(__originalMethod, out var request)) return true;
        var owner = request.Owner.IsInstanceOfType(__instance) ? __instance : Net.Captured(__instance, request.Owner);
        if (owner == null) return true;
        var (value, text) = request.Read(__instance);
        var subject = Subject(owner);
        Net.Send(action, subject, subject, request.Op, value, text);
        return false;
    }

    public static void ApexSetting(Thing subject, int op, int value, string text)
    {
        if (!entries.TryGetValue(op, out var entry)) throw new ArgumentException("Unknown Apex setting.");
        Net.Require(subject);
        object owner = entry.Owner.IsInstanceOfType(subject) ? subject : Net.Comp<object>(subject, entry.Owner);
        entry.Apply(owner, value, text ?? "");
    }
}
