# Alış silme (2026-11-30)

## Neden

Sahibinin genel kuralı: kullanıcının girdiği her kayıt silinebilmeli ya da geri alınabilmeli. Alışlar ekranında alışın ödemeleri
iptal edilebiliyordu, alışın kendisi silinemiyordu; yanlış girilen (yanlış tedarikçi, mükerrer) alış listede kalıyordu.

## Kural

- Etkin ödemesi olan alış silinmez (409): ödeme ayrı bir gider ve kasa kaydıdır. Kullanıcı önce ödemeleri iptal eder; iptal gideri,
  kart harcamasını ve ekstre satırının bağını kendi kurallarıyla geri alır (AlisOdemeIslemleri.Iptal). İptal edilen ödemenin satırı
  kalmaz, silmede sarkan ödeme kaydı yoktur.
- Ödemesi kilitli döneme düşen alışta (gideri kilit sınırında ya da kart harcamasının taksidi kilitli dönemde ödenmiş) önce ay kilidi
  söylenir: o ödemenin iptali de kilide takılır, kullanıcı ilgili ayı gerekçeyle açar.
- Ödemesiz alışın kasa ve rapor etkisi yoktur (kanal sonuçları yalnız ödemelerden gelir). Kilitli aya tarihli ödemesiz alış da silinir;
  kilitli ayın raporu değişmez. Bu, alış düzenleme kuralıyla aynıdır (ödemesiz alışın tarihi ve kalemleri kilitten bağımsız değişir).
- Silinenler: alış, kalemleri (AlisKalem), kanal dağılımları (AlisDagilim) ve belgeleri (Belge; kaldırılmışlar dahil). Belge satırı
  alışa zorunlu bağlıdır (AlisId boş olamaz), alışsız belge tutulamaz. Denetim kaydı (DenetimOlaylari) silinen her satırı bütün
  alanlarıyla (belgenin dosya adı, içerik özeti, yükleyeni, önceki kaldırma gerekçesi dahil) ve silme gerekçesiyle tutar.
- Belge içeriği: belge deposundaki dosyayı artık hiçbir satır göstermez (aynı içerikli başka belge yoksa); sonraki yedek bakımı onu
  depodan kaldırır (en az 24 saatlik dosyayı). Dosya, onu içeren yedekler saklandıkça yedek aynasında kalır. Belgenin tek tek
  kaldırılması ise yumuşak kalır (satır ve içerik korunur). Sahibine açık karar: içerik kalıcı korunmalıysa alış silme yumuşak
  silmeye (alışta silindi işareti) çevrilir.
- Kilitli dönem alışının belgesi kaldırılamaz kuralı (AyKilidiKurallari) kayıtta işlemeye devam eder; ödemesiz alış kilitli sayılmaz.
- Ekstre satırları (EkstreKayit) ve bildirimler alışa yalnız ödeme gideri üzerinden bağlanır; ödemesiz alışta bağımsız bir kaydın alışa
  bağı kalmaz, iptal edilecek bildirim yoktur.
- Yalnız editör siler. Alıcının kendi taslağını silmesi bu değişikliğe dahil değildir.

## Uç

`DELETE /api/alis/{id}` (yalnız editör), gövde `AlisSilYaz(IstekId, Surum, Aciklama)`; yanıt 204.

- Gerekçe zorunlu (boşsa 400 "Silme nedenini yazın.", 2000 karakteri aşarsa 400).
- Sürüm alışın sürümüdür; farklıysa 409 "Alış başka bir işlemle değişti. Listeyi yenileyip tekrar deneyin.". Alış yoksa 404
  "Alış bulunamadı.".
- İstek kimliği tekrarı aynı yanıtı (204) alır; aynı kimlik başka içerikle (gerekçe ya da sürüm) 409.
- Etkin ödeme: 409 "Alışın etkin ödemesi var. Silmeden önce ödemeleri iptal edin; iptal gideri ve kasa etkisini kaldırır.";
  ödemesi kilitli dönemdeyse 409 "{tarih} tarihine kadar dönem kilitli. Geçmişi etkileyen bu işlem için ilgili ayı gerekçeyle açın.".
- Silinen alışa ait eski ödeme, düzeltme ya da iptal isteğinin tekrarı ilk yanıtı üretemez: 409 "Bu istekle değiştirilen alış
  silinmiş. Listeyi yenileyin." (önceden sunucu hatası olurdu).

## Arayüz

Alışlar'da açık alışın formunun altında, yalnız editöre, tehlikeli (kırmızı yazılı) "Alışı sil". Ödemesi olan alışta düğme yerine
"Ödemesi olan alış silinemez; önce ödemeleri iptal edin." yazar. Tek pencere hem uyarır hem gerekçe ister: "{tedarikçi} ({tarih}):
alış, kalemleri ve belgeleri silinecek. Bu işlem geri alınamaz. Silme nedenini yazın." ("Sil" / "Vazgeç"). Alış pencere açılmadan
yakalanır; pencere açıkken seçim değişirse (bildirim başka alışı açtı) silinmez. Silinince alış listeden kalkar, seçim ve form
temizlenir, ileti "Alış silindi." olur.
