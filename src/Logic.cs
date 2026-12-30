using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using BepInEx;
using crecheng.DSPModSave;
using HarmonyLib;

[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion("1.1.0")]

namespace DeliveryItemChain
{
    // What the player chose for one distributor, plus runtime pairs rebuilt on every RefreshDispenserTraffic of its planet.
    public sealed class Chain
    {
        public readonly int[] Items, Limits;  // Limits[i] == 0: unlimited
        public volatile Slot[] Slots = new Slot[0];  // one per chain item that is not the distributor's own filter (swapped atomically by Pairing.Build)
        internal int Cursor;                  // 0: the game's own filter pairs, k: Slots[k - 1]

        public Chain(int[] items, int[] limits) { Items = items; Limits = limits; }

        public bool Has(int item) => Array.IndexOf(Items, item) >= 0;

        public int Limit(int item)
        {
            int i = Array.IndexOf(Items, item);
            return i < 0 ? 0 : Limits[i];
        }

        public Chain Toggle(int item)
        {
            int i = Array.IndexOf(Items, item);
            var items = new List<int>(Items);
            var limits = new List<int>(Limits);
            if (i >= 0) { items.RemoveAt(i); limits.RemoveAt(i); }
            else { items.Add(item); limits.Add(0); }
            return new Chain(items.ToArray(), limits.ToArray());
        }

        public Chain Take(int n) => n >= Items.Length ? this : new Chain(Sub(Items, n), Sub(Limits, n));

        static int[] Sub(int[] a, int n) { var r = new int[Math.Max(0, n)]; Array.Copy(a, r, r.Length); return r; }

        // Chain items besides the distributor's own filter: what the chain research stage limits.
        public int Extra(int filter) => Items.Length - (Has(filter) ? 1 : 0);

        public Chain WithLimit(int item, int limit)
        {
            var limits = (int[])Limits.Clone();
            int i = Array.IndexOf(Items, item);
            if (i >= 0) limits[i] = Math.Max(0, limit);
            return new Chain(Items, limits);
        }

        internal static Slot FindSlot(Slot[] slots, int item)
        {
            if (slots == null) return null;
            foreach (var s in slots) if (s.Item == item) return s;
            return null;
        }

        // Builds fresh Slot instances preserving each item's round-robin position so logic threads never observe in-place mutation.
        internal Slot[] NewSlots(int filter)
        {
            var prev = Slots;
            var next = new List<Slot>();
            foreach (int item in Items)
            {
                if (item <= 0 || item == Pairing.Sand || item == filter) continue;
                var old = FindSlot(prev, item);
                next.Add(new Slot { Item = item, Process = old != null ? old.Process : 0 });
            }
            return next.ToArray();
        }

        // Copy/paste: the chain rides in the unused tail of the game's 128-int distributor parameters (the game uses 0-3).
        const int Mark = 0x44494331, At = 64, MaxPacked = (128 - At - 2) / 2;

        public static void Pack(Chain c, int[] p)
        {
            if (p == null || p.Length < 128) return;
            Array.Clear(p, At, 128 - At);
            int n = c == null ? 0 : Math.Min(c.Items.Length, MaxPacked);
            p[At] = Mark;
            p[At + 1] = n;
            for (int i = 0; i < n; i++) { p[At + 2 + 2 * i] = c.Items[i]; p[At + 3 + 2 * i] = c.Limits[i]; }
        }

        // False when the array carries no chain block (copied by the game alone, or an old blueprint).
        public static bool Unpack(int[] p, out Chain c)
        {
            c = null;
            if (p == null || p.Length < 128 || p[At] != Mark || p[At + 1] < 0 || p[At + 1] > MaxPacked) return false;
            int n = p[At + 1];
            var items = new int[n];
            var limits = new int[n];
            for (int i = 0; i < n; i++) { items[i] = p[At + 2 + 2 * i]; limits[i] = Math.Max(0, p[At + 3 + 2 * i]); }
            c = new Chain(items, limits);
            return true;
        }

        public static void CopyBlock(int[] from, int[] to)
        {
            if (to == null || to.Length < 128) return;
            if (from != null && from.Length >= 128 && from[At] == Mark) Array.Copy(from, At, to, At, 128 - At);
            else to[At] = 0;  // a reused array must not keep an older chain
        }

        public static int ParseLimit(string text) =>
            int.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0 ? n : 0;
    }

