# BUG_DeliveryItemChain

Depo üzerindeki lojistik dağıtıcı normalde tek bir ürün taşır. Bu mod ona birden fazla üründen oluşan bir zincir tanımlatır.

## Kullanım

1. Bir dağıtıcıyı açın. Oyunun kendi ürün kutusunun hemen sağında onun yarı boyutlu bir kopyası vardır: zincir boşken boş, doluyken ilk zincir ürünü ve ürün sayısı. Üzerine gelince zincir listelenir. Kontrol Paneli'nin dağıtıcı görünümünde (I tuşu) da aynı kutu vardır.
2. Ona tıklayın. Replikatördeki gibi bir ızgara açılır: araştırmanızla şimdiye kadar açılmış bütün ürünler, mod ürünleri dahil, her ürün sayfası için bir sekme.
3. Ürünler önce soluk (%50) görünür. Birine tıklayınca zincire eklenir: tam görünüme geçer ve altında bir kutu çıkar. Tekrar tıklamak çıkarır.
4. Ürünün altındaki kutu, bu deponun o üründen botlarla en fazla ne kadar tutacağıdır. Boş = sınırsız (varsayılan). Botlar bunun üzerinde ürün getirmez.
5. Dünyada dağıtıcının üzerine gelin: bilgi kartı zincirdeki her ürünü depo yığınındaki miktarıyla gösterir.
6. Yarı boyutlu kutuya sağ tıklamak bütün zinciri temizler.
7. Bir dağıtıcıyı SHIFT ile kopyalamak zincirini ve limitlerini de kopyalar (ayar yapıştırma ve blueprint de). Tek sağ tık kopyayı iptal eder.
8. Ürün zinciri penceresindeki EN / 中文 / TR düğmeleri, geliştirmeler dahil modun metinlerinin dilini seçer (varsayılan İngilizce; `BepInEx/config/bug.dsp.deliveryitemchain.cfg` dosyasında saklanır).

Dağıtıcının kendi ürün kutusu, oyuncu ve depo modları ve bot ayarları eskisi gibi çalışır. Zincir ürünleri aynı modları kullanır: sağlayıcı dağıtıcı hepsini sunar, talep eden hepsini ister. Bir zincir ürünü, o ürünü kendi ürünü olarak ya da kendi zincirinde taşıyan diğer dağıtıcılarla eşleşir.

İçinde ürün olan bir deponun üzerine dağıtıcı yerleştirilince oyun kendi ürününü her zamanki gibi seçer; depoda birden fazla çeşit varsa (oyun o durumda hiçbirini seçmez) ilk çeşit dağıtıcının ürünü olur. Mod depodaki diğer ürünleri zincire ekler. Oyunun filtre tahmin düğmesi de aynısını yapar. Önceden kurduğunuz bir zincir asla değiştirilmez.

## Yükseltmeler

Lojistik dağıtıcıyı açan teknoloji bilindiğinde oyunun yükseltme sayfasında, mevcut yükseltmelerin altında üç yükseltme hattı çıkar. Her birinin 10 aşaması vardır; maliyet mavi küple başlar, her iki aşamada bir küp çeşidi eklenir, 10. aşamada altısı birden. 10. aşama sondur.

| Hat | 1. aşama | Her aşama | 10. aşama |
|---|---|---|---|
| Distributor Item Chain | baştan açık: 1 zincir ürünü | +1 zincir ürünü | 10 zincir ürünü |
| Distributor Charge Power | araştırma | orijinal en yüksek şarj ayarının %50'si kadar | x6 |
| Distributor Energy Storage | araştırma | orijinal enerji deposunun %100'ü kadar | x11 |

Dağıtıcının kendi ürünü zincir sınırına sayılmaz. Dolu zincir yeni ürünü mesajla reddeder; karışık bir depoya yerleştirilen dağıtıcı sınır kadar ürünü zincirler. Şarj gücü hâlâ dağıtıcı penceresindeki oyunun kaydırıcısıyla ayarlanır; yükseltme yalnızca üst sınırı artırır. LogisticsBotsTweaks'in MaxChargePowerScale ayarıyla ikisi çarpılır.

Hatlar yüklemede oyunun teknoloji tablosundan kurulur; içerik modu gerekmez. GenesisBook ya da başka ağaç modlarında dağıtıcıyı orada hangi teknoloji açıyorsa onunla açılır.

## Nasıl çalışır

Her gönderim anında dağıtıcı, eşi olan bir sonraki ürüne sırayla hizmet eder; böylece oyunun kendi bot mantığı (menzil, enerji, bot sayısı, bekleyen ürünler) her ürün için değişmeden çalışır. Oyun bir dağıtıcıya her üç tickte bir gönderim anı verir; zinciri olan dağıtıcı her tick bir tane alır, böylece üç ürüne kadar her ürün oyunun kendi hızında çalışır, daha fazla ürün bu ek anları paylaşır. LogisticsBotsTweaks gibi modların eklediği botlar normal kullanılır: sınır bot sayısı ve dağıtıcının enerjisidir.

Sınır, dağıtıcının altındaki bütün depo yığınındaki ürünü sayar. Yolda olan ürünler, oyunda olduğu gibi boş yerden düşülür.

## Uyumluluk

- Kayıt: zincirler oyun kaydına değil, DSPModSave ile mod kayıt dosyasına yazılır. Mod kaldırılırsa oyun kaydı bozulmaz; dağıtıcılar kendi tek ürünlerine döner.
- DSPMultiDistributor: birlikte çalışır ve önerilir; yeniden eşleştirme düzeltmesini taşıyan BUG_ModsPatch 1.0.22 veya sonrası ile kullanın. Bu yeniden eşleştirme kontrolü zincir ürünlerini de kabul eder; eşler yenilenince zincir seferindeki botlar geri çağrılmaz. O olmadan, eş bir dağıtıcı kurulduğunda, söküldüğünde ya da ayarı değiştiğinde oyun zincir botunu eve geri gönderir (ürün kaybolmaz, sefer boşa gider).
- GenesisBook, LogisticsBotsTweaks, Multifunction, UXAssist, ErrorAnalyzer: kontrol edildi, çakışma yok (yalnızca bot hızı, kapasitesi, enerji ya da bilgi kartı metnine dokunuyorlar).
- Yükseltme teknolojileri 9311-9336 kimliklerini kullanır. Başka bir mod bunlardan birini kullanıyorsa o hat atlanır ve log'a yazılır.
- Mod kaldırılırsa: yükseltme araştırmaları oyun tarafından düşürülür; dağıtıcılar kayıttaki büyük enerji depolarını yeniden kurulana kadar korur.
- Eski sürümde kurulan zincirler mevcut araştırmanın izin verdiğinden fazla ürün içerebilir; çalışmaya devam ederler, sınırın altına inene kadar yalnızca ürün çıkarabilirsiniz.
- Nebula çok oyunculuda senkronize edilmez.
- Bina ayarı kopyala / yapıştır ve planlar zinciri ve limitleri de taşır. Yapıştırılan zincir yalnızca bu kayıtta açılmış ürünleri ve mevcut araştırmanın izin verdiği kadar zincir ürününü tutar.
