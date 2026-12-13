using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace ManaOdysseyMultiplayer;

// SpellRun owns simulation. Only its newly created spell pictures cross the
// wire. A held lance has its own persistent presentation channel; a held
// beam's pulses and a held spell's steps go here (#7246).
internal static class SpellVisuals
{
    const string Channel = "mana-odyssey.transient-v1";
    static Type renderer = null!, graphic = null!;
    static FieldInfo mapField = null!, instances = null!;
    static FieldInfo? beamRun;
    static MethodInfo add = null!;
    static readonly ConditionalWeakTable<object, object> sent = new();
    static readonly ConditionalWeakTable<MapComponent, Queue<Picture>> pending = new();
    // A ground mark can wait for a later spell step. Its release time
    // does not exist yet when Add runs. Keep the native instance until
    // the host actually releases it, keyed by map and host effect id.
    sealed record Waiting(Picture Picture, object Item);
    static readonly ConditionalWeakTable<MapComponent, List<Waiting>> waiting = new();
    static readonly ConditionalWeakTable<MapComponent, Dictionary<int, object>> handles = new();
    static readonly object marker = new();
    static bool warned;
    static FieldInfo frameState = null!, age = null!, start = null!, rate = null!, lead = null!;
    static Type? caster;
    static FieldInfo? prepared;
    static MethodInfo? forget;
    // An adopted circle that was already past its intro keeps humming: its
    // clock runs this many seconds ahead of the host's, and the host's
    // release is moved by the same amount.
    static readonly ConditionalWeakTable<object, StrongBox<double>> ahead = new();

    internal static void Install(Assembly assembly, Harmony harmony)
    {
        if (!SpellOrders.DrawsSameVisuals(assembly)) return;
        SpellSpeech.Install(assembly, harmony);
        var run = assembly.GetType("ManaOdyssey.SpellRun");
        renderer = assembly.GetType("ManaOdyssey.Vfx.MapComponent_Vfx")!;
        graphic = assembly.GetType("ManaOdyssey.Vfx.VfxDef")!;
        if (run == null || renderer == null || graphic == null) return;
        mapField = AccessTools.Field(run, "map");
        instances = AccessTools.Field(renderer, "instances");
        add = AccessTools.Method(renderer, "Add");
        if (Multiplayer.RegisterPlayerHandler(Channel, Receive)?.StartsWith("installed|", StringComparison.Ordinal) != true) return;
        var draw = AccessTools.DeclaredMethod(renderer, "Draw");
        var effect = draw.GetParameters()[0].ParameterType;
        frameState = AccessTools.Field(effect, "state");
        age = AccessTools.Field(frameState.FieldType, "age");
        start = AccessTools.Field(effect, "startTick");
        rate = AccessTools.Field(effect, "rate");
        lead = AccessTools.Field(effect, "lead");
        caster = assembly.GetType("ManaOdyssey.CompManaCast");
        prepared = caster == null ? null : AccessTools.Field(caster, "prepared");
        forget = caster == null ? null : AccessTools.Method(caster, "Forget", Type.EmptyTypes);
        harmony.Patch(draw, prefix: new HarmonyMethod(typeof(SpellVisuals), nameof(PauseFrame)),
            finalizer: new HarmonyMethod(typeof(SpellVisuals), nameof(RestoreFrame)));
        harmony.Patch(AccessTools.DeclaredMethod(renderer, "MapComponentUpdate"),
            prefix: new HarmonyMethod(typeof(SpellVisuals), nameof(Flush)));
        foreach (var method in new[] { "PlayPlaced", "Launch" })
            harmony.Patch(AccessTools.Method(run, method),
                prefix: new HarmonyMethod(typeof(SpellVisuals), nameof(Begin)),
                postfix: new HarmonyMethod(typeof(SpellVisuals), nameof(End)));
        // A held beam plays a new picture of itself every pulse (HeldBeam.Show), outside PlayPlaced and Launch.
        var beam = assembly.GetType("ManaOdyssey.HeldBeam");
        beamRun = beam == null ? null : AccessTools.Field(beam, "run");
        if (beamRun != null && AccessTools.DeclaredMethod(beam, "Show") is { } show)
            harmony.Patch(show, prefix: new HarmonyMethod(typeof(SpellVisuals), nameof(BeginBeam)),
                postfix: new HarmonyMethod(typeof(SpellVisuals), nameof(End)));
    }

