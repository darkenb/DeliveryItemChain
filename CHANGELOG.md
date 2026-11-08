# Changelog

## 1.0.0

First release.

- Logistics distributors on depots carry a chain of several items next to their own item, chosen from a replicator-style grid of unlocked items with the replicator's own category tabs.
- Optional per-item stock limit: bots do not bring more of that item than the limit, counting the whole depot stack.
- Hover card lists every chain item with its stock.
- Placing a distributor on a depot with several item kinds, or pressing the game's guess button: the first kind becomes the distributor's item and the rest join the chain.
- Chained distributors dispatch every tick, so extra bots (e.g. LogisticsBotsTweaks) are all used.
- Three upgrade lines on the upgrade page, 10 stages each, blue to white matrices: Distributor Item Chain (stage 1 free, +1 chained item per stage, 10 at most), Distributor Charge Power (+50% top charge setting per stage), Distributor Energy Storage (+100% storage per stage).
- Chains are saved with DSPModSave; works alongside DSPMultiDistributor. No content mod required.
