# Aylık gider şablonu silme (2026-11-30)

## Neden

Yanlış girilen aylık gider şablonu silinemiyordu: şablon yalnız düzenlenebiliyor ya da "Şablon etkin" kapatılarak arşive
alınabiliyordu; arşivlenen şablonun sürümleri ve geçmiş planı kalır. Sahibinin genel kuralı: kullanıcının girdiği her kayıt
silinebilir ya da geri alınabilir olmalı. Yanlış girilen şablon da gerekçeyle silinir.

## Kural

- Kaydedilmiş (iptal edilmemiş) ödemesi olan şablon silinmez (409). O ödeme bir gider ve kasa hareketidir; kullanıcı önce ödenmiş
  satırdaki "Ödemeyi iptal et" ile ödemeyi iptal eder (gider ve kasa etkisi kalkar, iptal kaydı gerekçesiyle kalır), sonra şablonu siler.
  İleti: `Bu şablonun kaydedilmiş ödemeleri var: 09.2026. Şablonu silmeden önce bu ödemeleri "Ödemeyi iptal et" ile iptal edin.`
  (aylar MM.yyyy, virgülle).
- Silinenler: şablon (AylikGiderSablon), bütün sürümleri (AylikGiderRevizyon) ve iptal edilmiş ödeme kayıtları (AylikGiderOdeme,
  Iptal = 1; gideri iptalde zaten silinmiştir). Ödenmemiş aylar türetilmiş plandır; şablonla birlikte her ayda kaybolur. Kasaya etkisi
  yoktur (planlanan satır kasayı değiştirmez, kaydedilmiş ödeme silmeyi engeller).
- Şablona bağlı bildirim yoktur (bildirimler kart, kredi, çek ve kasa eşiği içindir); iptal edilecek bildirim yok.
- Kapanmış aylar korunur: ay kilidi (AyKilidiKurallari) silmeyi de kapsar. Geçerlilik ayı kilitli döneme düşen sürüm (o ayın planı)
  ya da kilitli aya ait iptal kaydı varsa silme 409 ile reddedilir (`… tarihine kadar dönem kilitli. …`); kullanıcı ilgili ayı
  gerekçeyle açar. Önceki kural sürümü kilit varken hiç değiştirilemez ve silinemez tutuyordu; yeni kural: sürüm değiştirilmez, yalnız
  şablonuyla silinir ve geçerlilik ayı kilit sonrasında olan sürüm kilit varken de silinir (kilitli ayların planına girmez).

## Uç

`DELETE /api/aylik-giderler/sablonlar/{id}` (yalnız editör), gövde `AylikGiderSablonSilYaz(IstekId, Surum, Aciklama)`; yanıt 204.

- Gerekçe zorunlu (boşsa 400 "Silme nedenini yazın."); denetim kaydı (DenetimOlaylari) silinen her satırı bütün alanlarıyla ve
  gerekçeyle tutar.
- Sürüm: şablonun sürümü; farklıysa 409 "Kayıt değişmiş. Yenileyip tekrar deneyin.". Şablon yoksa 404 "Şablon bulunamadı.".
- İstek kimliği tekrarı aynı yanıtı (204) alır, aynı kimlik başka içerikle 409.
- Silinmiş şablonun eski kayıt, ödeme ya da iptal isteği tekrarlanırsa (yanıtı kaybolmuş istemci) sunucu hatası yerine 404
  "Şablon silinmiş." döner.

## Arayüz

Aylık giderler'de şablon formunun düğme satırında ("Şablonu kaydet", "Vazgeç") tehlikeli (kırmızı yazılı) "Şablonu sil"; yalnız var
olan şablon "Şablonu düzenle" ile açıldığında görünür (yeni şablonda görünmez, form yalnız editörde açılır). Tek pencere hem uyarır hem
gerekçe ister: "{şablon adı}: şablon, her aydaki planı ve iptal edilmiş ödeme kayıtları silinecek. Bu işlem geri alınamaz. Silme
nedenini yazın." ("Sil" / "Vazgeç"). Şablon pencere açılmadan yakalanır; pencere açıkken formda başka şablon açılırsa silinmez.
Sunucunun reddi formun genel hatasında görünür. Silinince şablon listeden kalkar, form kapanır, ay yeniden yüklenir ve ileti
"Şablon silindi; planlanan aylık gider kalktı." olur.