    sealed record Batch(Map Map, IList Items, int Start, object? Prepared);
    sealed record Picture(int Map, int Tick, double Rate, double Lead, string Def, float X, float Z, float Rotation, float Scale,
        float TravelX, float TravelZ, float Seconds, uint Seed, int Level, float BendX, float BendZ,
        double? Release, int Anchor, float OffsetX, float OffsetZ, bool Quiet, bool Stand, int Loop, bool Finish = false);

    // Native smoothing can freeze one machine up to a frame ahead of
    // another. Sample just the draw at the shared tick when paused. Leave
    // advancement, sounds, expiry and the spell's own clock untouched.
    static void PauseFrame(object __0, out double? __state)
    {
        __state = null;
        if (!Find.TickManager.Paused || !sent.TryGetValue(__0, out _)) return;
        int elapsed = Find.TickManager.TicksGame - (int)start.GetValue(__0)!;
        if (elapsed < 0) return;
        var state = frameState.GetValue(__0)!;
        __state = (double)age.GetValue(state)!;
        age.SetValue(state, elapsed / 60d * (double)rate.GetValue(__0)! + (double)lead.GetValue(__0)!);
        frameState.SetValue(__0, state);
    }

    static void RestoreFrame(object __0, double? __state)
    {
        if (__state is not double original) return;
        var state = frameState.GetValue(__0)!;
        age.SetValue(state, original);
        frameState.SetValue(__0, state);
    }

    static void Begin(object __instance, out Batch? __state)
    {
        __state = null;
        if (!Multiplayer.InSession || !Multiplayer.IsHost) return;
        try
        {
            if (mapField.GetValue(__instance) is Map map && map.GetComponent(renderer) is { } component &&
                instances.GetValue(component) is IList items)
                __state = new(map, items, items.Count, Prepared(__instance));
        }
        catch (Exception e) { Warn(e); }
    }

    static void BeginBeam(object __instance, out Batch? __state)
    {
        __state = null;
        if (!Multiplayer.InSession || !Multiplayer.IsHost) return;
        try
        {
            if (beamRun?.GetValue(__instance) is { } run && mapField.GetValue(run) is Map map &&
                map.GetComponent(renderer) is { } component && instances.GetValue(component) is IList items)
                __state = new(map, items, items.Count, null);
        }
        catch (Exception e) { Warn(e); }
    }

    static T Read<T>(object instance, string name) =>
        (T)AccessTools.Field(instance.GetType(), name).GetValue(instance)!;

    static object? Prepared(object run) => Read<object?>(Read<object>(run, "prepared"), "instance");

    static void End(object __instance, Batch? __state)
    {
        if (__state is not { } batch) return;
        try
        {
            // Aiming is private. PlayPlaced adopts a live preview by
            // clearing run.prepared rather than calling Add again. Publish
            // only after adoption, with the committed location and pace.
            if (batch.Prepared is { } adopted && Prepared(__instance) == null)
                Publish(batch, adopted);
            for (int i = batch.Start; i < batch.Items.Count; i++)
                Publish(batch, batch.Items[i]!);
        }
        catch (Exception e) { Warn(e); }
    }