    // Same layout as DispenserComponent.pairs: player pairs first, then storage pairs.
    public sealed class Slot
    {
        public int Item, Count, PlayerCount, Process;
        public SupplyDemandPair[] Pairs = new SupplyDemandPair[8];

        public void Add(int sId, int sIdx, int dId, int dIdx)
        {
            for (int i = 0; i < Count; i++)
                if (Pairs[i].supplyId == sId && Pairs[i].supplyIndex == sIdx && Pairs[i].demandId == dId && Pairs[i].demandIndex == dIdx) return;
            if (Count == Pairs.Length) Array.Resize(ref Pairs, Count * 2);
            Pairs[Count] = new SupplyDemandPair { supplyId = sId, supplyIndex = sIdx, demandId = dId, demandIndex = dIdx };
            Count++;
            if (sId < 0 || dId < 0) PlayerCount++;
        }
    }

    // Copy-on-write map: logic threads read it lock-free, the main thread replaces it on edit, load and removal.
    public static class Store
    {
        static readonly object gate = new object();
        static volatile Dictionary<long, Chain> map = new Dictionary<long, Chain>();

        public static long Key(int planetId, int dispenserId) => ((long)planetId << 32) | (uint)dispenserId;
        public static bool Empty => map.Count == 0;
        public static int Version => version;  // bumps on every change, so the window redraws its slot
        static volatile int version;
        public static Dictionary<long, Chain> Snapshot => map;

        public static Chain Get(int planetId, int dispenserId)
        {
            var m = map;
            return m.Count != 0 && m.TryGetValue(Key(planetId, dispenserId), out var c) ? c : null;
        }

        public static void Set(int planetId, int dispenserId, Chain chain)
        {
            lock (gate)
            {
                var m = new Dictionary<long, Chain>(map);
                if (chain == null || chain.Items.Length == 0) m.Remove(Key(planetId, dispenserId));
                else m[Key(planetId, dispenserId)] = chain;
                map = m;
                version++;
            }
        }

        public static void Replace(Dictionary<long, Chain> all) { lock (gate) { map = all; version++; } }

        public static void Export(BinaryWriter w)
        {
            var m = map;
            w.Write(1);
            w.Write(m.Count);
            foreach (var kv in m)
            {
                w.Write(kv.Key);
                w.Write(kv.Value.Items.Length);
                for (int i = 0; i < kv.Value.Items.Length; i++) { w.Write(kv.Value.Items[i]); w.Write(kv.Value.Limits[i]); }
            }
        }

        public static Dictionary<long, Chain> Read(BinaryReader r)
        {
            int version = r.ReadInt32();
            if (version != 1) throw new InvalidDataException("Unknown DeliveryItemChain save version " + version);
            int count = r.ReadInt32();
            var all = new Dictionary<long, Chain>(count);
            for (int k = 0; k < count; k++)
            {
                long key = r.ReadInt64();
                int n = r.ReadInt32();
                var items = new int[n];
                var limits = new int[n];
                for (int i = 0; i < n; i++) { items[i] = r.ReadInt32(); limits[i] = r.ReadInt32(); }
                if (n > 0) all[key] = new Chain(items, limits);
            }
            return all;
        }
    }

    public static class Pairing
    {
        public const int Sand = 1099;  // the game never pairs soil pile

        static bool Carries(DispenserComponent d, Chain c, int item) => item > 0 && (d.filter == item || (c != null && c.Has(item)));

        // Game pairs go to the distributor's own list when the item is its filter, else to the staged chain slot array.
        static void Add(DispenserComponent d, Slot[] slots, int item, int sId, int dId)
        {
            if (d.filter == item)
            {
                for (int i = 0; i < d.pairCount; i++)
                    if (d.pairs[i].supplyId == sId && d.pairs[i].demandId == dId && d.pairs[i].supplyIndex == 0 && d.pairs[i].demandIndex == 0) return;
                d.AddPair(sId, 0, dId, 0);
            }
            else Chain.FindSlot(slots, item)?.Add(sId, 0, dId, 0);
        }

