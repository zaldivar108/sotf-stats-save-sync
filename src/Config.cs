using RedLoader;

namespace StatsSaveSync;

public static class Config
{
    public static ConfigCategory Category { get; private set; } = null!;
    public static ConfigEntry<bool> ResetUpgrades { get; private set; } = null!;
    public static ConfigEntry<bool> WithGameSave { get; private set; } = null!;
    public static ConfigEntry<bool> LogAim { get; private set; } = null!;
    public static ConfigEntry<int> DebugPoints { get; private set; } = null!;

    public static void Init()
    {
        Category = ConfigSystem.CreateFileCategory("stats_save_sync", "Stats Save Sync", "StatsSaveSync.cfg");
        ResetUpgrades = Category.CreateEntry("reset_upgrades", false, "Reset upgrades and get all points back",
            "Turn on in a loaded game to reset every upgrade. It turns itself off again. Save the game to keep the reset, or reload to undo it.");
        WithGameSave = Category.CreateEntry("with_game_save", true, "Save upgrades only with the game",
            "On: reloading without saving undoes upgrades bought since the last save. Off: every purchase is kept right away. In games you join, purchases are always kept right away.");
        LogAim = Category.CreateEntry("log_aim", true, "Log aim sway",
            "Write the measured sway to the loader log after each aim. For testing.");
        DebugPoints = Category.CreateEntry("debug_points", 0, "Extra upgrade points (debug)",
            "Free points on top of the ones from your strength level. For testing. Set to 0 for normal play.");
        DebugPoints.SetRange(0, 99);
    }
}
