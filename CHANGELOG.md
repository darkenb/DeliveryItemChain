# Changelog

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
