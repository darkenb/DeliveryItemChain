# Changelog

## 1.1.0

- The mod's texts, its three upgrades included, can be shown in English (default), Chinese or Turkish: the EN / 中文 / TR buttons in the item chain window.
- The item chain window is wide enough for all its page tabs, so they no longer run under the chained items count.

## 1.0.6

- The DSPMultiDistributor rematch fix now lives in BUG_ModsPatch 1.0.22; chain items still count as matching filters with it. Older DSPMultiDistributor builds that carry the fix are still found.

## 1.0.5

- Opening a distributor in the Control Panel no longer cuts its charge power back to the game's original maximum. The panel's charge slider now goes up to the researched maximum, as the distributor window does.
- The Control Panel's distributor view has the item chain slot too, next to the distributor's own item: click opens the chain window, right click resets the chain. A distributor whose own item is empty but whose chain has items no longer shows "item filter not set" there.
- The distributor window grows to fit its warning line, so the warning no longer covers the courier slot.
- Made `Pairing.Build` truly copy-on-write: fresh `Slot` instances are populated off-thread and published atomically via `volatile Slot[] Slots` while preserving `Process` round-robin indices; `Rotation.Enter` snapshots `c.Slots` into a local once per tick.
- Fixed `Rotation.Enter` starving `DSPMultiDistributor` pairs when `d.filter == 0 && d.pairCount > 0`.
- Included `DispenserComponent.holdupPackage` returned items inside `Pairing.Stock` for stock limit capping (note: in-flight `storageOrdered` / `playerOrdered` are already subtracted by the game's callers after `InsertIntoStoragePrecalc`).
- Gated `CopiedDistributor` right-click cancel & cursor hint to when actively placing a distributor (`2107` / `isDispenser`), so Spray Coaters, Monitors and Pilers are unaffected.
- Made `Pairing.CanGuess` allocation-free (no per-frame `FromStock` list/array churn), replaced misleading `"Item chain empty"` with `"Unchained items in depot"` when a chain is non-empty, committed active limit `InputField` edits before switching tabs, and cleared `forcedTip` in `AfterValueToUI`.
- Silenced `HookMultiDistributor` HarmonyX warning when `DSPMultiDistributor` is absent, added `OnDestroy()` cleanup + `GameData` ref reset when unloaded, and added `AssemblyVersion`/`AssemblyFileVersion` (`1.0.5.0`).

## 1.0.3

- Items another mod places outside the window's 12 x 17 grid are no longer missing from the item chain window: they take free cells of their page.

## 1.0.2

- A pasted or blueprint chain keeps only items unlocked in this save and no more chained items than the current research allows.
- README: copy/paste and blueprints carry the chain (the old note said they did not); what happens without DSPMultiDistributor.

## 1.0.1

- Shift-copying a distributor, pasting its settings, or saving it in a blueprint now carries the item chain and per-item limits to the new or pasted distributor, not only the game's own item. A distributor placed afterwards without copying starts with an empty chain.
- One right click cancels a Shift-copied distributor (the game needed two); the cursor shows "Cancel Copy Settings [Right Click]".
- Right click on the chain slot resets the chain; its hover text lists both mouse actions.
- Guess Filter button shows whenever the own item or the chain is empty and the depot has items to fill it, and fills whichever is empty; it no longer picks an item the chain already carries as the own item.
- An empty own item is no longer reported as an error while the chain carries items.
- The chain slot icon updates at once after Guess Filter or any other change.
- Works alongside BlueprintTweaks (paste locked recipes, undo): no dependency, its patches and these share the paste and build steps.

## 1.0.0

First release.

- Logistics distributors on depots carry a chain of several items next to their own item, chosen from a replicator-style grid of unlocked items with the replicator's own category tabs.
- Optional per-item stock limit: bots do not bring more of that item than the limit, counting the whole depot stack.
- Hover card lists every chain item with its stock.
- Placing a distributor on a depot with several item kinds, or pressing the game's guess button: the first kind becomes the distributor's item and the rest join the chain.
- Chained distributors dispatch every tick, so extra bots (e.g. LogisticsBotsTweaks) are all used.
- Three upgrade lines on the upgrade page, 10 stages each, blue to white matrices: Distributor Item Chain (stage 1 free, +1 chained item per stage, 10 at most), Distributor Charge Power (+50% top charge setting per stage), Distributor Energy Storage (+100% storage per stage).
- Chains are saved with DSPModSave; works alongside DSPMultiDistributor. No content mod required.
