# Yerel yedek: masaüstü uygulaması yedeği her gün bilgisayara kendiliğinden alsın

Tarih: 5 Aralık 2026 · Dal: `ozellik/yerel-yedek` (taban `release/2.x` 71de7ab) · Durum: taslak, sahibinin onayını bekliyor

## Neden

Canlı sunucu her gün kendiliğinden yedek alıyor, ama yedekler veritabanıyla aynı diskte duruyor. Disk arızası, sağlayıcı hesabının askıya alınması ya da sunucunun ele geçirilmesi veritabanını ve bütün yedekleri birlikte götürür. 1 Aralık 2026'dan beri canlıda gerçek kasa verisi var ve sunucu dışında hiçbir kopya yok.

Sahibi bulut değil **yerel** yedek istedi (5 Aralık 2026). Masaüstü uygulamasında Güvenlik sayfasındaki "Yedeği bilgisayara kaydet" düğmesi bunu bugün de elle yapıyor: veritabanını ve belge içeriklerini kendi kendine yeterli tek bir ZIP dosyası olarak indiriyor. Eksik olan, bunun birinin hatırlamasına bağlı olması.

## Hedefler

- Editör masaüstü uygulamasını kullandıkça, bilgisayarda en çok bir günlük bir yedek hep bulunsun; kimsenin bir şey yapması gerekmesin.
- Yedek alınamıyorsa bu sessizce geçmesin: editör görsün.
- İndirilen dosya bozuk ya da yarım kalmışsa yedek sayılmasın.
- Sunucu tarafında değişiklik olmasın (mevcut `POST /api/yedek` kullanılır), böylece yeni sürüm yayını gerekmesin.

## Hedef dışı

- Bulut ya da başka sunucuya gönderme (`deploy/uzak_yedek.py` kurulmuyor).
- ZIP'i şifreleme. ZIP bugünkü elle düğmede olduğu gibi şifresiz kalır.
- Uygulama kapalıyken yedek almak (Windows zamanlanmış görevi, sunucudan çekme).
- iPhone, izleyici (ortaklar) ve alıcı hesapları.
- Yedek klasörünü seçme ayarı (ileride gerekirse eklenir).
- Yerel yedekten uygulama içinden geri yükleme.

## Başarısızlık sayılacaklar

- Yedek alınamadığı halde editörün haberi olmaması.
- Yarım ya da bozuk bir dosyanın "son yedek" diye görünmesi.
- Yedeklerin bilgisayar diskini doldurması.
- Yedeğin sahibi istemeden buluta gitmesi.
- Uygulamanın yedek alırken donması ya da yavaşlaması.

## Yaklaşımlar

1. **Uygulama kendiliğinden alsın (seçilen).** Editör oturumu açıkken uygulama, son yerel yedek bir günden eskiyse arka planda yenisini indirir. Bedeli: yalnız uygulamanın açıldığı bilgisayarda ve açık olduğu günlerde çalışır.
2. **Elle kalsın, uygulama hatırlatsın.** En az iş, ama yine birinin düğmeye basmasına bağlıdır.
3. **Windows her gece sunucudan çeksin.** Uygulama kapalıyken de çalışır. Ama bilgisayara sunucuya erişen bir anahtar koymayı ve ayrı bir kurulum gerektirir; risk ve bakım daha fazladır.

Sahibi 5 Aralık 2026'da 1'i seçti.

## Tasarım

### Kim, nerede

- Yalnız Windows masaüstü uygulaması, yalnız editör oturumu. Sunucudaki uç zaten yalnız editöre açık.
- Her bilgisayar kendi kopyalarını tutar. Editör iki bilgisayar kullanıyorsa ikisinde de yedek birikir.

### Ne zaman

- Editör oturumu açıldıktan (kayıtlı oturumla açılış dahil) **2 dakika sonra** ilk denetim yapılır. Böylece açılıştaki sayfa yüklemeleriyle yarışmaz.
- Uygulama açık kaldıkça **saatte bir** yeniden denetlenir. Uygulamayı günlerce kapatmayan kullanıcıda da yedek her gün yenilenir.
- Denetim: klasördeki en yeni geçerli yedek **24 saatten eskiyse** ya da hiç yedek yoksa indirme başlar. Aksi halde hiçbir şey yapılmaz.
- Şu durumlarda o denetim atlanır, bir sonrakine kalır:
  - Güvenlik sayfasından elle indirme sürüyor.
  - Bağlantı kopuk.
  - Oturum editör değil ya da kapanmış.
  - Kullanıcı yerel yedeği kapatmış.
- Başarısız denemeden sonra yeniden deneme yine saatlik denetimle olur; aradaki sık deneme yoktur. Sunucunun elle yedek sınırı saatte 5'tir, günde 1-2 istek bunun çok altında kalır. 429 dönerse bir sonraki saate kalır.

### Nasıl

