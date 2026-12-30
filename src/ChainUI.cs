using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DeliveryItemChain
{
    // The distributor window gets a half-size item slot next to its own; it opens a replicator-style grid of every unlocked item.
    public static class ChainUI
    {
        const float Cell = 46f, CellH = 66f, Left = 20f, TabTop = 44f, Tab = 70f, GridTop = TabTop + Tab + 10f;
        const int MaxRows = 12, MaxCols = 17;  // beyond this the window would leave a 1080p screen
        static readonly Color Ink = new Color32(232, 246, 252, 255), Soft = new Color32(176, 208, 220, 255), Accent = new Color32(253, 150, 94, 255), AccentInk = new Color32(28, 14, 6, 255), Scrim = new Color32(4, 22, 30, 168), Well = new Color32(0, 10, 16, 150);
        static readonly Color[] Glass = { new Color32(167, 233, 255, 40), new Color32(167, 233, 255, 92), new Color32(167, 233, 255, 32), Ink };
        static readonly Color Faded = new Color(1f, 1f, 1f, 0.5f);

        // One half-size slot per host: the distributor window and the control panel's distributor inspector.
        sealed class Opener
        {
            public Image icon;
            public Text count;
            public UIButton tip;
            public GameObject white;
            public Func<PlanetFactory> factory;
            public Func<int> id;
            public Transform frame, layer;  // the chain window opens beside frame, as a child of layer
            public Text label;              // text template for the chain window
        }

        static Opener winOpener, panelOpener, active;  // active: the host the chain window edits

        static GameObject win;
        static RectTransform root;
        static Text title, hint, summary, labelTpl;
        static readonly UIButton[] languageButtons = new UIButton[3];
        static GameObject cellTpl;
        static readonly List<GameObject> tabs = new List<GameObject>();
        static readonly List<CellView> cells = new List<CellView>();
        static Dictionary<int, List<ItemProto>> pages;
        static int page, rows, cols;

        sealed class CellView
        {
            public GameObject go;
            public UIButton button;
            public Image icon;
            public InputField limit;
            public ItemProto proto;
        }

        static PlanetFactory Factory => active?.factory();
        static int HostId => active == null ? 0 : active.id();
        static DispenserComponent Dispenser => DispenserOf(Factory, HostId);
        static Chain Current => ChainOf(Factory, HostId);

        static DispenserComponent DispenserOf(PlanetFactory f, int id) => f == null || id <= 0 ? null : f.transport.dispenserPool[id];
        static Chain ChainOf(PlanetFactory f, int id) => f == null || id <= 0 ? null : Store.Get(f.planetId, id);

        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "_OnOpen")]
        static void OnOpen(UIDispenserWindow __instance)
        {
            if (winOpener == null)
            {
                var w = __instance;
                winOpener = BuildOpener(w.selectItemButton, w.playerModeText, () => w.factory, () => w.dispenserId, w.transform, w.transform.parent);
                ((RectTransform)winOpener.tip.transform).anchoredPosition = new Vector2(108f, -24f);  // the game slot is 64 tall from -8; this one is centred on it
                ((RectTransform)w.playerModeToggle.transform.parent).anchoredPosition += new Vector2(SlotShift, 0f);
            }
            RefreshOpeners();
        }

        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "OnDispenserIdChange")]
        static void OnIdChange(UIDispenserWindow __instance) => IdChanged(winOpener, __instance.dispenserId);

        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "_OnClose")]
        static void OnClose() { if (active == winOpener) Hide(); }

        [HarmonyPostfix, HarmonyPatch(typeof(UIControlPanelDispenserInspector), "_OnOpen")]
        static void PanelOpen(UIControlPanelDispenserInspector __instance)
        {
            if (panelOpener == null)
            {
                var w = __instance;
                var panel = w.GetComponentInParent<UIControlPanelWindow>();
                var layer = (panel != null ? panel.transform : w.transform).parent;
                panelOpener = BuildOpener(w.selectItemButton, w.playerModeText, () => w.factory, () => w.dispenserId, w.transform, layer);
                PlaceBeside((RectTransform)w.selectItemButton.transform, (RectTransform)panelOpener.tip.transform);
            }
            RefreshOpeners();
        }

        [HarmonyPostfix, HarmonyPatch(typeof(UIControlPanelDispenserInspector), "OnDispenserIdChange")]
        static void PanelIdChange(UIControlPanelDispenserInspector __instance) => IdChanged(panelOpener, __instance.dispenserId);

        [HarmonyPostfix, HarmonyPatch(typeof(UIControlPanelDispenserInspector), "_OnClose")]
        static void PanelClose() { if (active == panelOpener) Hide(); }

        // The inspector refreshes every frame; the slot is redrawn only when a chain changed.
        [HarmonyPostfix, HarmonyPatch(typeof(UIControlPanelDispenserInspector), "ValueToUI")]
        static void PanelValueToUI()
        {
            if (panelOpener != null && seenVersion != Store.Version) { seenVersion = Store.Version; RefreshOpeners(); }
        }

        [HarmonyPrefix, HarmonyPatch(typeof(UIControlPanelDispenserInspector), "SetWarningTipVisible")]
        static void PanelTipPrefix(UIControlPanelDispenserInspector __instance, ref int tipId) =>
            SkipEmptyItemTip(__instance.factory, __instance.dispenserId, __instance.powerSystem, ref tipId);

        static void IdChanged(Opener o, int id)
        {
            if (o == null) return;
            RefreshOpeners();
            if (active == o && win != null && win.activeSelf) { if (id > 0) RefreshCells(); else Hide(); }
        }

        static void Hide()
        {
            if (win != null) win.SetActive(false);
        }

        const float SlotShift = 28f;  // room for the half-size slot right of the game's filter slot

        // A half-size copy of the game's own filter slot; the caller places it.
        static Opener BuildOpener(UIButton slot, Text label, Func<PlanetFactory> factory, Func<int> id, Transform frame, Transform layer)
        {
            var o = new Opener { factory = factory, id = id, frame = frame, layer = layer, label = label };
            var src = slot.gameObject;
            var go = Object.Instantiate(src, src.transform.parent, false);
            go.name = "item-chain-slot";
            StripLocalizers(go);
            go.SetActive(true);
            var rt = (RectTransform)go.transform;
            rt.localScale = new Vector3(0.5f, 0.5f, 1f);
            o.white = rt.Find("white")?.gameObject;
            o.tip = go.GetComponent<UIButton>();
            o.tip.onClick += _ => Toggle(o);
            o.tip.onRightClick += _ => ResetChain(o);  // no X badge like the game slot: this one is half size
            o.tip.highlighted = false;  // the source may be locked by "recycle all" when copied
            if (o.tip.button != null) o.tip.button.interactable = true;
            o.tip.tips.itemId = 0;
            o.tip.tips.type = UIButton.ItemTipType.Other;
            if (o.tip.tips.corner == 0) o.tip.tips.corner = 2;
            o.tip.tips.width = 220;
            o.icon = NewImage(rt, new Vector2(54f, 54f));
            // The slot's only click target is its "white" empty-slot layer, hidden once the chain has items; the icon takes clicks instead.
            o.icon.raycastTarget = true;
            o.count = Object.Instantiate(label, rt, false);
            StripLocalizers(o.count.gameObject);
            o.count.material = null;
            o.count.raycastTarget = false;
            o.count.alignment = TextAnchor.LowerRight;
            o.count.fontSize = 24;  // drawn at half scale
            o.count.color = Ink;
            var cr = o.count.rectTransform;
            cr.anchorMin = Vector2.zero;
            cr.anchorMax = Vector2.one;
            cr.pivot = new Vector2(0.5f, 0.5f);
            cr.anchoredPosition = new Vector2(2f, -2f);
            cr.sizeDelta = Vector2.zero;
            return o;
        }

        // The inspector's layout is read from the scene, not known here: the new slot goes right of the game slot,
        // vertically centred, and every sibling right of the game slot on its height moves over (the inspector keeps their x).
        static void PlaceBeside(RectTransform slot, RectTransform opener)
        {
            var s = new Vector3[4];
            var b = new Vector3[4];
            var c = new Vector3[4];
            slot.GetWorldCorners(s);
            float edge = s[2].x - (s[2].x - s[0].x) * 0.05f;
            var moved = new List<string>();
            foreach (Transform t in slot.parent)
            {
                if (t == slot || t == opener || !(t is RectTransform r)) continue;
                r.GetWorldCorners(c);
                if (c[0].x < edge || c[0].y >= s[1].y || c[1].y <= s[0].y) continue;
                r.anchoredPosition += new Vector2(SlotShift, 0f);
                moved.Add(t.name);
            }
            opener.GetWorldCorners(b);
            float gap = (s[2].x - s[0].x) / 16f;
            opener.position += new Vector3(s[2].x + gap - b[0].x, (s[0].y + s[1].y - b[0].y - b[1].y) / 2f, 0f);
            Tech.Log?.LogInfo("Control panel chain slot placed; moved right: " + (moved.Count == 0 ? "nothing" : string.Join(", ", moved.ToArray())));
        }

        // The game puts the storage mode box back at x 120 on every refresh.
        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "ValueToUI")]
        static void AfterValueToUI(UIDispenserWindow __instance)
        {
            // A warning shown here while the game had none: give it the 37 px row the game adds for its own warnings.
            if (forcedTip)
            {
                forcedTip = false;
                ((RectTransform)__instance.transform).sizeDelta += new Vector2(0f, 37f);
            }
            if (winOpener == null) return;
            __instance.storageModeBox.anchoredPosition += new Vector2(SlotShift, 0f);
            if (seenVersion != Store.Version) { seenVersion = Store.Version; RefreshOpeners(); }  // guess button, load, other edits
        }

        static int seenVersion = -1;
        static bool forcedTip;  // set by SetWarningTipVisible, which ValueToUI calls before sizing the window

        [HarmonyPrefix, HarmonyPatch(typeof(UIDispenserWindow), "SetWarningTipVisible")]
        static void TipPrefix(UIDispenserWindow __instance, ref int tipId) =>
            SkipEmptyItemTip(__instance.factory, __instance.dispenserId, __instance.powerSystem, ref tipId);

        // Own item empty while the chain carries items: not an error, so the game's next warning (or none) shows instead.
        static void SkipEmptyItemTip(PlanetFactory f, int id, PowerSystem ps, ref int tipId)
        {
            var d = DispenserOf(f, id);
            if (tipId != 2 || d == null || ps == null || (ChainOf(f, id)?.Items.Length ?? 0) == 0) return;
            if (d.idleCourierCount + d.workCourierCount == 0) { tipId = 3; return; }
            if (d.holdupItemCount > 0) { tipId = 5; return; }
            int net = ps.consumerPool[d.pcId].networkId;
            var pn = net > 0 ? ps.netPool[net] : null;
            tipId = (pn != null ? (float)pn.consumerRatio : 0f) < 0.0001f && d.energy < 100000 ? 4 : 0;
        }

        // The guess button shows while either slot is empty and the depot has something to fill it with.
        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "SetWarningTipVisible")]
        static void TipPostfix(UIDispenserWindow __instance, int tipId)
        {
            forcedTip = false;
            var d = DispenserOf(__instance.factory, __instance.dispenserId);
            if (d == null) return;
            var chain = ChainOf(__instance.factory, __instance.dispenserId);
            bool show = tipId == 2 || Pairing.CanGuess(d, chain, Tech.Capacity);
            forcedTip = show && tipId == 0;
            if (show && tipId == 0)
            {
                __instance.warningTipBox.gameObject.SetActive(true);
                __instance.warningTipText.text = Lang.T(d.filter == 0 ? "Distributor item empty"
                    : (chain == null || chain.Items.Length == 0 ? "Item chain empty" : "Unchained items in depot"));
            }
            __instance.guessFilterButton.gameObject.SetActive(show);
            __instance.warningTipTextTrans.sizeDelta = new Vector2(show ? 255 : 364, __instance.warningTipTextTrans.sizeDelta.y);
        }

        static void RefreshOpeners()
        {
            if (winOpener != null) RefreshOpener(winOpener);
            if (panelOpener != null) RefreshOpener(panelOpener);
        }

        static void RefreshOpener(Opener o)
        {
            var c = ChainOf(o.factory(), o.id());
            int n = c?.Items.Length ?? 0;
            var first = n > 0 ? LDB.items.Select(c.Items[0]) : null;
            o.icon.sprite = first?.iconSprite;
            o.icon.enabled = first != null;
            if (o.white != null) o.white.SetActive(first == null);
            o.count.text = n > 1 ? n.ToString(CultureInfo.InvariantCulture) : "";
            var sb = new StringBuilder();
            if (n == 0) sb.Append(Lang.T("No chain items."));
            for (int i = 0; i < n; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(Lang.F(c.Limits[i] > 0 ? "{0}  max {1}" : "{0}  unlimited", LDB.items.Select(c.Items[i])?.name ?? "#" + c.Items[i], c.Limits[i].ToString("N0", CultureInfo.InvariantCulture)));
            }
            sb.Append("\n\n" + Lang.T("Mouse Left Click: Open Filter\nMouse Right Click: Reset Filter"));
            o.tip.tips.tipTitle = Lang.T("Item Chain");
            o.tip.tips.tipText = sb.ToString();
        }

        static void Toggle(Opener o)
        {
            if (win != null && win.activeSelf && active == o) { Hide(); return; }
            active = o;
            if (Dispenser == null) return;
            if (win == null) BuildWindow();
            if (root.parent != o.layer) root.SetParent(o.layer, false);
            LoadPages();
            Layout();
            win.SetActive(true);
            win.transform.SetAsLastSibling();
            // Left of the host window, top edges level, by real corners in case another mod resized either.
            var a = new Vector3[4];
            var b = new Vector3[4];
            ((RectTransform)o.frame).GetWorldCorners(a);
            root.GetWorldCorners(b);
            float gap = 10f * root.lossyScale.x;
            root.position += new Vector3(a[1].x - gap - b[2].x, a[1].y - b[1].y, 0f);
            // Kept on screen: with the host window near the left edge it opens on the right side instead.
            var canvas = root.GetComponentInParent<Canvas>()?.rootCanvas;
            if (canvas == null) return;
            var c = new Vector3[4];
            ((RectTransform)canvas.transform).GetWorldCorners(c);
            root.GetWorldCorners(b);
            if (b[0].x < c[0].x) root.position += new Vector3(a[2].x + gap - b[0].x, 0f, 0f);
            root.GetWorldCorners(b);
            if (b[2].x > c[2].x) root.position += new Vector3(c[2].x - b[2].x, 0f, 0f);
            if (b[0].y < c[0].y) root.position += new Vector3(0f, c[0].y - b[0].y, 0f);
        }

        // Same rule as the game's item picker: placed in a grid and unlocked by research; soil pile is never paired.
        // Item page -> the replicator's tab for it: its two own tabs plus CommonAPI's (GenesisBook's extra pages).
        static Dictionary<int, GameObject> ReplicatorTabs()
        {
            var rep = UIRoot.instance.uiGame.replicator;
            var found = new Dictionary<int, GameObject>();
            if (rep == null) return found;
            foreach (var mb in rep.GetComponentsInChildren<MonoBehaviour>(true))
                if (mb != null && mb.GetType().Name == "UITabButton") found[Traverse.Create(mb).Field<int>("tabIndex").Value] = mb.gameObject;
            if (rep.typeButton1 != null) found[1] = rep.typeButton1.gameObject;
            if (rep.typeButton2 != null) found[2] = rep.typeButton2.gameObject;
            return found;
        }

        static void LoadPages()
        {
            pages = new Dictionary<int, List<ItemProto>>();
            rows = cols = 1;
            var history = GameMain.history;
            foreach (var p in LDB.items.dataArray)
            {
                if (p == null || p.GridIndex < 1101 || p.ID == Pairing.Sand || !history.ItemUnlocked(p.ID)) continue;
                int type = p.GridIndex / 1000;
                if (!pages.TryGetValue(type, out var list)) pages[type] = list = new List<ItemProto>();
                list.Add(p);
                if (!Fits(p.GridIndex)) continue;
                rows = Math.Max(rows, p.GridIndex % 1000 / 100);
                cols = Math.Max(cols, p.GridIndex % 100);
            }
            // Items a mod placed outside the grid take free cells of their page; rows are added until every page has room.
            foreach (var all in pages.Values) while (rows * cols < all.Count && rows < MaxRows) rows++;
            if (!pages.ContainsKey(page)) page = 0;
            if (page == 0) foreach (int k in pages.Keys) if (page == 0 || k < page) page = k;
        }

        // Inside the window's grid; the rest would leave the screen at their own place.
        public static bool Fits(int gridIndex)
        {
            int row = gridIndex % 1000 / 100 - 1, col = gridIndex % 100 - 1;
            return row >= 0 && col >= 0 && row < MaxRows && col < MaxCols;
        }

        static void Layout()
        {
            // Wide enough for the grid, and for the tabs with the language buttons right of them.
            float width = Math.Max(cols * Cell + 2 * Left, Math.Max(420f, Left + pages.Count * (Tab + 2f) + 190f)), height = GridTop + rows * CellH + 44f;
            root.sizeDelta = new Vector2(width, height);
            foreach (var t in tabs) Object.Destroy(t);
            tabs.Clear();
            var keys = new List<int>(pages.Keys);
            keys.Sort();
            var replicatorTabs = ReplicatorTabs();
            for (int i = 0; i < keys.Count; i++)
            {
                int key = keys[i];
                var pos = new Vector2(Left + i * (Tab + 2f), -TabTop);
                GameObject tab;
                if (replicatorTabs.TryGetValue(key, out var src))
                {
                    // The replicator's own tab, icon and translated label included; its click event is not copied.
                    tab = Object.Instantiate(src, root, false);
                    tab.SetActive(true);
                    var rt = (RectTransform)tab.transform;
                    rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
                    rt.anchoredPosition = pos;
                    rt.sizeDelta = new Vector2(Tab, Tab);
                    tab.GetComponentInChildren<UIButton>(true).onClick += _ => { page = key; Layout(); };
                }
                else
                {
                    var first = pages[key][0];
                    foreach (var p in pages[key]) if (p.GridIndex < first.GridIndex) first = p;
                    tab = NewButton(root, pos, new Vector2(Tab, Tab), () => { page = key; Layout(); });
                    NewImage(tab.transform, new Vector2(32f, 32f)).sprite = first.iconSprite;
                }
                var ub = tab.GetComponentInChildren<UIButton>(true);
                ub.highlighted = key == page;  // same selected look as the replicator
                if (ub.button != null) ub.button.interactable = key != page;
                tabs.Add(tab);
            }
            for (int i = cells.Count; i < rows * cols; i++) cells.Add(NewCell());
            for (int i = 0; i < cells.Count; i++)
            {
                var v = cells[i];
                if (v.proto != null && v.limit != null && v.limit.isFocused)
                {
                    var f = Factory;
                    if (f != null && Dispenser != null)
                        Store.Set(f.planetId, HostId, (Current ?? new Chain(new int[0], new int[0])).WithLimit(v.proto.ID, Chain.ParseLimit(v.limit.text)));
                }
                v.proto = null;
                v.go.SetActive(false);
                ((RectTransform)v.go.transform).anchoredPosition = new Vector2(Left + i % cols * Cell, -GridTop - i / cols * CellH);
            }
            int free = 0;
            if (pages.TryGetValue(page, out var items))
                foreach (bool fits in new[] { true, false })  // grid items first, then the ones outside it into free cells
                    foreach (var p in items)
                    {
                        if (Fits(p.GridIndex) != fits) continue;
                        if (!fits) while (free < rows * cols && cells[free].proto != null) free++;
                        if (!fits && free >= rows * cols) break;
                        var v = cells[fits ? (p.GridIndex % 1000 / 100 - 1) * cols + p.GridIndex % 100 - 1 : free];
                        v.proto = p;
                        v.go.SetActive(true);
                        v.icon.sprite = p.iconSprite;
                        v.button.tips.itemId = p.ID;
                    }
            RefreshCells();
        }

        static void RefreshCells()
        {
            var c = Current;
            foreach (var v in cells)
            {
                if (v.proto == null) continue;
                bool on = c != null && c.Has(v.proto.ID);
                v.icon.color = on ? Color.white : Faded;
                v.button.highlighted = on;
                v.limit.gameObject.SetActive(on);
                if (on && !v.limit.isFocused)
                {
                    int limit = c.Limit(v.proto.ID);
                    v.limit.text = limit > 0 ? limit.ToString(CultureInfo.InvariantCulture) : "";
                }
            }
            int n = c?.Extra(Dispenser?.filter ?? 0) ?? 0;
            summary.text = Lang.F("{0} / {1} chained items", n, Tech.Capacity);
            RefreshOpeners();
        }

        static void Pick(int item)
        {
            var c = Current ?? new Chain(new int[0], new int[0]);
            int filter = Dispenser?.filter ?? 0;
            if (!c.Has(item) && item != filter && c.Extra(filter) >= Tech.Capacity)
            {
                UIRealtimeTip.Popup(Lang.F("Chain is full: research {0} for more ({1}/{2})", Lang.T("Distributor Item Chain"), Tech.Capacity, Tech.MaxStage), false);
                return;
            }
            Apply(x => x.Toggle(item));
        }

        static void Apply(Func<Chain, Chain> change)
        {
            var f = Factory;
            if (f == null || Dispenser == null) return;
            Store.Set(f.planetId, HostId, change(Current ?? new Chain(new int[0], new int[0])));
            f.transport.RefreshDispenserTraffic(0);  // keyId 0 rebuilds pairs without recalling bots already flying
            RefreshCells();
        }

        static void ResetChain(Opener o)
        {
            var f = o.factory();
            int id = o.id();
            if (DispenserOf(f, id) == null || ChainOf(f, id) == null) return;
            Store.Set(f.planetId, id, null);
            f.transport.RefreshDispenserTraffic(0);
            if (win != null && win.activeSelf && active == o) RefreshCells(); else RefreshOpeners();  // RefreshCells needs the built window
        }

        static CellView NewCell()
        {
            var v = new CellView();
            v.go = new GameObject("cell", typeof(RectTransform));
            var rt = (RectTransform)v.go.transform;
            rt.SetParent(root, false);
            Place(rt, Vector2.zero, new Vector2(Cell, CellH));
            var btn = NewButton(rt, new Vector2(2f, 0f), new Vector2(42f, 42f), () => { if (v.proto != null) Pick(v.proto.ID); });
            v.button = btn.GetComponent<UIButton>();
            v.button.tips.type = UIButton.ItemTipType.Item;
            v.button.tips.tipTitle = "";
            v.button.tips.corner = 2;
            v.button.tips.delay = 0.4f;
            v.icon = NewImage(btn.transform, new Vector2(36f, 36f));
            v.limit = NewField(rt, new Vector2(1f, -45f), new Vector2(44f, 18f));
            v.limit.onEndEdit.AddListener(text => { if (v.proto != null) Apply(c => c.WithLimit(v.proto.ID, Chain.ParseLimit(text))); });
            return v;
        }

        // Frame from the generator window like the author's other windows; contents rebuilt by Layout.
        static void BuildWindow()
        {
            var src = UIRoot.instance.uiGame.generatorWindow.transform;
            cellTpl = src.Find("ray-receiver/switch-button-1").gameObject;
            win = Object.Instantiate(src.gameObject, active.layer, false);
            win.name = "DeliveryItemChain";
            Object.DestroyImmediate(win.GetComponent<UIPowerGeneratorWindow>());
            foreach (Transform c in win.transform) if (c.name != "panel-bg") Object.Destroy(c.gameObject);
            var box = (RectTransform)win.transform.Find("panel-bg/btn-box");
            Object.DestroyImmediate(box.Find("menu-wnd-btn").gameObject);
            // 48 wide keeps the frame's slanted left end outside the 32-wide hover area; right edge and X stay where the game has them.
            box.sizeDelta = new Vector2(48f, box.sizeDelta.y);
            box.anchoredPosition += new Vector2(8f, 0f);
            ((RectTransform)box.Find("close-wnd-btn")).anchoredPosition = new Vector2(8f, 0f);
            StripLocalizers(win);
            Backdrop(win.transform.Find("panel-bg"));
            var close = win.transform.Find("panel-bg/btn-box/close-wnd-btn").GetComponent<Button>();
            close.onClick = new Button.ButtonClickedEvent();
            close.onClick.AddListener(Hide);
            title = win.transform.Find("panel-bg/title-text").GetComponent<Text>();
            root = (RectTransform)win.transform;

            labelTpl = active.label;
            summary = NewText(labelTpl, root, new Vector2(-34f, -84f), new Vector2(200f, 24f), TextAnchor.MiddleRight);
            var sr = summary.rectTransform;
            sr.anchorMin = sr.anchorMax = sr.pivot = new Vector2(1f, 1f);
            hint = NewText(labelTpl, root, new Vector2(Left, 14f), new Vector2(600f, 24f), TextAnchor.MiddleLeft);
            var hr = hint.rectTransform;
            hr.anchorMin = hr.anchorMax = hr.pivot = new Vector2(0f, 0f);
            hint.fontSize = 12;
            var names = new[] { "EN", "中文", "TR" };
            for (int i = 0; i < names.Length; i++)
            {
                var l = (Language)i;
                var go = NewButton(root, Vector2.zero, new Vector2(46f, 24f), () => SetLanguage(l));
                var rt = (RectTransform)go.transform;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);  // the window's width follows the item grid
                rt.anchoredPosition = new Vector2(-34f - (names.Length - 1 - i) * 50f, -56f);
                var label = go.GetComponentInChildren<Text>(true);
                label.text = names[i];
                label.color = Ink;
                label.fontSize = 14;
                label.alignment = TextAnchor.MiddleCenter;
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = Vector2.one;
                label.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                label.rectTransform.anchoredPosition = label.rectTransform.sizeDelta = Vector2.zero;
                languageButtons[i] = go.GetComponent<UIButton>();
                foreach (var t in languageButtons[i].transitions) if (t.target != null && !(t.target is Text)) t.highlightColorOverride = Accent;
            }
            Relabel();
            win.SetActive(false);
        }

        static void SetLanguage(Language l)
        {
            if (l == Lang.Current) return;
            Plugin.language.Value = Lang.Current = l;
            Tech.Retitle();
            Relabel();
            RefreshCells();
        }

        static void Relabel()
        {
            title.text = Lang.T("Item Chain");
            hint.text = Lang.T("Click an item to add or remove it. Box under an item: most this depot holds; empty = unlimited.");
            for (int i = 0; i < languageButtons.Length; i++) languageButtons[i].highlighted = i == (int)Lang.Current;
        }

        static GameObject NewButton(Transform parent, Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            var go = Object.Instantiate(cellTpl, parent, false);
            StripLocalizers(go);
            go.SetActive(true);
            Place((RectTransform)go.transform, pos, size);
            foreach (var t in go.GetComponentsInChildren<Text>(true)) t.text = "";
            var b = go.GetComponent<Button>();
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(onClick);
            var ub = go.GetComponent<UIButton>();
            ub.tips.tipTitle = "";
            ub.tips.tipText = "";
            Style(go, Glass);
            return go;
        }

        static Image NewImage(Transform parent, Vector2 size)
        {
            var img = new GameObject("icon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            img.transform.SetParent(parent, false);
            img.rectTransform.anchorMin = img.rectTransform.anchorMax = img.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            img.rectTransform.sizeDelta = size;
            img.raycastTarget = false;
            return img;
        }

        static Text NewText(Text tpl, Transform parent, Vector2 pos, Vector2 size, TextAnchor alignment)
        {
            var t = Object.Instantiate(tpl, parent, false);
            StripLocalizers(t.gameObject);
            Place(t.rectTransform, pos, size);
            t.material = null;  // template materials overdrive bright colours into a glow
            t.alignment = alignment;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.raycastTarget = false;
            t.color = Soft;
            t.text = "";
            return t;
        }

        static InputField NewField(Transform parent, Vector2 pos, Vector2 size)
        {
            var bg = new GameObject("limit", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            bg.transform.SetParent(parent, false);
            Place(bg.rectTransform, pos, size);
            bg.color = Well;
            var text = NewText(labelTpl, bg.transform, new Vector2(2f, 0f), new Vector2(size.x - 4f, size.y), TextAnchor.MiddleCenter);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.supportRichText = false;
            text.fontSize = 11;
            text.color = Ink;
            var hint = NewText(labelTpl, bg.transform, new Vector2(2f, 0f), new Vector2(size.x - 4f, size.y), TextAnchor.MiddleCenter);
            hint.fontSize = 12;
            hint.text = "∞";
            var field = bg.gameObject.AddComponent<InputField>();
            field.textComponent = text;
            field.placeholder = hint;
            field.targetGraphic = bg;
            field.contentType = InputField.ContentType.IntegerNumber;
            field.characterLimit = 9;
            field.caretColor = Ink;
            field.selectionColor = new Color32(253, 150, 94, 110);
            return field;
        }

        static void Style(GameObject go, Color[] palette)
        {
            var ub = go.GetComponent<UIButton>();
            if (ub.transitions != null) foreach (var t in ub.transitions)
            {
                if (t.target == null) continue;
                bool isText = t.target is Text;
                t.normalColor = t.disabledColor = isText ? palette[3] : palette[0];
                t.mouseoverColor = isText ? palette[3] : palette[1];
                t.pressedColor = isText ? palette[3] : palette[2];
                t.highlightColorOverride = isText ? AccentInk : new Color(Accent.r, Accent.g, Accent.b, 0.45f);
                t.alphaOnly = false;
                t.mouseoverSize = t.pressedSize = t.highlightSizeMultiplier = 1f;
            }
            ub.highlighted = false;
            go.GetComponent<Button>().transition = Selectable.Transition.None;
            var fill = go.GetComponent<Image>();
            fill.material = null;  // the widget material boosts alpha
            fill.color = palette[0];
        }

        static void Backdrop(Transform panel)
        {
            var bg = panel.GetComponent<Image>();
            var scrim = new GameObject("scrim", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            scrim.transform.SetParent(panel, false);
            scrim.transform.SetAsFirstSibling();
            scrim.rectTransform.anchorMin = Vector2.zero;
            scrim.rectTransform.anchorMax = Vector2.one;
            scrim.rectTransform.anchoredPosition = scrim.rectTransform.sizeDelta = Vector2.zero;
            scrim.sprite = bg.sprite;
            scrim.type = bg.type;
            scrim.color = Scrim;
            scrim.raycastTarget = false;
        }

        static void Place(RectTransform rt, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one;
        }

        static void StripLocalizers(GameObject go)
        {
            foreach (var l in go.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(l);
        }
    }
}
