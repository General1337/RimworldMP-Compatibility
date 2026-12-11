using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace ApexMechanoidsMultiplayer;

// Shared plumbing. A joined player's Apex UI (gizmo, float menu, targeter or
// slider callback) never changes their copy of the world: the native call is
// replaced by a host action with plain arguments, and the host re-checks
// control and the mod's own rules before running the original method.
internal static class Net
{
    // Joined player, inside a UI event. Guests do not tick the world, and every
    // hooked method is reached from OnGUI there, so this never stops host logic.
    internal static bool Intercept => Multiplayer.InSession && !Multiplayer.IsHost && Event.current != null;

    internal static void Send(string? action, Thing subject, params object?[] args)
    {
        if (action == null) return;
        string refusal = Multiplayer.ControlRefusal(Multiplayer.LocalPlayer, subject);
        if (refusal.Length != 0)
        {
            Messages.Message(refusal, new LookTargets(subject), MessageTypeDefOf.RejectInput, false);
            return;
        }
        Multiplayer.RequestAction(action, 1, args, (status, _, reason) =>
        {
            if (status is ActionStatus.Rejected or ActionStatus.Faulted)
                Messages.Message("Apex Mechanoids: " + reason, MessageTypeDefOf.RejectInput, false);
        });
    }

    // Host side: the acting player must control the thing.
    internal static void Require(Thing? thing)
    {
        if (thing == null || thing.Destroyed) throw new InvalidOperationException("The target no longer exists.");
        string refusal = Multiplayer.ControlRefusal(Multiplayer.CurrentPlayer, thing);
        if (refusal.Length != 0) throw new InvalidOperationException(refusal);
    }

    // Host side: the acting player's colony may use the thing (food, containers).
    internal static void RequireUse(Thing thing)
    {
        string refusal = Multiplayer.UseRefusal(Multiplayer.CurrentPlayer, thing);
        if (refusal.Length != 0) throw new InvalidOperationException(refusal);
    }

    // Targets may be enemies, ancient containers or other colonies' things, so
    // they travel as IDs and the host checks them itself.
    internal static int Id(LocalTargetInfo target) => target.Thing?.thingIDNumber ?? 0;

    internal static Thing? Spawned(Map? map, int id) => id <= 0 || map == null ? null
        : map.listerThings.AllThings.FirstOrDefault(t => t.thingIDNumber == id && t.Spawned && !t.Destroyed);

    internal static Thing? SpawnedAnywhere(int id)
    {
        foreach (var map in Find.Maps)
            if (Spawned(map, id) is { } thing) return thing;
        return null;
    }

    internal static T Comp<T>(Thing? thing, Type type) where T : class =>
        (thing as ThingWithComps)?.AllComps.FirstOrDefault(type.IsInstanceOfType) as T
        ?? throw new InvalidOperationException("The Apex component is missing.");

    internal static object? Invoke(MethodInfo method, object? instance, params object?[] args)
    {
        try { return method.Invoke(instance, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { throw e.InnerException; }
    }

    internal static MethodInfo Method(Type type, string name, params Type[] args) =>
        AccessTools.DeclaredMethod(type, name, args) ?? throw new MissingMethodException(type.FullName, name);

    internal static FieldInfo Field(Type type, string name, Type fieldType)
    {
        var field = AccessTools.DeclaredField(type, name);
        if (field == null || field.FieldType != fieldType) throw new MissingFieldException(type.FullName, name);
        return field;
    }

    internal static PropertyInfo Property(Type type, string name, Type propertyType)
    {
        var property = AccessTools.DeclaredProperty(type, name);
        if (property?.GetMethod == null || property.PropertyType != propertyType) throw new MissingMemberException(type.FullName, name);
        return property;
    }

    // Compiler-generated lambdas of a type and its nested closure classes,
    // chosen by what their body does rather than by generated name.
    internal static MethodInfo Lambda(Type owner, string what, Func<List<CodeInstruction>, bool> body)
    {
        var found = Nested(owner)
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(m => m.Name.Contains("b__") && m.ReturnType == typeof(void) && !m.IsAbstract)
            .Where(m => body(PatchProcessor.GetOriginalInstructions(m)))
            .ToArray();
        if (found.Length != 1)
            throw new InvalidOperationException($"{owner.Name}: expected one {what} callback, found {found.Length}.");
        return found[0];
    }

    static IEnumerable<Type> Nested(Type type)
    {
        yield return type;
        foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            foreach (var inner in Nested(nested))
                yield return inner;
    }

    internal static bool Stores(List<CodeInstruction> code, FieldInfo field) => code.Any(c => c.StoresField(field));
    internal static bool Calls(List<CodeInstruction> code, MethodInfo method) => code.Any(c => c.Calls(method));

    // A closure's captured value of the given type: the comp ("<>4__this") or a local.
    internal static object? Captured(object closure, Type type) =>
        closure.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(f => f.FieldType == type)?.GetValue(closure);

    internal static bool HasCapture(MethodInfo lambda, Type type) =>
        lambda.DeclaringType!.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Count(f => f.FieldType == type) == 1;
}
