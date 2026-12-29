![Chop Together: two woodworkers carrying a plank at sunset](docs/images/banner.png)

# Chop Together

**Two-player co-op for Chop Chop Inc. on Steam.** One shared world, two workers, two backpacks.

[Download](https://github.com/skiifr/chop-together/releases/latest) · [Install](#install) · [Play](#play) · [Known limits](#known-limits) · [Changelog](CHANGELOG.md)

> [!IMPORTANT]
> This is a beta. Back up your saves and start with a world you can afford to lose. Unofficial fan mod, not affiliated with or supported by the game's developer.

| Chop together | Trade |
| --- | --- |
| ![Host and guest chop the same birch until it falls, seen through the host's eyes](docs/images/felling.gif) | ![The host trades a stone axe for the guest's apple](docs/images/trading.gif) |

<sub>Filmed in the real game with version 0.5.1, running host and guest on one PC. Positions and light were staged. It does not show a Steam session between two PCs.</sub>

## Features

- **One world.** The guest joins the host's world. Only the host saves it.
- **Work side by side.** Fell trees, carry and throw items, build, craft and fill orders together.
- **Your own backpack.** Tap **T** to trade, or hold it to hand over building materials.
- **One story.** Missions, city progress, dialogue and unlocks go from the host to the guest.
- **Steam friends only.** The host approves each new friend once. No server, no account, no telemetry.
- **Safe saves.** The guest's own save slots are locked during a visit.

## Install

Both players need Windows, the same game update, the same DLC and the same version of this mod.

1. Close the game and back up your saves. Copy the folder `%USERPROFILE%\AppData\LocalLow\NullRef Entertainment\ChopChopInc\saves` somewhere else. If you hosted before, also copy `ChopBags.txt` from the game folder.
2. Install [BepInEx 5, x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6): unpack `BepInEx_win_x64_5.4.23.6.zip` into the folder that holds `ChopChopInc.exe`. In Steam, right-click the game and choose **Manage → Browse local files** to find it. Start the game once and close it.
3. Download `ChopTogether-0.5.1.zip` from [Releases](https://github.com/skiifr/chop-together/releases/latest) and unpack it into the same folder. The mod ends up at `BepInEx/plugins/ChopTogether/ChopTogether.dll`.
4. Start the game through Steam. The main menu now shows **Co-op**.

**Mod managers.** The ZIP starts at the game folder. If your manager puts mods anywhere else, install by hand as above.

**Update:** close the game on both PCs and replace the `ChopTogether` folder. Your settings and friend list stay.

**Remove:** guests' belongings stay in the host's save in a bag of their own. To get them back, let the guest join once more, choose **Esc → Co-op → Session Details → Merge Bags**, press **Confirm Merge All** within five seconds. When **Trade** in the pause menu has changed to **Backpack**, save. Repeat this for each guest and each world. After that delete `BepInEx/plugins/ChopTogether`, `BepInEx/config/local.choptogether.cfg`, and next to `ChopChopInc.exe` the files that start with `ChopFriends`, `ChopPartner` and `ChopBags`.

**No Co-op entry?** Press **F4** on the main menu. If nothing happens, open `BepInEx/LogOutput.log` and look for `Chop Together`. If that file does not exist, BepInEx did not start, usually because it is in the wrong folder. **Unsupported game build** means this mod version does not know your game update.

## Play

1. **Host:** load a world. It opens to Steam friends after about two seconds.
2. **Guest:** stay at the main menu, open **Co-op** and choose **Join** next to your friend. **Join Game** in Steam works too.
3. **Host:** the first time, open **Esc → Co-op** and choose **Let Them Join**.
4. **Guest:** wait for the world to load. If the menu shows **Load Trusted Host Save**, choose it or press **F7**.

The guest receives a copy of the host's save, so only join people you trust. After the visit the guest must restart the game before playing alone or hosting.

| Key | Action |
| --- | --- |
| F4 | Open the Co-op page in the main or pause menu |
| F6 | Host: reopen a world you closed with F8 |
| F7 | At the main menu, join the friend you chose last. Use **Join** in the Co-op menu to pick somebody else |
| F8 | Disconnect or cancel joining. For the host it also closes the world |
| F10 | Hide or show the co-op display. While hidden, **T** does nothing |
| P, middle mouse or right stick | Ping the spot you look at |
| T | Tap to trade. Hold for half a second to hand over building materials your partner needs |

**Trading.** Stand close to your partner, face them and tap **T**, click items to add them, then both choose **Accept**. Any change resets both acceptances. An offer expires 90 seconds after you last edited it.

**Dropping.** Drag a material out of the **Tab** inventory into empty space to drop one. Finish or cancel an open trade first.

Settings are in `BepInEx/config/local.choptogether.cfg`, for example `TradeKey` for another trading key, or `ReceiveAchievements` to keep shared achievements off.

## Known limits

- One guest at a time.
- The guest must be at the main menu to join.
- The guest gets only the Steam achievements the host newly earns while both play. You can turn this off.
- Worlds with a save file over 128 MiB cannot be shared.
- When built, the drone platform does not show up for the guest. The mountain elevator should since 0.5.1, but nobody has checked it in the real game yet.
- Buildings and furniture that are being moved jump on the guest's screen.
- If the guest's loading never finishes, the host may wait more than ten minutes before the world is free again. **F8** ends the wait.
- A game update can switch co-op off until the mod is updated. Solo play still works.
- `ChopBags.txt` remembers whose bag is whose. If you move your saves to another PC, take it along.

## What has been tested

- The offline test suite, which uses stand-ins for Unity and Steam.
- Host and guest as two copies of the real game on one PC: joining, felling, building, trading, orders, carrying and throwing, eating, filling a container, missions that start during the visit, reconnecting and reloading.
- Earlier test versions between two PCs over Steam.

**Not yet:** this version between two PCs over Steam. Please [report](https://github.com/skiifr/chop-together/issues/new/choose) what you find.

## Permissions and credits

You may download, build and play this mod. No open-source licence has been chosen yet, so please ask before you upload it elsewhere or reuse its code.

Needs [BepInEx](https://github.com/BepInEx/BepInEx) (LGPL-2.1), which includes [HarmonyX](https://github.com/BepInEx/HarmonyX) (MIT). It talks to Steam through [Steamworks.NET](https://github.com/rlabrecque/Steamworks.NET) (MIT), which the game brings along. None of these are included in the download. Chop Chop Inc. belongs to its developer. This repository contains no game files.

This mod was written with help from AI coding tools, and the banner picture was made with an AI image tool. The screenshots come from the real game.

[Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)
