using System.Collections.Generic;

namespace DeliveryItemChain
{
    public enum Language { English, Chinese, Turkish }

    // The mod's own texts; the English text is the key. Item names are the game's.
    public static class Lang
    {
        public static Language Current = Language.English;

        // English -> { Chinese, Turkish }
        static readonly Dictionary<string, string[]> texts = new Dictionary<string, string[]>
        {
            ["Item Chain"] = new[] { "物品链", "Ürün zinciri" },
            ["{0} / {1} chained items"] = new[] { "已链接 {0} / {1} 种物品", "Zincirde {0} / {1} ürün" },
            ["Click an item to add or remove it. Box under an item: most this depot holds; empty = unlimited."] = new[] { "点击物品可添加或移除。物品下方的框：此仓库的存放上限；留空 = 不限。", "Eklemek ya da çıkarmak için ürüne tıkla. Altındaki kutu: depodaki en fazla miktar; boş = sınırsız." },
            ["Chain is full: research {0} for more ({1}/{2})"] = new[] { "物品链已满：研究“{0}”可增加上限（{1}/{2}）", "Zincir dolu: fazlası için {0} araştır ({1}/{2})" },
            ["No chain items."] = new[] { "物品链为空。", "Zincirde ürün yok." },
            ["{0}  max {1}"] = new[] { "{0}  上限 {1}", "{0}  en fazla {1}" },
            ["{0}  unlimited"] = new[] { "{0}  不限", "{0}  sınırsız" },
            ["Mouse Left Click: Open Filter\nMouse Right Click: Reset Filter"] = new[] { "鼠标左键：打开物品链\n鼠标右键：清空物品链", "Sol tık: zinciri aç\nSağ tık: zinciri temizle" },
            ["Distributor item empty"] = new[] { "配送器未设置物品", "Dağıtıcının ürünü boş" },
            ["Item chain empty"] = new[] { "物品链为空", "Ürün zinciri boş" },
            ["Unchained items in depot"] = new[] { "仓库中有未链接的物品", "Depoda zincirde olmayan ürün var" },
            ["Cancel Copy Settings  [Right Click]"] = new[] { "取消复制设置  [鼠标右键]", "Ayar kopyalamayı iptal et  [Sağ tık]" },
            ["Distributor Item Chain"] = new[] { "配送器物品链", "Dağıtıcı Ürün Zinciri" },
            ["Distributor Charge Power"] = new[] { "配送器充能功率", "Dağıtıcı Şarj Gücü" },
            ["Distributor Energy Storage"] = new[] { "配送器储能", "Dağıtıcı Enerji Deposu" },
            ["Each stage lets a logistics distributor chain one more item next to its own filter. Stage 1 is known from the start; stage 10 allows 10 chained items."] = new[] { "每一级使物流配送器除自身物品外可多链接一种物品。第 1 级一开始即已掌握；第 10 级可链接 10 种物品。", "Her aşama, lojistik dağıtıcının kendi ürününün yanına bir ürün daha zincirlemesini sağlar. 1. aşama baştan bilinir; 10. aşamada 10 ürün zincirlenir." },
            ["Raises the highest charge power a logistics distributor can be set to by 50% of the original maximum per stage."] = new[] { "每一级使物流配送器可设置的最高充能功率提高原上限的 50%。", "Lojistik dağıtıcının ayarlanabilen en yüksek şarj gücünü her aşamada özgün sınırın %50'si kadar artırır." },
            ["Raises how much energy a logistics distributor stores by 100% of the original per stage."] = new[] { "每一级使物流配送器的储能提高原值的 100%。", "Lojistik dağıtıcının depoladığı enerjiyi her aşamada özgün değerin %100'ü kadar artırır." },
            ["Distributors can chain more items."] = new[] { "配送器可链接更多物品。", "Dağıtıcılar daha çok ürün zincirleyebilir." },
            ["Distributors can charge faster."] = new[] { "配送器充能更快。", "Dağıtıcılar daha hızlı şarj olabilir." },
            ["Distributors store more energy."] = new[] { "配送器可储存更多能量。", "Dağıtıcılar daha çok enerji depolar." },
        };

        public static string T(string english)
        {
            int idx = (int)Current - 1;
            return idx >= 0 && texts.TryGetValue(english, out var t) && idx < t.Length ? t[idx] : english;
        }

        public static string F(string english, params object[] args) => string.Format(System.Globalization.CultureInfo.InvariantCulture, T(english), args);

        public static IEnumerable<KeyValuePair<string, string[]>> All => texts;
    }
}
