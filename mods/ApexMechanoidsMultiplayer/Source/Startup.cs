using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace ApexMechanoidsMultiplayer;

// No reference to the Apex Mechanoids DLL or Rimworld Multiplayer internals.
// Each feature checks the native members and callbacks it relies on and is
// skipped on its own, with a warning, when the mod has changed them.
[StaticConstructorOnStartup]
internal static class Startup
{
    const string Package = "Mortis.ApexMechanoids";
    const string Tag = "[Apex Mechanoids Multiplayer] ";

    static Startup()
    {
        if (!Multiplayer.Available) return;
        if (!Multiplayer.Supports(nameof(Multiplayer.RegisterAction)) || !Multiplayer.Supports(nameof(Multiplayer.ControlRefusal)) ||
            !Multiplayer.Supports(nameof(Multiplayer.UseRefusal)))
        {
            Log.Warning(Tag + "This Rimworld Multiplayer has no host actions or control checks; nothing was installed.");
            return;
        }
        var apex = LoadedModManager.RunningModsListForReading
            .Where(mod => string.Equals(mod.PackageIdPlayerFacing, Package, StringComparison.OrdinalIgnoreCase))
            .SelectMany(mod => mod.assemblies.loadedAssemblies)
            .FirstOrDefault(assembly => assembly.GetName().Name == "ApexMechanoids");
        if (apex == null) return;

        var harmony = new Harmony("rimworldmultiplayer.apexmechanoids");
        var ready = new List<string>();
        void Try(string name, Action install)
        {
            try { install(); ready.Add(name); }
            catch (Exception e) { Log.Warning(Tag + name + " was not installed: " + e.Message); }
        }

        Try("Command casket remote abilities", () => Casket.Install(apex, harmony));
        bool settings = false;
        Try("Setting action", () => { Settings.Register(); settings = true; });
        if (settings)
        {
            foreach (var (name, install) in Settings.Features(apex)) Try(name, install);
            Settings.Patch(harmony);
        }
        foreach (var (name, install) in Orders.Features(apex, harmony)) Try(name, install);

        Log.Message(Tag + $"{ready.Count} features ready for {apex.ManifestModule.ModuleVersionId}: " + string.Join(", ", ready) + ".");
    }
}
