# Stats Save Sync

A mod for Sons of the Forest. An add-on for UpgradeablePlayerStats. Upgrades are saved only when you save the game, so reloading undoes them. A switch turns all upgrades off and on. Another setting resets them and gives the points back. It also adds an Aim Stability upgrade that makes guns and bows sway less.

## Requirements

- **Game:** Sons of the Forest on Steam. Made for in-game version 53951 (Steam build 20228174, December 2026). Other versions are not tested.
- **Mod loader:** [RedLoader](https://github.com/ToniMacaroni/RedLoader/releases/latest) 0.8.6. Its page lists [what it needs](https://github.com/ToniMacaroni/RedLoader#requirements): the .NET 6 Desktop Runtime and the Visual C++ Redistributable.
- **Other mods:** [UpgradeablePlayerStats](https://github.com/move123456789/PlayerUpgradeStats) 1.1.2. Without it this mod does nothing. An update to it can break this one.

## Install on Windows

1. Close the game. In Steam, right-click the game and choose Manage > Browse local files. This opens the game folder.
2. Extract `Redloader.zip` into the game folder, so that `_Redloader` is next to `SonsOfTheForest.exe`.
3. Start the game once, then close it. The first start can take several minutes.
4. Install the other mods listed under Requirements.
5. Download `StatsSaveSync-1.3.0.zip` from [Releases](https://github.com/zaldivar108/sotf-stats-save-sync/releases/latest) and extract it into the game folder. You should then have `Mods\StatsSaveSync.dll` and `Mods\StatsSaveSync\manifest.json`.
6. Start the game. The mod is listed in the Mods menu.

## Install on Linux and Steam Deck (Proton)

**Not tested by us.** The launch option comes from [RedLoader's own Wine instructions](https://github.com/ToniMacaroni/RedLoader#dedicated-server-installation) for servers and a [GameServerKings guide](https://www.gameserverkings.com/knowledge-base/sons-of-the-forest/sons-of-the-forest-mods/) for Proton.

1. In Steam, open the game's Properties > General and set the launch options to:

   ```
   WINEDLLOVERRIDES="version=n,b" %command%
   ```

2. Follow the Windows steps above. File and folder names must keep their exact upper and lower case, so extract into the existing `Mods` folder.

## Uninstall

Close the game, then delete `Mods\StatsSaveSync.dll` and the `Mods\StatsSaveSync` folder.

## Client-side or co-op

- **Type:** client-side by design. Each player who wants it installs it together with UpgradeablePlayerStats.
- **Co-op:** not tested. In games you join, upgrades are saved with every purchase, because it is not known whether the game's save event runs for guests. Undoing upgrades by reloading therefore does not work there.
- On someone else's server, ask the owner before you use mods.

## Compatibility

- Made for UpgradeablePlayerStats 1.1.2. It uses private parts of that mod.
- Do not combine it with another mod that changes weapon sway.
- Loads in the same game as the other mods by [zaldivar108](https://github.com/zaldivar108?tab=repositories&q=sotf-).
- RedLoader mods only. BepInEx versions of this mod do not exist.

## Known bugs and limits

- Aim Stability is weaker the first time you aim each weapon, because it first has to learn how the weapon is held.
- Upgrades bought since your last save are lost if the game crashes.
- UpgradeablePlayerStats 1.1.2 can crash the game when you leave a world while your strength level is 1. Since 1.3.0 this add-on replaces the check that causes it. New worlds also no longer start with the points of the last world.
- Users of UpgradeablePlayerStats report a crash in the blueprint cave when using its upgrades with a spotlight. That is in the original mod, and this add-on does not fix it.
- A game update can break the mod until it is rebuilt.
- To report a problem, open an issue and describe what happened. The log is `_Redloader\Latest.log` in the game folder. Remove your Windows user name and save IDs before you share it.

## Settings

Open the mod's page in the in-game Mods menu, or edit `UserData\StatsSaveSync.cfg` with the game closed.

- `upgrades_on`: on by default. Off stops every upgrade, so your stats are normal. Bought levels and points are kept and come back when you turn it on again. The Knight V changes the next time you get on.
- `reset_upgrades`: turn on in a loaded game to reset every upgrade. It turns itself off again. Save the game to keep the reset.
- `with_game_save`: on by default. Off keeps every purchase right away.
- `debug_points`: extra free points for testing. Leave it at 0 for normal play.
- `debug_max_strength`: turn on in a loaded game to raise your strength to the game's maximum, for testing. It turns itself off again. Saving the game keeps the new level for good. Reload without saving to undo it. It does nothing in games you join.
- `log_aim`: writes the measured sway to the loader log. For testing, off by default.

## Good to know

- **Save the game after you buy upgrades.** They are lost if you quit without saving.
- In games you join, purchases are always kept right away.
- Aim Stability has 5 levels in the upgrade menu, with 15% less sway for each.

## Test status

Version 1.3.0, an early version. It ran in single player on Windows 11 for over an hour and a half, and upgrades were saved together with the game. Not confirmed in game yet: the crash fix, `debug_max_strength` and the `upgrades_on` switch. With earlier versions, in single player, unsaved upgrades were undone after a reload, and pistol and bow aim were steadied. In one measured aim at level 5, sway dropped from 2.25 to 0.99 degrees sideways and from 1.48 to 0.53 degrees up and down. Not tested yet: the reset.

## Credits

UpgradeablePlayerStats is made by SmokyAce. None of its files are included here. This is a separate add-on and is not made or supported by its author.

## Build from source

You need the .NET SDK, and the game with RedLoader started at least once.

```
dotnet build StatsSaveSync.csproj -c Release -p:GameDir="C:\path\to\Sons Of The Forest"
```

Tests: run `dotnet run` in the `tests` folder. They need .NET 10 but not the game.
