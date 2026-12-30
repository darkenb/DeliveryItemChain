using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace DeliveryItemChain
{
    // Three upgrade lines on the game's upgrade page, ten stages each, built from the vanilla tech table at load.
    // Content mods (GenesisBook and the like) are not required; they only move where the nodes land.
    public static class Tech
    {
        public const int Chain = 0, Charge = 1, Storage = 2, MaxStage = 10, Base = 9310;  // ids Base + line*10 + tier
        public const double ChargeStep = 0.5, StorageStep = 1.0;  // stage 10: charge x6, storage x11
        const int Distributor = 2107;

        static readonly string[] Names = { "Distributor Item Chain", "Distributor Charge Power", "Distributor Energy Storage" };
        static readonly string[] Descs =
        {
            "Each stage lets a logistics distributor chain one more item next to its own filter. Stage 1 is known from the start; stage 10 allows 10 chained items.",
            "Raises the highest charge power a logistics distributor can be set to by 50% of the original maximum per stage.",
            "Raises how much energy a logistics distributor stores by 100% of the original per stage.",
        };
        static readonly string[] Conclusions = { "Distributors can chain more items.", "Distributors can charge faster.", "Distributors store more energy." };
        static readonly string[] Icons = { "tech-chain.png", "tech-charge.png", "tech-storage.png" };

        public static TechProto[][] Tiers;  // null until the tech table is built
        public static volatile bool Dirty;  // labs unlock on worker threads; energy is applied on the main thread

        // Blue cubes first, one more cube kind every two stages, all six on the last stage.
        public static int Cubes(int stage) => stage >= MaxStage ? 6 : stage == MaxStage - 1 ? 5 : (stage + 1) / 2;

        // Stage ranges per tier: consecutive stages that need the same cubes. The chain line's stage 1 is free.
        public static List<int[]> TierRanges(int line)
        {
            var tiers = new List<int[]>();
            for (int s = line == Chain ? 2 : 1; s <= MaxStage; s++)
            {
                if (tiers.Count > 0 && Cubes(tiers[tiers.Count - 1][0]) == Cubes(s)) tiers[tiers.Count - 1][1] = s;
                else tiers.Add(new[] { s, s });
            }
            return tiers;
        }

        // Highest finished stage of a line, from the tiers' research states.
        public static int Done(int line, Func<int, TechState?> state)
        {
            int done = line == Chain ? 1 : 0;
            if (Tiers == null || Tiers[line] == null) return done;
            foreach (var p in Tiers[line])
            {
                var s = state(p.ID);
                if (s == null) continue;
                if (s.Value.unlocked) done = Math.Max(done, p.MaxLevel);
                else if (s.Value.curLevel > p.Level) done = Math.Max(done, s.Value.curLevel - 1);  // a fresh tier sits at its first level
            }
            return done;
        }

        static int Done(int line)
        {
            var states = GameMain.history?.techStates;
            return Done(line, id => states != null && states.TryGetValue(id, out var s) ? s : (TechState?)null);
        }

        public static int Capacity => Done(Chain);
        public static double ChargeScale => 1.0 + ChargeStep * Done(Charge);
        public static double StorageScale => 1.0 + StorageStep * Done(Storage);

        public static long EnergyMax(PrefabDesc desc) => (long)(desc.dispenserMaxEnergyAcc * StorageScale);

        public static void ApplyEnergy()
        {
            var data = GameMain.data;
            if (data?.factories == null) return;
            for (int f = 0; f < data.factoryCount; f++)
            {
                var factory = data.factories[f];
                var t = factory?.transport;
                if (t?.dispenserPool == null) continue;
                for (int i = 1; i < t.dispenserCursor; i++)
                {
                    var d = t.dispenserPool[i];
                    if (d == null || d.id != i) continue;
                    var desc = LDB.items.Select(factory.entityPool[d.entityId].protoId)?.prefabDesc;
                    if (desc != null && desc.dispenserMaxEnergyAcc > 0) d.energyMax = EnergyMax(desc);
                }
            }
        }

        internal static ManualLogSource Log;

        [HarmonyPostfix, HarmonyPatch(typeof(VFPreload), "InvokeOnLoadWorkEnded")]
        [HarmonyAfter("me.xiaoye97.plugin.Dyson.LDBTool", "dsp.common-api.CommonAPI", "org.LoShin.GenesisBook")]
        static void Register()
        {
            if (Tiers != null) return;
            try { Build(); }
            catch (Exception e) { Log?.LogError("Upgrade techs not added: " + e); Tiers = new TechProto[3][]; }
        }

        static void Build()
        {
            var set = LDB.techs;
            int pre = DistributorTech();
            Layout(set.dataArray, out float x0, out float dx, out float y0, out float dy);
            string tag = LDB.items.Select(Distributor)?.IconTag ?? "";
            var added = new List<TechProto>();
            Tiers = new TechProto[3][];
            for (int line = 0; line < 3; line++)
            {
                var ranges = TierRanges(line);
                var tiers = new List<TechProto>();
                bool taken = false;
                for (int t = 0; t < ranges.Count; t++) taken |= set.Exist(Base + line * 10 + t + 1);
                if (taken)
                {
                    Log?.LogWarning(Names[line] + ": tech ids " + (Base + line * 10 + 1) + "+ are taken by another mod, line skipped");
                    continue;
                }
                for (int t = 0; t < ranges.Count; t++)
                {
                    int cubes = Cubes(ranges[t][0]);
                    var items = new int[cubes];
                    var points = new int[cubes];
                    for (int c = 0; c < cubes; c++) { items[c] = TechProto.matrixIds[c]; points[c] = 20; }
                    var p = new TechProto
                    {
                        ID = Base + line * 10 + t + 1,
                        Name = Names[line],
                        Desc = Descs[line],
                        Conclusion = Conclusions[line],
                        Published = true,
                        IsLabTech = true,
                        IconPath = "",
                        IconTag = tag,
                        PreTechs = t == 0 ? new int[0] : new[] { tiers[t - 1].ID },
                        PreTechsImplicit = t == 0 && pre > 0 ? new[] { pre } : new int[0],
                        PreItem = new int[0],
                        Items = items,
                        ItemPoints = points,
                        HashNeeded = 0,
                        LevelCoef1 = 18000,  // hash per level 18000*(L + L^2): 36k at stage 1, 1.98M at stage 10
                        LevelCoef2 = 18000,
                        Level = ranges[t][0],
                        MaxLevel = ranges[t][1],
                        UnlockRecipes = new int[0],
                        UnlockFunctions = new int[0],
                        UnlockValues = new double[0],
                        AddItems = new int[0],
                        AddItemCounts = new int[0],
                        PropertyOverrideItems = new int[0],
                        PropertyItemCounts = new int[0],
                        PropertyOverrideItemArray = new IDCNT[0],
                        Position = new Vector2(x0 + t * dx, y0 - line * dy),
                    };
                    tiers.Add(p);
                }
                Tiers[line] = tiers.ToArray();
                added.AddRange(tiers);
            }
            if (added.Count == 0) return;

            var old = set.dataArray;
            set.Init(old.Length + added.Count);
            Array.Copy(old, set.dataArray, old.Length);
            for (int i = 0; i < added.Count; i++) set.dataArray[old.Length + i] = added[i];
            var index = new Dictionary<int, int>();  // not OnAfterDeserialize: it resets every translated name to its key
            for (int i = 0; i < set.dataArray.Length; i++) index[set.dataArray[i].ID] = i;
            Traverse.Create(set).Field("dataIndices").SetValue(index);
            if (set.Select(added[0].ID) != added[0]) throw new InvalidOperationException("tech index not rebuilt");
            foreach (var p in added) p.Preload();
            Retitle();
            for (int line = 0; line < 3; line++)
            {
                if (Tiers[line] == null) continue;
                var sprite = LoadIcon(Icons[line]);
                foreach (var p in Tiers[line]) { p.Preload2(); Traverse.Create(p).Field("_iconSprite").SetValue(sprite); }
            }
            Log?.LogInfo("Added " + added.Count + " upgrade techs at x " + x0 + " step " + dx + ", y " + y0 + " step " + dy + ", after tech " + pre);
        }

        // Name, Desc and Conclusion keep the English texts; the game shows these.
        public static void Retitle()
        {
            if (Tiers == null) return;
            foreach (var line in Tiers)
            {
                if (line == null) continue;
                foreach (var p in line)
                {
                    p.name = Lang.T(p.Name);
                    p.description = Lang.T(p.Desc);
                    p.conclusion = Lang.T(p.Conclusion);
                }
            }
        }

        // The tech that unlocks the distributor's recipe, so the lines open with it on any tech tree.
        static int DistributorTech()
        {
            var recipes = new HashSet<int>();
            foreach (var r in LDB.recipes.dataArray)
                if (r?.Results != null && Array.IndexOf(r.Results, Distributor) >= 0) recipes.Add(r.ID);
            foreach (var t in LDB.techs.dataArray)
                if (t?.UnlockRecipes != null)
                    foreach (int id in t.UnlockRecipes) if (recipes.Contains(id)) return t.ID;
            return 0;
        }

        // New rows under the lowest upgrade row, on the upgrade grid's own spacing and starting column.
        // Most common values, not extremes: a few off-grid nodes would otherwise squeeze the rows together.
        public static void Layout(TechProto[] techs, out float x0, out float dx, out float y0, out float dy)
        {
            float minY = float.MaxValue;
            var rowStart = new Dictionary<float, float>();
            var ys = new SortedSet<float>();
            var xs = new SortedSet<float>();
            foreach (var t in techs)
            {
                if (t == null || t.page != 1) continue;
                var p = t.Position;
                minY = Math.Min(minY, p.y);
                ys.Add(p.y);
                xs.Add(p.x);
                rowStart[p.y] = rowStart.TryGetValue(p.y, out float x) ? Math.Min(x, p.x) : p.x;
            }
            dx = CommonGap(xs, 4f);
            dy = CommonGap(ys, 4f);
            x0 = Mode(rowStart.Values, 0f);
            y0 = (minY == float.MaxValue ? 0f : minY) - dy;
        }

        static float CommonGap(SortedSet<float> values, float fallback)
        {
            var gaps = new List<float>();
            float last = float.NaN;
            foreach (float v in values) { if (!float.IsNaN(last) && v - last > 0.5f) gaps.Add(v - last); last = v; }
            return Mode(gaps, fallback);
        }

        static float Mode(IEnumerable<float> values, float fallback)
        {
            var counts = new Dictionary<float, int>();
            float best = fallback;
            int most = 0;
            foreach (float v in values)
            {
                counts[v] = counts.TryGetValue(v, out int n) ? n + 1 : 1;
                if (counts[v] > most || counts[v] == most && v < best) { most = counts[v]; best = v; }
            }
            return best;
        }

        static Sprite LoadIcon(string name)
        {
            using (var s = typeof(Tech).Assembly.GetManifestResourceStream(name))
            {
                if (s == null) return null;
                var bytes = new byte[s.Length];
                s.Read(bytes, 0, bytes.Length);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                tex.LoadImage(bytes);
                return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(GameHistoryData), nameof(GameHistoryData.NotifyTechUnlock))]
        static void Unlocked() => Dirty = true;

        [HarmonyPostfix, HarmonyPatch(typeof(DispenserComponent), nameof(DispenserComponent.Init))]
        static void InitPostfix(DispenserComponent __instance, PrefabDesc _desc) => __instance.energyMax = EnergyMax(_desc);

        // The game clamps the slider (and through its listener the setting) to the original maximum; keep the real setting.
        // The control panel's distributor inspector builds the same slider the same way.
        [HarmonyPrefix, HarmonyPatch(typeof(UIDispenserWindow), "OnDispenserIdChange")]
        static void ChargePrefix(UIDispenserWindow __instance, out long __state) => __state = ChargeSetting(__instance.factory, __instance.dispenserId, out _, out _);

        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "OnDispenserIdChange")]
        static void ChargePostfix(UIDispenserWindow __instance, long __state) =>
            KeepCharge(__instance.factory, __instance.dispenserId, __instance.maxChargePowerSlider, __state);

        [HarmonyPrefix, HarmonyPatch(typeof(UIControlPanelDispenserInspector), "OnDispenserIdChange")]
        static void PanelChargePrefix(UIControlPanelDispenserInspector __instance, out long __state) => __state = ChargeSetting(__instance.factory, __instance.dispenserId, out _, out _);

        [HarmonyPostfix, HarmonyPatch(typeof(UIControlPanelDispenserInspector), "OnDispenserIdChange")]
        static void PanelChargePostfix(UIControlPanelDispenserInspector __instance, long __state) =>
            KeepCharge(__instance.factory, __instance.dispenserId, __instance.maxChargePowerSlider, __state);

        static void KeepCharge(PlanetFactory f, int id, UnityEngine.UI.Slider slider, long before)
        {
            long now = ChargeSetting(f, id, out var power, out int pc);
            if (now < 0 || before < 0) return;
            slider.maxValue = (float)(slider.maxValue * ChargeScale);
            power.consumerPool[pc].workEnergyPerTick = before;
            slider.value = before / 5000f;  // listener writes the same setting back and refreshes the label
            power.consumerPool[pc].workEnergyPerTick = before;
        }

        static long ChargeSetting(PlanetFactory f, int id, out PowerSystem power, out int pc)
        {
            power = null; pc = 0;
            var pool = f?.transport?.dispenserPool;
            if (pool == null || id <= 0 || id >= pool.Length || pool[id] == null || pool[id].id != id || f.powerSystem == null) return -1;
            power = f.powerSystem;
            pc = pool[id].pcId;
            return pc > 0 ? power.consumerPool[pc].workEnergyPerTick : -1;
        }
    }
}