        // Runs after the game built its single-filter pairs; builds fresh slot arrays off-thread-visible state and publishes atomically.
        public static void Build(int planetId, DispenserComponent[] pool, int cursor, DeliveryPackage package, bool playerEnabled)
        {
            var chains = new Chain[cursor];
            var staged = new Slot[cursor][];
            bool any = false;
            for (int i = 1; i < cursor; i++)
            {
                var d = pool[i];
                if (d == null || d.id != i) continue;
                var c = Store.Get(planetId, i);
                if (c == null) continue;
                chains[i] = c;
                staged[i] = c.NewSlots(d.filter);
                any = true;
            }
            if (!any) return;

            if (playerEnabled && package != null)
            {
                var grids = package.grids;
                for (int j = 0; j < grids.Length; j++)
                {
                    int item = grids[j].itemId;
                    if (item <= 0 || item == Sand || !package.IsGridActive(j)) continue;
                    for (int i = 1; i < cursor; i++)
                    {
                        var slot = Chain.FindSlot(staged[i], item);
                        if (slot == null) continue;
                        var mode = pool[i].playerMode;
                        if (mode == EPlayerDeliveryMode.Supply || mode == EPlayerDeliveryMode.Both) slot.Add(i, 0, -(j + 1), j);
                        if (mode == EPlayerDeliveryMode.Recycle || mode == EPlayerDeliveryMode.Both) slot.Add(-(j + 1), j, i, 0);
                    }
                }
            }

            for (int a = 1; a < cursor; a++)
            {
                var ca = chains[a];
                if (ca == null) continue;
                var da = pool[a];
                if (da.storageMode == EStorageDeliveryMode.None) continue;
                for (int b = 1; b < cursor; b++)
                {
                    var db = pool[b];
                    if (b == a || db == null || db.id != b || (chains[b] != null && b < a)) continue;  // two chained ones: done from the lower id
                    bool aSupplies = da.storageMode == EStorageDeliveryMode.Supply && db.storageMode == EStorageDeliveryMode.Demand;
                    if (!aSupplies && !(da.storageMode == EStorageDeliveryMode.Demand && db.storageMode == EStorageDeliveryMode.Supply)) continue;
                    var cb = chains[b];
                    int s = aSupplies ? a : b, t = aSupplies ? b : a;
                    for (int k = -1; k < ca.Items.Length; k++)
                    {
                        int item = k < 0 ? da.filter : ca.Items[k];
                        if (item <= 0 || item == Sand || (k >= 0 && item == da.filter) || !Carries(db, cb, item)) continue;
                        if (da.filter == item && db.filter == item) continue;  // the game already paired these
                        Add(da, staged[a], item, s, t);
                        Add(db, staged[b], item, s, t);
                    }
                }
            }

            for (int i = 1; i < cursor; i++)
            {
                if (chains[i] == null) continue;
                chains[i].Slots = staged[i];
                if (chains[i].Cursor > staged[i].Length) chains[i].Cursor = 0;
            }
        }

        // Every other item type in the depot stack, top box first, for the chain after the game picked the filter.
        public static Chain FromStock(DispenserComponent d)
        {
            var items = new List<int>();
            for (var s = d.storage; s != null; s = s.previousStorage)
                for (int i = 0; i < s.size; i++)
                {
                    int item = s.grids[i].itemId;
                    if (item > 0 && item != Sand && item != d.filter && s.grids[i].count > 0 && !items.Contains(item)) items.Add(item);
                }
            return new Chain(items.ToArray(), new int[items.Count]);
        }

        // With several item kinds the game leaves the filter empty: the first kind becomes the filter, the rest join the chain
        // (an existing chain keeps its items and limits) up to cap chained items, the researched chain stage.
        public static int SplitGuess(DispenserComponent d, int cap, Chain existing, out Chain rest)
        {
            var stock = FromStock(d).Items;
            int first = 0;
            if (d.filter == 0)
                foreach (int item in stock)
                    if (existing == null || !existing.Has(item)) { first = item; break; }  // not an item the chain already carries
            int own = first != 0 ? first : d.filter;
            rest = existing ?? new Chain(new int[0], new int[0]);
            foreach (int item in stock)
                if (item != own && !rest.Has(item) && rest.Extra(own) < cap) rest = rest.Toggle(item);
            return first;
        }

        // True when guessing would add something: a depot item the chain lacks, for an empty own item or a chain with room (allocation-free).
        public static bool CanGuess(DispenserComponent d, Chain c, int cap)
        {
            if (d == null || d.filter < 0 || d.storage == null) return false;
            bool canAdd = d.filter == 0 || (c?.Extra(d.filter) ?? 0) < cap;
            if (!canAdd) return false;
            for (var s = d.storage; s != null; s = s.previousStorage)
                if (s.grids != null)
                    for (int i = 0; i < s.size && i < s.grids.Length; i++)
                    {
                        int item = s.grids[i].itemId;
                        if (item > 0 && item != Sand && item != d.filter && s.grids[i].count > 0 && (c == null || !c.Has(item))) return true;
                    }
            return false;
        }