- Mevcut `IYonetimApi.YedekIndirAsync` kullanılır. Sunucu yedeği hazırlar ve belgeler dahil kendi kendine yeterli ZIP'i akıtır.
- Dosya önce aynı klasörde `.part` uzantılı geçici dosyaya yazılır.
- Bitince ZIP doğrulanır; denetimler `deploy/restore_backup.py` ile aynıdır:
  - `manifest.json` ve `kasa.db` var.
  - `kasa.db`'nin SHA-256 özeti manifestteki `sha256`'ya eşit.
  - Belge deposu biçimindeyse `belgeler.json`'ın özeti `belgeListesiSha256`'ya eşit.
  - Gömülü her `belgeler/<özet>` girdisinin içeriği adındaki özete uyuyor.
- Doğrulanan dosya `kasa-yedek-YYYYMMDD-HHmmss.zip` adıyla (yerel saat) kalıcı ada taşınır. Doğrulanamayan dosya silinir ve hata olarak gösterilir.
- Uygulama yedek inerken donmaz: iş arka planda yürür, arayüz yalnız sonucu gösterir.

### Nereye

- Varsayılan klasör `%USERPROFILE%\Emar Kasa Yedekleri` (ör. `C:\Users\<kullanıcı>\Emar Kasa Yedekleri`).
- Belgeler klasörü kullanılmaz: Windows 11'de Belgeler çoğu zaman OneDrive'a eşitlenir ve yedek sahibine sorulmadan buluta gider.
- Klasör yoksa oluşturulur.

### Saklama ve disk

- En yeni **30** geçerli yedek tutulur, daha eskileri silinir.
- Yalnız `kasa-yedek-*.zip` ve `kasa-yedek-*.zip.part` adlı dosyalara dokunulur; klasöre konan başka dosyalar silinmez.
- Önceki çalışmalardan kalan `.part` dosyaları her denetimde silinir (uygulama kapandıysa ya da güncelleme kurulduysa yarım kalmış olabilir).
- İndirmeden önce sürücüde **1 GB'tan az** boş yer varsa indirilmez; "diskte yer yok" hatası gösterilir.

### Görünüm

Güvenlik sayfasındaki "Sürüm ve yedek" bölümüne, mevcut "Yedeği bilgisayara kaydet" düğmesinin yanına eklenir:

```
Yerel yedek  [✓ Her gün bu bilgisayara kendiliğinden al]
Son yerel yedek: bugün 09:12 · 12,4 MB · 30 kopya
[Klasörü aç]
Son deneme başarısız: Sunucuya bağlanılamadı.   ← yalnız hata varsa
```

- Açma/kapama düğmesi bu bilgisayara özgüdür ve varsayılan **açıktır**.
- Elle düğmeyle indirilen dosya kullanıcının seçtiği yere gider ve otomatik saklamaya karışmaz.
- **Uyarı:** yerel yedek açıkken son başarılı yedek **3 günden eskiyse** editör, uygulamanın her sayfasında görünen tek satırlık bir uyarı görür: "Yerel yedek 3 gündür alınamadı. Ayrıntı: Güvenlik sayfası." Uyarı, yedek alınınca kendiliğinden kalkar. Yerini plan belirler: mevcut bağlantı ve güncelleme uyarılarının yanında olmalı.

### Sunucuya etkisi

- Her otomatik yerel yedek sunucuda bir "elle" yedek oluşturur.
- Sunucu elle yedeklerin yalnız en yeni 10'unu tutar. Bu yüzden sunucudaki elle yedek geçmişi yaklaşık 10 güne iner.
- Sunucunun kendi günlük otomatik yedekleri bundan etkilenmez.
- Sunucu kodu değişmez.

### Güncelleme kurulumu

- Kurulum yedeği beklemez. Kurulum yarım bir indirmeyi keserse `.part` dosyası bir sonraki denetimde silinir ve yedek yeniden alınır.

### Güvenlik

- ZIP bütün kasa verisini ve bildirim anahtarını taşır; şifresizdir. Bu, bugünkü elle düğmeyle aynıdır.
- Klasör yalnız o Windows kullanıcısının profilindedir. Bilgisayarın kendisi korunmalıdır (Windows şifresi, gerekirse BitLocker).
- Bu not, sahibine giden özete de yazılır.

### Geri dönüş

`docs/deploy/operasyon-runbook.md`'ye "Yerel yedekten geri dönüş" bölümü eklenir. Yerel ZIP sunucuya (ya da yeni sunucuya) kopyalanır ve mevcut `deploy/restore_backup.py` ile açılır; araç kendi kendine yeterli ZIP'i (gömülü belgeler) bugün de destekliyor. Uygulamanın indirdiği gerçek bir ZIP, yerel deneme sunucusunda `restore_backup.py` ile bir kez açılarak denenir.

## Kurucuya kalanlar

- Sınıf ve dosya adları.
- Servisin `Kasa.App.Core`'daki yeri. Zaman ve dosya sistemi soyutlanmalı (`TimeProvider`, sahte dosya sistemi) ki 24 saat, 3 gün, 30 kopya ve 1 GB kuralları birim testle sınansın.
- Uyarı satırının kabuktaki tam yeri.
- Açma/kapama ayarının saklandığı yer (bilgisayara özgü bir ayar dosyası ya da `Preferences`).
