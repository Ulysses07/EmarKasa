# Kredi silme (2026-11-30)

## Neden

Kullanıcı yanlış girilen bir krediyi silemiyordu: Krediler ekranında yalnız arşiv, taksit düzeltme ve erken kapama vardı; arşivlenen
kredi listeden kalkar ama çekimin ve taksitlerin kasa etkisi sürer. Sahibine üç yol soruldu (kredi silme, yalnız kredileri sıfırlama,
bütün verileri sıfırlama); sahibi kredi silmeyi seçti: "kredi, taksit planı ve kasaya etkisi kalkar, denetim kaydında iz kalır".

## Önceki kural ve değişiklik

Eski model kredide silme gT6 bulgusuyla yasaklanmıştı ("Geçmiş kasa etkisi olan eski kredi silinemez; geçmiş raporlar korunur"),
takipteki kredi için "silinemez; arşivleyin" kuralı vardı. Bu değişiklik o kuralı sahibinin kararıyla gevşetir: silme, yanlış girişi
düzeltmek içindir ve açık ayların raporlarını değiştirir. Kapanmış aylar korunur: ay kilidi (AyKilidiKurallari) silmeyi de kapsar;
kredinin çekimi, taksidi ya da hesap hareketi kilitli döneme düşüyorsa silme 409 ile reddedilir, kullanıcı ilgili ayı gerekçeyle açar.

## Uç

`DELETE /api/takip/krediler/{id}` (yalnız editör), gövde `KrediSilYaz(IstekId, Surum, Aciklama)`; yanıt 204.

- Gerekçe zorunlu; denetim kaydı (DenetimOlaylari) silinen her satırı bütün alanlarıyla ve gerekçeyle tutar.
- Sürüm: takip kaydının sürümü (takipsiz eski kredide 0); farklıysa 409. İstek kimliği tekrarı aynı yanıtı (204) alır, aynı kimlik başka
  içerikle 409.
- Silinenler: taksit planı (TakipKrediTaksit), takip kaydı (TakipKredi), kredinin hesap hareketi (HesapHareket.KrediId), kredi
  (Kredi). Krediye ait bildirimler iptal edilir: bildirimin Tur'u olay türüdür ("Taksit", "Hata"), krediyle bağı hedefidir
  (`BildirimTakvimi.KrediHedefi`, /#loans/{id}); günlük yenileme yalnız bugünü uzlaştırdığı için önceki günlerinki de silmede iptal olur.
- Eski sürümden kalan gerçek ödeme kaydı (KrediTaksitOdeme → İşlem) olan kredi silinmez (409): o ödemeler ayrı gider kayıtlarıdır.

## Arayüz

Krediler'de seçili kredinin "Arşiv" kartında "Arşiv durumunu değiştir"in yanında tehlikeli (kırmızı yazılı) "Krediyi sil". Tek pencere
hem uyarır hem gerekçe ister: "{kredi adı}: kredi, taksit planı ve kasaya etkisi silinecek. Bu işlem geri alınamaz. Silme nedenini
yazın." ("Sil" / "Vazgeç"). Kredi pencere açılmadan yakalanır; pencere açıkken seçim değişirse (bildirim başka krediyi açtı)
silinmez. Silinince kredi listeden kalkar, seçim temizlenir ve ileti "Kredi silindi; kasaya etkisi kalktı." olur.