    static void Publish(Batch batch, object item)
    {
        if (sent.TryGetValue(item, out _) || Read<bool>(item, "dead")) return;
        var def = Read<Def>(item, "def");
        var comp = AccessTools.Property(graphic, "Comp").GetValue(def)!;
        var s = Read<object>(item, "state");
        bool loops = Read<bool>(comp, "hasLoop");
        double end = Read<double>(s, "release");
        bool waits = loops && !double.IsFinite(end);
        var pos = Read<Vector3>(item, "pos");
        var offset = Read<Vector3>(item, "offset");
        float Number(string field) => (float)Read<double>(s, field);
        var picture = new Picture(batch.Map.uniqueID, Read<int>(item, "startTick"),
            Read<double>(item, "rate"), Read<double>(item, "lead"), def.defName, pos.x, pos.z,
            Number("rot"), Number("scale"), Number("travelX"), Number("travelY"),
            Number("travelTime"), Read<uint>(s, "seed"), Read<int>(s, "level"),
            Number("bendX"), Number("bendY"), loops && !waits ? end : null,
            Read<Thing?>(item, "attachedTo")?.thingIDNumber ?? -1, offset.x, offset.z,
            Read<bool>(item, "quiet"), Read<bool>(item, "standing"), waits ? Read<int>(item, "id") : 0);
        if (waits)
            waiting.GetOrCreateValue(batch.Map.GetComponent(renderer)).Add(new(picture, item));
        sent.Add(item, marker);
        Multiplayer.SendToAll(Channel, JsonSerializer.Serialize(picture));
    }

    static void Receive(string json)
    {
        if (!Multiplayer.InSession || Multiplayer.IsHost || Current.Game == null) return;
        try
        {
            if (JsonSerializer.Deserialize<Picture>(json) is not { } p ||
                Find.Maps.FirstOrDefault(m => m.uniqueID == p.Map) is not { } map ||
                map.GetComponent(renderer) is not { } component) return;
            // The order and the clock can arrive on different frames.
            // Never advance an effect before the shared simulation reaches it.
            if (p.Tick > Find.TickManager.TicksGame || pending.TryGetValue(component, out _))
                pending.GetOrCreateValue(component).Enqueue(p);
            else Draw(map, component, p);
        }
        catch (Exception e) { Warn(e); }
    }

