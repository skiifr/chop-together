# Security

Please report security problems privately through **Security → Report a vulnerability** on this repository, not in a public issue. Only the newest release gets fixes.

What the mod does on your PC and network:

- **Finding each other.** While your world is open, your Steam friends can see that, together with the mod version, your Steam ID and a friends-only Steam lobby.
- **Playing.** World data goes only to the friend you approved, through Steam's own peer-to-peer connection. It covers the game build, installed DLC, a copy of the save and what happens in the game. There is no other server, account, telemetry or automatic update.
- It never downloads or sends program files.
- The guest receives a copy of the host's save and opens it with the game's own loader. **Only join people you trust.** During the visit the copy lies in the Windows temp folder as `ChopTogether-….sav` and is deleted afterwards. After a crash it can stay. The mod removes copies older than a day at its next start, or you can delete them while the game is closed.
- The host checks distance, stock and tool damage for guest actions, and both sides check the shape of what they receive. This limits mistakes. It is not anti-cheat, and a friend with a changed mod can disturb or end the session.
- When the host earns a Steam achievement, the guest gets it too. `ReceiveAchievements = false` turns that off.
- It keeps your approved and blocked friends in `ChopFriends.txt`, separately for each Steam account on the PC, the last chosen friend in `ChopPartner.txt` and the owners of guest bags in `ChopBags.txt`, all in the game folder. The first and last have a `.bak` with the previous version. They contain Steam IDs, so do not post them.
- Its own log lines leave out Steam names, Steam IDs and your Windows user folder. The game and other mods may log more, so read a log before you post it.
