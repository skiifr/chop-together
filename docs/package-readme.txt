Chop Together {version}
Unofficial two-player co-op mod for Chop Chop Inc. Not affiliated with the game's developer.

INSTALL (both players)
1. Close the game. Back up your saves:
   %USERPROFILE%\AppData\LocalLow\NullRef Entertainment\ChopChopInc\saves
   If you hosted before, also copy ChopBags.txt from the game folder.
2. Unpack BepInEx_win_x64_5.4.23.6.zip into the folder with ChopChopInc.exe.
   Get it from https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6
   Start the game once and close it.
3. Unpack this ZIP into the same folder. The mod must end up at
   BepInEx/plugins/ChopTogether/ChopTogether.dll
4. Start the game through Steam. The main menu shows Co-op.
Both players need Windows and the same mod version, game update and DLC.
To update, close the game and replace the ChopTogether folder on both PCs.

PLAY
Host: load a world. Guest: stay at the main menu, open Co-op and choose Join.
The host approves a new friend under Esc > Co-op.
The guest gets a copy of the host's save, so only join people you trust.
F4 Co-op page, F8 disconnect, F10 hide the display, P ping, T trade.

After a visit the guest restarts the game before playing alone or hosting.

REMOVE
A guest's belongings stay in the host's save. To get them back, let the guest
join, choose Esc > Co-op > Session Details > Merge Bags, press
Confirm Merge All within five seconds. When Trade in the pause menu has changed
to Backpack, save. Repeat for each guest and world.
Then delete BepInEx/plugins/ChopTogether, BepInEx/config/local.choptogether.cfg
and, next to ChopChopInc.exe, the files that start with ChopFriends,
ChopPartner and ChopBags. They contain Steam IDs. Do not post them.

CREDITS
Uses BepInEx, HarmonyX and the game's own Steamworks.NET. None are included.
Written with help from AI coding tools.

Guide, source code and bug reports: https://github.com/skiifr/chop-together
