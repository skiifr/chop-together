# Changelog

## 0.5.1

Both players must update. Fixes from a bug search, tested on one PC. See [what has been tested](README.md#what-has-been-tested).

- **Missions:** objects of a mission that starts during a visit are now the same ones on both PCs. Damage and removals could reach the wrong object or none.
- **Items:** when the guest eats, plants or fills something, the host checks it first. Out of reach, nothing is used up. If it fails half-way, the item comes back only when the target did not keep it.
- **Carrying:** an item the guest carries no longer gets stuck on uneven ground, and it can be thrown again.
- **Building and storage:** large sites and wide containers work from their nearest side. The finished mountain elevator should now appear for the guest. That part has only been checked with stand-ins.
- **Joining:** you can join again after cancelling a load, without a restart. **Join Game** on another friend replaces a join that is still waiting. If a lobby you were waiting for has closed, or Steam shows your friend a few seconds late, the join goes on. F8 also cancels a join clicked in the same moment.
- **Guest bags:** two bags of one friend are put together, or both stay as they are if that fails. If `ChopBags.txt` is missing but its copy is there, the visit stops with a message instead of giving the guest an empty bag.
- **Files:** friend and bag lists survive a power cut better.

## 0.5.0

First public release. A beta: see [what has been tested](README.md#what-has-been-tested).

- Two-player co-op in the host's world: trees, items, building, crafting, orders, missions and shared dialogue.
- Trading with **T**, handing over building materials, and dropping materials from the inventory.
- Join a Steam friend from the Co-op menu. The host approves each friend once.
- Guest save slots are locked during a visit.
- Guest bags have random numbers in the save, so new bags do not reveal who visited. Bags from test versions are renamed for friends this PC knows.
- Finished building pieces such as headquarters floors now appear for the guest, and the guest can finish pieces whose centre is far away.
- Worlds with up to 512 running missions keep the guest's missions up to date.
- Walking, running, jumping and axe swings on the partner's worker.
