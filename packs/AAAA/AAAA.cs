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
        // The speaker button: a joined player's press runs on the host, for the map that player is viewing.
        Services.Compat.SyncMethod(ns + "AAAA_MainButtonWorker", "Activate");
    }
}