    static void Flush(MapComponent __instance)
    {
        try
        {
            if (waiting.TryGetValue(__instance, out var list))
            {
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var entry = list[i];
                    double release = Read<double>(Read<object>(entry.Item, "state"), "release");
                    bool stopped = Read<bool>(entry.Item, "dead") || Read<bool>(entry.Item, "over")
                        || Read<float>(entry.Item, "fadeRate") > 0;
                    if (!stopped && !double.IsFinite(release)) continue;
                    list.RemoveAt(i);
                    if (Multiplayer.InSession && Multiplayer.IsHost)
                        Multiplayer.SendToAll(Channel, JsonSerializer.Serialize(entry.Picture with
                        {
                            Finish = true, Tick = Find.TickManager.TicksGame, Release = stopped ? null : release
                        }));
                }
                if (list.Count == 0) waiting.Remove(__instance);
            }
            FlushPending(__instance);
        }
        catch (Exception e) { Warn(e); }
    }

    static void FlushPending(MapComponent __instance)
    {
        if (!pending.TryGetValue(__instance, out var queue)) return;
        while (queue.Count > 0 && queue.Peek().Tick <= Find.TickManager.TicksGame)
            Draw(__instance.map, __instance, queue.Dequeue());
        if (queue.Count == 0) pending.Remove(__instance);
    }

    static void Draw(Map map, MapComponent component, Picture p)
    {
        try
        {
            if (p.Finish)
            {
                if (!handles.TryGetValue(component, out var byId) || !byId.Remove(p.Loop, out var old)) return;
                if (p.Release is double at)
                    AccessTools.Method(old.GetType(), "ReleaseAt").Invoke(old, new object[] {
                        Read<object?>(old, "instance") is { } ended && ahead.TryGetValue(ended, out var shift) ? at + shift.Value : at });
                else AccessTools.Method(old.GetType(), "Stop").Invoke(old, null);
                return;
            }
            if (p.Loop != 0 && handles.GetOrCreateValue(component).ContainsKey(p.Loop)) return;
            if (GenDefDatabase.GetDefSilentFail(graphic, p.Def, false) is not Def def) return;
            // Add takes the final level-adjusted scale. Play would scale it twice.
            var adopted = Adopt(map, p);
            var handle = adopted ?? add.Invoke(component, new object[] { def, new Vector3(p.X, 0, p.Z),
                p.Rotation, p.Scale, new Vector3(p.TravelX, 0, p.TravelZ), p.Seconds, p.Seed,
                p.Level, new Vector3(p.BendX, 0, p.BendZ) })!;
            if (Read<object?>(handle, "instance") is not { } item) return;
            if (p.Loop != 0) handles.GetOrCreateValue(component)[p.Loop] = handle;
            // Restore the clock at birth, not at delivery. The native renderer
            // computes age, including catch-up, on the following map update.
            sent.Add(item, marker);
            double was = adopted != null ? Read<double>(Read<object>(item, "state"), "age") : 0;
            start.SetValue(item, p.Tick);
            rate.SetValue(item, p.Rate);
            lead.SetValue(item, p.Lead);
            if (adopted != null)
            {
                double loopStart = Convert.ToDouble(Read<object>(AccessTools.Property(graphic, "Comp").GetValue(def)!, "loopStart"));
                double host = (Find.TickManager.TicksGame - p.Tick) / 60d * p.Rate + p.Lead;
                if (was >= loopStart && host < loopStart)
                {
                    lead.SetValue(item, p.Lead + loopStart - host);
                    ahead.Add(item, new StrongBox<double>(loopStart - host));
                }
            }
            void Apply(string method, params object[] args) => AccessTools.Method(handle.GetType(), method).Invoke(handle, args);
            if (p.Release is double release) Apply("ReleaseAt", release);
            if (p.Quiet) Apply("Quiet");
            if (p.Stand) Apply("Stand", p.Rotation);
            if (p.Anchor >= 0 && map.listerThings.AllThings.FirstOrDefault(t => t.thingIDNumber == p.Anchor) is { } anchor)
            {
                Apply("Follow", anchor);
                Apply("SetOffset", new Vector3(p.OffsetX, 0, p.OffsetZ));
            }
        }
        catch (Exception e) { Warn(e); }
    }

    // The joined caster aimed this spell on their own game, so its circle
    // (CompManaCast.prepared) is already up and humming there. The host's
    // game lets PlayPlaced take its own caster's circle instead of drawing a
    // second one. Do the same with the host's committed copy, or the joined
    // caster sees two circles and hears the charge twice (debt #7189).
    static object? Adopt(Map map, Picture p)
    {
        if (caster == null || prepared == null || forget == null) return null;
        object? best = null, owner = null;
        float nearest = float.MaxValue;
        foreach (var pawn in map.mapPawns.AllPawnsSpawned)
        {
            if (pawn.AllComps.FirstOrDefault(caster.IsInstanceOfType) is not { } comp) continue;
            var circle = prepared.GetValue(comp)!;
            if (!(bool)AccessTools.Property(circle.GetType(), "Alive").GetValue(circle)! ||
                Read<object?>(circle, "instance") is not { } item || Read<Def>(item, "def").defName != p.Def) continue;
            float dx = pawn.DrawPos.x - p.X, dz = pawn.DrawPos.z - p.Z, d = dx * dx + dz * dz;
            if (d < nearest) { nearest = d; best = circle; owner = comp; }
        }
        if (best == null) return null;
        forget.Invoke(owner, null);
        void Apply(string method, params object[] args) => AccessTools.Method(best.GetType(), method).Invoke(best, args);
        Apply("RunWhilePaused", false);
        Apply("SetPosition", new Vector3(p.X, 0, p.Z));
        Apply("SetRotation", p.Rotation);
        return best;
    }

    static void Warn(Exception e)
    {
        if (warned) return;
        warned = true;
        Log.Warning("[Mana Odyssey Multiplayer] Spell visual unavailable: " + e.Message);
    }
}