        // Pasted chains: unlocked items only, at most cap besides the distributor's own item; limits stay with their items.
        public static Chain Unlocked(Chain c, int filter, int cap, Func<int, bool> unlocked)
        {
            var items = new List<int>();
            var limits = new List<int>();
            int extra = 0;
            for (int i = 0; i < c.Items.Length; i++)
            {
                int item = c.Items[i];
                if (item <= 0 || item == Sand || items.Contains(item) || !unlocked(item)) continue;
                if (item != filter && extra++ >= cap) continue;
                items.Add(item);
                limits.Add(c.Limits[i]);
            }
            return new Chain(items.ToArray(), limits.ToArray());
        }

        public static long Stock(DispenserComponent d, int item)
        {
            long n = 0;
            for (var s = d.storage; s != null; s = s.previousStorage) n += s.GetItemCount(item);
            // Include returned items currently held in the dispenser buffer waiting to enter the depot.
            if (d.holdupPackage != null && d.holdupItemCount > 0)
            {
                int limit = Math.Min(d.holdupItemCount, d.holdupPackage.Length);
                for (int i = 0; i < limit; i++) if (d.holdupPackage[i].itemId == item) n += d.holdupPackage[i].count;
            }
            return n;
        }

        // Precalc results count already-ordered items, so the cap is the room left under the limit.
        public static int Cap(int result, int limit, long stock) =>
            limit <= 0 ? result : (int)Math.Max(0L, Math.Min(result, limit - stock));
    }

    // One dispatch window serves one item: the distributor's fields are pointed at that item's pairs and put back right after.
    public static class Rotation
    {
        [ThreadStatic] public static PlanetFactory factory;
        [ThreadStatic] static Slot slot;
        [ThreadStatic] static int filter, pairCount, playerPairCount, pairProcess;
        [ThreadStatic] static SupplyDemandPair[] pairs;
        [ThreadStatic] static int gene;
        [ThreadStatic] static bool geneMoved;

        // The game launches at most one bot per dispenser every third tick (when time % 3 == gene). A chain shares that
        // window between its items, so chained distributors get a window every tick; bot count and energy stay the limits.
        public static void OpenWindow(DispenserComponent d, int phase)
        {
            if (d.gene == phase) return;
            gene = d.gene;
            geneMoved = true;
            d.gene = phase;
        }

        public static bool Swapped => slot != null;

        // Picks the next item with pairs; true when the distributor now runs a chain item.
        // Snapshots c.Slots once into a local for lock-free safety, and honors k == 0 whenever d.pairCount > 0 (incl. DSPMultiDistributor with filter == 0).
        public static bool Enter(DispenserComponent d, Chain c)
        {
            var slots = c.Slots;
            int n = slots.Length + 1;
            for (int step = 1; step <= n; step++)
            {
                int k = (c.Cursor + step) % n;
                if (k == 0 ? d.pairCount == 0 : slots[k - 1].Count == 0) continue;
                c.Cursor = k;
                if (k == 0) return false;
                var s = slots[k - 1];
                slot = s;
                filter = d.filter; pairs = d.pairs; pairCount = d.pairCount; playerPairCount = d.playerPairCount; pairProcess = d.pairProcess;
                d.filter = s.Item; d.pairs = s.Pairs; d.pairCount = s.Count; d.playerPairCount = s.PlayerCount; d.pairProcess = s.Process;
                return true;
            }
            return false;
        }

        public static void Leave(DispenserComponent d)
        {
            if (geneMoved) { d.gene = gene; geneMoved = false; }
            if (slot == null) return;
            slot.Process = d.pairProcess;
            d.filter = filter; d.pairs = pairs; d.pairCount = pairCount; d.playerPairCount = playerPairCount; d.pairProcess = pairProcess;
            slot = null;
            pairs = null;
        }

        internal static Chain ChainOf(DispenserComponent d)
        {
            var f = factory;
            if (f == null || Store.Empty) return null;
            var pool = f.transport?.dispenserPool;
            if (pool == null || d.id <= 0 || d.id >= pool.Length || pool[d.id] != d) return null;  // stale thread factory
            return Store.Get(f.planetId, d.id);
        }
    }

