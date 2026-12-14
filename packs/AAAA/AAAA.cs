public sealed class AreaState { }

public sealed class AllowedAreas : GamePack<AreaState>
{
    public override void OnLoad()
    {
        const string ns = "seekiworks_AllowedAreaAutomaticAdapter.";
        Services.Compat.HostOnlyMethod(ns + "Watcher", "GameComponentTick");
        Services.Compat.HostOnlyMethod(ns + "Watcher", "AllowedAreaChangeDangerMode");
        Services.Compat.HostOnlyMethod(ns + "Watcher", "AllowedAreaChangeNormalMode");
        Services.Compat.HostOnlyMethod(ns + "Utility", "AllowedAreaChangeDangerModeForSingleColonist");
        Services.Compat.HostOnlyMethod(ns + "Utility", "AllowedAreaChangeDangerModeForSingleGuest");
        // MP 0.57 cannot encode the MainButtonWorker instance for SyncMethod.
        Services.Compat.HostOnlyMethod(ns + "AAAA_MainButtonWorker", "Activate");
    }
}
