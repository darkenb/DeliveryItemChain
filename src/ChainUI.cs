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

        static UIDispenserWindow host;
        static Image openIcon;
        static Text openCount;
        static UIButton openTip;
        static GameObject openWhite;

        static GameObject win;
        static RectTransform root;
        static Text summary;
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

        static PlanetFactory Factory => host == null ? null : host.factory;
        static DispenserComponent Dispenser
        {
            get
            {
                var f = Factory;
                int id = host == null ? 0 : host.dispenserId;
                return f == null || id <= 0 ? null : f.transport.dispenserPool[id];
            }
        }
        static Chain Current => Factory == null ? null : Store.Get(Factory.planetId, host.dispenserId);

        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "_OnOpen")]
        static void OnOpen(UIDispenserWindow __instance)
        {
            host = __instance;
            if (openIcon == null) BuildOpener(__instance);
            RefreshOpener();
        }

        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "OnDispenserIdChange")]
        static void OnIdChange(UIDispenserWindow __instance)
        {
            host = __instance;
            if (openIcon == null) return;
            RefreshOpener();
            if (win != null && win.activeSelf) { if (__instance.dispenserId > 0) RefreshCells(); else Hide(); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "_OnClose")]
        static void OnClose() => Hide();

        static void Hide()
        {
            if (win != null) win.SetActive(false);
        }

        const float SlotShift = 28f;  // room for the half-size slot right of the game's filter slot

        // A half-size copy of the game's own filter slot, right next to it; the mode boxes move over to make room.
        static void BuildOpener(UIDispenserWindow w)
        {
            var src = w.selectItemButton.gameObject;
            var go = Object.Instantiate(src, src.transform.parent, false);
            go.name = "item-chain-slot";
            StripLocalizers(go);
            go.SetActive(true);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = new Vector2(108f, -24f);  // the game slot is 64 tall from -8; this one is centred on it
            rt.localScale = new Vector3(0.5f, 0.5f, 1f);
            openWhite = rt.Find("white")?.gameObject;
            openTip = go.GetComponent<UIButton>();
            openTip.onClick += _ => Toggle();
            openTip.onRightClick += _ => ResetChain();  // no X badge like the game slot: this one is half size
            openTip.highlighted = false;  // the source may be locked by "recycle all" when copied
            if (openTip.button != null) openTip.button.interactable = true;
            openTip.tips.itemId = 0;
            openTip.tips.type = UIButton.ItemTipType.Other;
            if (openTip.tips.corner == 0) openTip.tips.corner = 2;
            openTip.tips.width = 220;
            openIcon = NewImage(rt, new Vector2(54f, 54f));
            // The slot's only click target is its "white" empty-slot layer, hidden once the chain has items; the icon takes clicks instead.
            openIcon.raycastTarget = true;
            openCount = Object.Instantiate(w.playerModeText, rt, false);
            StripLocalizers(openCount.gameObject);
            openCount.material = null;
            openCount.raycastTarget = false;
            openCount.alignment = TextAnchor.LowerRight;
            openCount.fontSize = 24;  // drawn at half scale
            openCount.color = Ink;
            var cr = openCount.rectTransform;
            cr.anchorMin = Vector2.zero;
            cr.anchorMax = Vector2.one;
            cr.pivot = new Vector2(0.5f, 0.5f);
            cr.anchoredPosition = new Vector2(2f, -2f);
            cr.sizeDelta = Vector2.zero;
            ((RectTransform)w.playerModeToggle.transform.parent).anchoredPosition += new Vector2(SlotShift, 0f);
        }

        // The game puts the storage mode box back at x 120 on every refresh.
        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "ValueToUI")]
        static void AfterValueToUI(UIDispenserWindow __instance)
        {
            if (openIcon == null) return;
            __instance.storageModeBox.anchoredPosition += new Vector2(SlotShift, 0f);
            if (seenVersion != Store.Version) { seenVersion = Store.Version; RefreshOpener(); }  // guess button, load, other edits
        }

        static int seenVersion = -1;

        // Own item empty while the chain carries items: not an error, so the game's next warning (or none) shows instead.
        [HarmonyPrefix, HarmonyPatch(typeof(UIDispenserWindow), "SetWarningTipVisible")]
        static void TipPrefix(UIDispenserWindow __instance, ref int tipId)
        {
            var d = Dispenser;
            if (tipId != 2 || d == null || (Current?.Items.Length ?? 0) == 0) return;
            if (d.idleCourierCount + d.workCourierCount == 0) { tipId = 3; return; }
            if (d.holdupItemCount > 0) { tipId = 5; return; }
            var ps = __instance.powerSystem;
            int net = ps.consumerPool[d.pcId].networkId;
            var pn = net > 0 ? ps.netPool[net] : null;
            tipId = (pn != null ? (float)pn.consumerRatio : 0f) < 0.0001f && d.energy < 100000 ? 4 : 0;
        }

        // The guess button shows while either slot is empty and the depot has something to fill it with.
        [HarmonyPostfix, HarmonyPatch(typeof(UIDispenserWindow), "SetWarningTipVisible")]
        static void TipPostfix(UIDispenserWindow __instance, int tipId)
        {
            var d = Dispenser;
            if (d == null) return;
            bool show = tipId == 2 || Pairing.CanGuess(d, Current, Tech.Capacity);
            if (show && tipId == 0)
            {
                __instance.warningTipBox.gameObject.SetActive(true);
                __instance.warningTipText.text = d.filter == 0 ? "Distributor item empty" : "Item chain empty";
            }
            __instance.guessFilterButton.gameObject.SetActive(show);
            __instance.warningTipTextTrans.sizeDelta = new Vector2(show ? 255 : 364, __instance.warningTipTextTrans.sizeDelta.y);
        }

        static void RefreshOpener()
        {
            var c = Current;
            int n = c?.Items.Length ?? 0;
            var first = n > 0 ? LDB.items.Select(c.Items[0]) : null;
            openIcon.sprite = first?.iconSprite;
            openIcon.enabled = first != null;
            if (openWhite != null) openWhite.SetActive(first == null);
            openCount.text = n > 1 ? n.ToString(CultureInfo.InvariantCulture) : "";
            var sb = new StringBuilder();
            if (n == 0) sb.Append("No chain items.");
            for (int i = 0; i < n; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(LDB.items.Select(c.Items[i])?.name ?? "#" + c.Items[i]);
                sb.Append(c.Limits[i] > 0 ? "  max " + c.Limits[i].ToString("N0", CultureInfo.InvariantCulture) : "  unlimited");
            }
            sb.Append("\n\nMouse Left Click: Open Filter\nMouse Right Click: Reset Filter");
            openTip.tips.tipTitle = "Item chain";
            openTip.tips.tipText = sb.ToString();
        }

        static void Toggle()
        {
            if (win != null && win.activeSelf) { Hide(); return; }
            if (Dispenser == null) return;
            if (win == null) BuildWindow();
            LoadPages();
            Layout();
            win.SetActive(true);
            win.transform.SetAsLastSibling();
            // Left of the distributor window, top edges level, by real corners in case another mod resized either.
            var a = new Vector3[4];
            var b = new Vector3[4];
            ((RectTransform)host.transform).GetWorldCorners(a);
            root.GetWorldCorners(b);
            float gap = 10f * root.lossyScale.x;
            root.position += new Vector3(a[1].x - gap - b[2].x, a[1].y - b[1].y, 0f);
            // Kept on screen: with the distributor window near the left edge it opens on the right side instead.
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
            float width = Math.Max(cols * Cell + 2 * Left, 420f), height = GridTop + rows * CellH + 44f;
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
            summary.text = n + " / " + Tech.Capacity + " chained items";
            RefreshOpener();
        }

        static void Pick(int item)
        {
            var c = Current ?? new Chain(new int[0], new int[0]);
            int filter = Dispenser?.filter ?? 0;
            if (!c.Has(item) && item != filter && c.Extra(filter) >= Tech.Capacity)
            {
                UIRealtimeTip.Popup("Chain is full: research Distributor Item Chain for more (" + Tech.Capacity + "/" + Tech.MaxStage + ")", false);
                return;
            }
            Apply(x => x.Toggle(item));
        }

        static void Apply(Func<Chain, Chain> change)
        {
            var f = Factory;
            if (f == null || Dispenser == null) return;
            Store.Set(f.planetId, host.dispenserId, change(Current ?? new Chain(new int[0], new int[0])));
            f.transport.RefreshDispenserTraffic(0);  // keyId 0 rebuilds pairs without recalling bots already flying
            RefreshCells();
        }

        static void ResetChain()
        {
            var f = Factory;
            if (f == null || Dispenser == null || Current == null) return;
            Store.Set(f.planetId, host.dispenserId, null);
            f.transport.RefreshDispenserTraffic(0);
            if (win != null && win.activeSelf) RefreshCells(); else RefreshOpener();  // RefreshCells needs the built window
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
            win = Object.Instantiate(src.gameObject, host.transform.parent, false);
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
            var title = win.transform.Find("panel-bg/title-text").GetComponent<Text>();
            title.text = "Item Chain";
            root = (RectTransform)win.transform;

            var labelTpl = host.playerModeText;
            summary = NewText(labelTpl, root, new Vector2(-40f, -58f), new Vector2(200f, 24f), TextAnchor.MiddleRight);
            var sr = summary.rectTransform;
            sr.anchorMin = sr.anchorMax = sr.pivot = new Vector2(1f, 1f);
            var hint = NewText(labelTpl, root, new Vector2(Left, 14f), new Vector2(600f, 24f), TextAnchor.MiddleLeft);
            var hr = hint.rectTransform;
            hr.anchorMin = hr.anchorMax = hr.pivot = new Vector2(0f, 0f);
            hint.text = "Click an item to add or remove it. Box under an item: most this depot holds; empty = unlimited.";
            hint.fontSize = 12;
            win.SetActive(false);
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
            var text = NewText(host.playerModeText, bg.transform, new Vector2(2f, 0f), new Vector2(size.x - 4f, size.y), TextAnchor.MiddleCenter);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.supportRichText = false;
            text.fontSize = 11;
            text.color = Ink;
            var hint = NewText(host.playerModeText, bg.transform, new Vector2(2f, 0f), new Vector2(size.x - 4f, size.y), TextAnchor.MiddleCenter);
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
