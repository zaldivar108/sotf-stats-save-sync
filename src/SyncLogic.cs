using System;
using System.IO;

namespace StatsSaveSync;

public enum EffectChange
{
    None,
    MarkApplied,
    Undo,
}

/// <summary>The decisions, kept free of game types so they can be tested outside the game.</summary>
public static class SyncLogic
{
    /// <summary>A save folder is named after its save ID, for example ...\SinglePlayer\1234567890.</summary>
    public static bool TryParseSaveId(string? saveFolder, out uint saveId)
    {
        saveId = 0;
        if (string.IsNullOrWhiteSpace(saveFolder))
        {
            return false;
        }

        string name = Path.GetFileName(saveFolder.TrimEnd('/', '\\'));
        return uint.TryParse(name, out saveId) && saveId != 0;
    }

    /// <summary>
    /// The game can ask for the save ID at any time, and the stats mod re-reads its file each time.
    /// Mid-session that file is older than the player's unsaved upgrades, so it must not be read again.
    /// </summary>
    public static bool ShouldReadFile(bool withGameSave, bool gameIsLoading, bool inWorld, bool readThisSession) =>
        !withGameSave || gameIsLoading || !inWorld || !readThisSession;

    /// <summary>A world without an upgrade file has no upgrades, instead of keeping the previous world's.</summary>
    public static bool ShouldClearBeforeRead(bool withGameSave, bool gameIsLoading, bool inWorld) =>
        withGameSave && (gameIsLoading || !inWorld);

    public static bool ShouldWriteFile(bool withGameSave, bool gameIsSaving) => !withGameSave || gameIsSaving;

    /// <summary>
    /// When a loaded world starts, the game can already report save ID 0. The ID it was loaded with counts then.
    /// 0 from both means a new world.
    /// </summary>
    public static uint StartingSaveId(uint selectedId, uint loadedId) => selectedId != 0 ? selectedId : loadedId;

    /// <summary>The values kept from quitting may only go into the file of the world that was quit. ID 0 is a world never saved before.</summary>
    public static bool QuitStateBelongsTo(uint quitSaveId, uint savedId) => quitSaveId == 0 || quitSaveId == savedId;

    /// <summary>
    /// The stats mod refuses to write its file with fewer than 0 or more than 50 free points. The number in the file
    /// doesn't matter, because free points are worked out again from the strength level after loading.
    /// </summary>
    public static int WritablePoints(int freePoints) => Math.Clamp(freePoints, 0, 50);

    /// <summary>
    /// The level the game gets to feel. Switched off, every level counts as 0. float.Epsilon is the value that undoes an
    /// effect, so it always gets through.
    /// </summary>
    public static float EffectiveLevel(float level, bool upgradesOn) => upgradesOn || level <= float.Epsilon ? level : 0f;

    private const int FirstSpecialPointLevel = 10;

    /// <summary>Level 0 means the player is not loaded yet. The first look at a world always updates, to replace the last world's level.</summary>
    public static bool StrengthNeedsUpdate(int level, int knownLevel, bool shownThisWorld) =>
        level > 0 && (!shownThisWorld || level != knownLevel);

    public static bool HasSpecialPoints(int strengthLevel) => strengthLevel >= FirstSpecialPointLevel;

    /// <summary>The stats mod never puts some values back when a level returns to 0, so that has to be tracked.</summary>
    public static EffectChange NextEffectChange(float level, bool applied)
    {
        if (level > 0f)
        {
            return applied ? EffectChange.None : EffectChange.MarkApplied;
        }

        return applied ? EffectChange.Undo : EffectChange.None;
    }
}
