using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace ManaOdysseyMultiplayer;

// CastingSpeech reads only the caster, spell and clock of its SpellRun.
// Let each client render it using local translations and visibility rules.
// Never call Begin, Release or Fire on the presentation copy.
internal static class SpellSpeech
{
    const string Channel = "mana-odyssey.speech-v1";
    static Type runType = null!, speechMap = null!, spellType = null!;
    static MethodInfo speak = null!;
    static readonly ConditionalWeakTable<Pawn, object> active = new();
    static bool warned;

    internal static void Install(Assembly assembly, Harmony harmony)
    {
        runType = assembly.GetType("ManaOdyssey.SpellRun")!;
        spellType = assembly.GetType("ManaOdyssey.SpellDef")!;
        speechMap = assembly.GetType("ManaOdyssey.MapComponent_ManaCast")!;
        speak = AccessTools.DeclaredMethod(speechMap, "Speak");
        if (Multiplayer.RegisterLocalField(speechMap, "speeches")?.StartsWith("installed|", StringComparison.Ordinal) != true ||
            Multiplayer.RegisterPlayerHandler(Channel, Receive)?.StartsWith("installed|", StringComparison.Ordinal) != true) return;
        harmony.Patch(speak, postfix: new HarmonyMethod(typeof(SpellSpeech), nameof(Spoken)));
        harmony.Patch(AccessTools.DeclaredMethod(runType, "Cancel"),
            postfix: new HarmonyMethod(typeof(SpellSpeech), nameof(Cancelled)));
    }

    sealed record Speech(int Map, int Caster, string Spell, int Tick, int Duration, bool Stop);
    static FieldInfo Field(string name) => AccessTools.Field(runType, name);
    static void Spoken(object __0) => Publish(__0, false);
    static void Cancelled(object __instance) => Publish(__instance, true);

    static void Publish(object run, bool stop)
    {
        if (!Multiplayer.InSession || !Multiplayer.IsHost) return;
        try
        {
            if (stop && Field("cancelled").GetValue(run) is not true) return;
            if (Field("caster").GetValue(run) is not Pawn { Map: { } map } pawn ||
                Field("spell").GetValue(run) is not Def spell) return;
            var speech = new Speech(map.uniqueID, pawn.thingIDNumber, spell.defName,
                (int)Field("startTick").GetValue(run)!, (int)Field("castTicks").GetValue(run)!, stop);
            Multiplayer.SendToAll(Channel, JsonSerializer.Serialize(speech));
        }
        catch (Exception e) { Warn(e); }
    }

    static void Receive(string json)
    {
        if (!Multiplayer.InSession || Multiplayer.IsHost || Current.Game == null) return;
        try
        {
            if (JsonSerializer.Deserialize<Speech>(json) is not { } msg ||
                Find.Maps.FirstOrDefault(m => m.uniqueID == msg.Map) is not { } map ||
                map.mapPawns.AllPawnsSpawned.FirstOrDefault(p => p.thingIDNumber == msg.Caster) is not { } pawn ||
                map.GetComponent(speechMap) is not { } component ||
                GenDefDatabase.GetDefSilentFail(spellType, msg.Spell, false) is not Def spell) return;
            if (active.TryGetValue(pawn, out var previous))
            {
                int tick = (int)Field("startTick").GetValue(previous)!;
                if (tick > msg.Tick) return;
                if (tick == msg.Tick && Field("spell").GetValue(previous) == spell)
                {
                    if (msg.Stop) Field("cancelled").SetValue(previous, true);
                    return;
                }
            }
            if (msg.Stop) return;
            var presentation = Activator.CreateInstance(runType)!;
            Field("caster").SetValue(presentation, pawn);
            Field("spell").SetValue(presentation, spell);
            Field("map").SetValue(presentation, map);
            Field("startTick").SetValue(presentation, msg.Tick);
            Field("castTicks").SetValue(presentation, msg.Duration);
            active.Remove(pawn);
            active.Add(pawn, presentation);
            speak.Invoke(component, new[] { presentation });
        }
        catch (Exception e) { Warn(e); }
    }

    static void Warn(Exception e)
    {
        if (warned) return;
        warned = true;
        Log.Warning("[Mana Odyssey Multiplayer] Cast text unavailable: " + e.Message);
    }
}