    [BepInPlugin(Guid, "BUG_DeliveryItemChain", "1.1.0")]
    [BepInDependency("crecheng.DSPModSave")]
    [BepInDependency("Appun.DSP.plugin.MultiDistributor", BepInDependency.DependencyFlags.SoftDependency)]  // loaded first when present, for the hook
    [BepInDependency("bug.dsp.modspatch", BepInDependency.DependencyFlags.SoftDependency)]  // BUG_ModsPatch carries the MultiDistributor rematch fix
    public class Plugin : BaseUnityPlugin, IModCanSave
    {
        public const string Guid = "bug.dsp.deliveryitemchain";
        internal static BepInEx.Configuration.ConfigEntry<Language> language;
        static bool refreshPending;
        Harmony harmony;

        void Awake()
        {
            language = Config.Bind("General", "Language", Language.English, "Language of the mod's texts; also chosen in the item chain window.");
            Lang.Current = language.Value;
            harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Patches));
            harmony.PatchAll(typeof(ChainUI));
            Tech.Log = Logger;
            harmony.PatchAll(typeof(Tech));
            Patches.HookMultiDistributor(harmony, Logger);
        }

        void OnDestroy()
        {
            harmony?.UnpatchSelf();
            harmony = null;
            energyFor = null;
        }

        static GameData energyFor;

        void Update()
        {
            if (!GameMain.isRunning || GameMain.data == null) { energyFor = null; return; }
            if (Tech.Dirty || energyFor != GameMain.data)  // after research and on every loaded or new game
            {
                Tech.Dirty = false;
                energyFor = GameMain.data;
                Tech.ApplyEnergy();
            }
            if (!refreshPending) return;
            refreshPending = false;
            RefreshAll();
        }

        public static void RefreshAll()
        {
            var data = GameMain.data;
            for (int i = 0; i < data.factoryCount; i++) data.factories[i]?.transport?.RefreshDispenserTraffic(0);
        }

        public void Export(BinaryWriter w) => Store.Export(w);

        public void Import(BinaryReader r)
        {
            Store.Replace(Store.Read(r));
            refreshPending = true;  // pairs are built on the main thread once the game runs
        }

        public void IntoOtherSave() => Store.Replace(new Dictionary<long, Chain>());
    }

    public static class Patches
    {
        [HarmonyPrefix, HarmonyPatch(typeof(DispenserComponent), nameof(DispenserComponent.InternalTick))]
        static void TickPrefix(DispenserComponent __instance, PlanetFactory factory, long time)
        {
            Rotation.factory = factory;
            if (Store.Empty) return;
            var c = Store.Get(factory.planetId, __instance.id);
            if (c == null) return;
            int phase = (int)(time % 3);
            if (phase < 0) phase += 3;
            Rotation.OpenWindow(__instance, phase);
            if (c.Slots.Length > 0) Rotation.Enter(__instance, c);
        }

        [HarmonyFinalizer, HarmonyPatch(typeof(DispenserComponent), nameof(DispenserComponent.InternalTick))]
        static Exception TickFinalizer(DispenserComponent __instance, Exception __exception)
        {
            Rotation.Leave(__instance);
            return __exception;
        }

        // The game's guess stays the first choice; the mod chains the rest of what the depot holds. An existing chain only gains items.
        [HarmonyPrefix, HarmonyPatch(typeof(DispenserComponent), nameof(DispenserComponent.GuessFilter))]
        static void GuessPrefix(DispenserComponent __instance, out int __state) => __state = __instance.filter;

        [HarmonyPostfix, HarmonyPatch(typeof(DispenserComponent), nameof(DispenserComponent.GuessFilter))]
        static void GuessPostfix(DispenserComponent __instance, PlanetFactory factory, int __state)
        {
            if (__state == 0) Guess(__instance, factory);
        }

        // Fills whichever is empty, the distributor's own item or the chain, from the depot stock.
        public static void Guess(DispenserComponent d, PlanetFactory factory)
        {
            if (d == null || d.filter < 0 || d.storage == null || factory == null) return;
            var existing = Store.Get(factory.planetId, d.id);
            int filter = Pairing.SplitGuess(d, Tech.Capacity, existing, out var chain);
            bool grew = chain != existing && chain.Items.Length > 0;
            if (grew) Store.Set(factory.planetId, d.id, chain);
            if (filter > 0) factory.transport.SetDispenserFilter(d.id, filter);  // rebuilds pairs too
            else if (grew) factory.transport.RefreshDispenserTraffic(0);
        }

        // The game's guess button only works on an empty own item; with one set it now fills the chain.
        [HarmonyPrefix, HarmonyPatch(typeof(UIDispenserWindow), "OnGuessFilterButtonClick")]
        static void GuessClickPrefix(UIDispenserWindow __instance, out int __state)
        {
            var d = __instance.factory == null || __instance.dispenserId <= 0 ? null : __instance.factory.transport.dispenserPool[__instance.dispenserId];
            __state = d?.filter ?? 0;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "OnGuessFilterButtonClick")]
        static void GuessClickPostfix(UIDispenserWindow __instance, int __state)
        {
            if (__state != 0 && __instance.factory != null && __instance.dispenserId > 0) Guess(__instance.factory.transport.dispenserPool[__instance.dispenserId], __instance.factory);
        }

        [HarmonyPrefix, HarmonyPatch(typeof(DispenserComponent), nameof(DispenserComponent.OnRematchPairs))]
        static void RematchPrefix(PlanetFactory factory) => Rotation.factory = factory;

        [HarmonyPostfix, HarmonyPatch(typeof(DispenserComponent), nameof(DispenserComponent.InsertIntoStoragePrecalc))]
        public static void LimitPostfix(DispenserComponent __instance, int itemId, ref int __result)
        {
            if (__result <= 0) return;
            int limit = Rotation.ChainOf(__instance)?.Limit(itemId) ?? 0;
            if (limit > 0) __result = Pairing.Cap(__result, limit, Pairing.Stock(__instance, itemId));
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PlanetTransport), nameof(PlanetTransport.RefreshDispenserTraffic))]
        static void RefreshPostfix(PlanetTransport __instance)
        {
            if (Store.Empty || __instance.factory == null) return;
            Pairing.Build(__instance.factory.planetId, __instance.dispenserPool, __instance.dispenserCursor, __instance.playerDeliveryPackage, __instance.playerDeliveryEnabled);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PlanetTransport), nameof(PlanetTransport.RemoveDispenserComponent))]
        static void RemovePostfix(PlanetTransport __instance, int id)
        {
            if (!Store.Empty && __instance.factory != null && Store.Get(__instance.factory.planetId, id) != null) Store.Set(__instance.factory.planetId, id, null);
        }

        // Shift-copy and paste: the game copies filter and modes only; the chain travels in the parameter tail.
        [HarmonyPostfix, HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.CopyFromFactoryObject))]
        static void CopyPostfix(ref BuildingParameters __instance, int objectId, PlanetFactory factory, bool __result)
        {
            if (!__result || objectId <= 0 || factory == null || __instance.type != BuildingType.Dispenser) return;
            int id = factory.entityPool[objectId].dispenserId;
            if (id > 0) Chain.Pack(Store.Get(factory.planetId, id), __instance.parameters);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.ToParamsArray))]
        static void ToParamsPostfix(ref BuildingParameters __instance, int[] _parameters)
        {
            if (__instance.type == BuildingType.Dispenser) Chain.CopyBlock(__instance.parameters, _parameters);
        }

        // The addon tool reuses one params array per preview and resets only the game's own slots for a plain (uncopied) build.
        [HarmonyPostfix, HarmonyPatch(typeof(BuildTool_Addon), nameof(BuildTool_Addon.SetDefaultParams))]
        static void DefaultParamsPostfix(int bpIndex, int[][] ___handBpParams)
        {
            if (___handBpParams != null && bpIndex >= 0 && bpIndex < ___handBpParams.Length) Chain.CopyBlock(null, ___handBpParams[bpIndex]);
        }

        // A Shift-copied distributor: only when actively holding/placing a distributor (not Spray Coater, Monitor, or Piler).
        static bool CopiedDistributor(BuildTool_Addon tool) =>
            BuildingParameters.template.type == BuildingType.Dispenser
            && tool != null && (tool.handItem?.ID == 2107 || (tool.handPrefabDesc != null && tool.handPrefabDesc.isDispenser));

        [HarmonyPrefix, HarmonyPatch(typeof(BuildTool_Addon), nameof(BuildTool_Addon.EscLogic))]
        static void EscPrefix(BuildTool_Addon __instance, out PlayerAction_Build __state) =>
            __state = CopiedDistributor(__instance) && __instance.controller?.cmd.stage == 0 ? __instance.actionBuild : null;

        [HarmonyPostfix, HarmonyPatch(typeof(BuildTool_Addon), nameof(BuildTool_Addon.EscLogic))]
        static void EscPostfix(BuildTool_Addon __instance, PlayerAction_Build __state)
        {
            if (__state != null && __state.active && __instance.player?.inhandItemId == 0) __state.CloseWithoutResetAxes();  // hand emptied: the game took the cancel
        }

        [HarmonyPostfix, HarmonyPatch(typeof(BuildTool_Addon), nameof(BuildTool_Addon.CheckBuildConditions))]
        static void CursorPostfix(BuildTool_Addon __instance)
        {
            if (CopiedDistributor(__instance) && __instance.actionBuild?.model != null) __instance.actionBuild.model.cursorText += "\r\n" + Lang.T("Cancel Copy Settings  [Right Click]");
        }

        [HarmonyPostfix, HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.PasteToFactoryObject))]
        static void PastePostfix(ref BuildingParameters __instance, int objectId, PlanetFactory factory, bool __result)
        {
            if (__result && objectId > 0 && __instance.type == BuildingType.Dispenser) ApplyChain(factory, objectId, __instance.parameters);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.ApplyPrebuildParametersToEntity))]
        static void BuiltPostfix(int entityId, int[] parameters, PlanetFactory factory) => ApplyChain(factory, entityId, parameters);

        static void ApplyChain(PlanetFactory factory, int entityId, int[] parameters)
        {
            if (factory == null || entityId <= 0 || !Chain.Unpack(parameters, out var chain)) return;
            int id = factory.entityPool[entityId].dispenserId;
            if (id <= 0) return;
            // A copied or blueprint chain may come from more research or another save: keep only what this save allows.
            var d = factory.transport.dispenserPool[id];
            chain = Pairing.Unlocked(chain, d?.filter ?? 0, Tech.Capacity, item => GameMain.history?.ItemUnlocked(item) ?? true);
            Store.Set(factory.planetId, id, chain);
            factory.transport.RefreshDispenserTraffic(id);
        }

        // Hover card: every chain item with its stock in this depot stack, after the game's filter and bot count.
        [HarmonyPostfix, HarmonyPatch(typeof(EntityBriefInfo), nameof(EntityBriefInfo.SetBriefInfo), typeof(PlanetFactory), typeof(int))]
        static void BriefPostfix(EntityBriefInfo __instance, PlanetFactory _factory, int _entityId)
        {
            if (Store.Empty || _factory == null || _entityId <= 0) return;
            int id = _factory.entityPool[_entityId].dispenserId;
            var c = id > 0 ? Store.Get(_factory.planetId, id) : null;
            var d = c == null ? null : _factory.transport.dispenserPool[id];
            if (d == null || d.storage == null) return;
            foreach (int item in c.Items)
                if (item != d.filter && item != 5003) __instance.resource.items[item] = (int)Math.Min(int.MaxValue, Pairing.Stock(d, item));
        }

        // Soft hook into the DSPMultiDistributor rematch check (in BUG_ModsPatch, or an older DSPMultiDistributor build):
        // it would recall bots on chain pairs it cannot see.
        public static void HookMultiDistributor(Harmony harmony, BepInEx.Logging.ManualLogSource log)
        {
            System.Reflection.MethodInfo target = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                foreach (var name in new[] { "ModsPatch.MultiDistributorFixes", "DSPMultiDistributor.Main" })
                    target = target ?? asm.GetType(name, false)?.GetMethod("FiltersMatch", AccessTools.all);
            if (target == null) return;
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(Patches), nameof(FiltersMatchPostfix)));
            log.LogInfo("DSPMultiDistributor found: chain items count as matching filters");
        }

        public static void FiltersMatchPostfix(DispenserComponent left, DispenserComponent right, ref bool __result)
        {
            if (__result || Store.Empty) return;
            var cl = Rotation.ChainOf(left);
            var cr = Rotation.ChainOf(right);
            if (cl == null && cr == null) return;
            foreach (int item in cl?.Items ?? new[] { left.filter })
                if (item > 0 && (right.filter == item || (cr != null && cr.Has(item)))) { __result = true; return; }
            if (cl != null && left.filter > 0 && cr != null && cr.Has(left.filter)) __result = true;
        }
    }
}
