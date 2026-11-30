# Kanal geliri silme (2026-11-30)

## Neden

Sahibinin kararı: girilen her kayıt geri alınabilmeli ya da silinebilmeli. Kanal geliri (dönem + kanal toplamı, İşlemler'deki
"Kanal geliri" kartı) yalnız değiştirilebiliyordu; yanlış girilen gelir kaydı silinemiyordu. Kredi silmeyle aynı kural
(docs/specs/2026-11-30-kredi-silme.md).

## Uç

`DELETE /api/gelenler/{id}` (yalnız editör), gövde `GelenSilYaz(IstekId, Surum, Aciklama)`; yanıt 204.

- Gerekçe zorunlu (400); denetim kaydı silinen satırı bütün alanlarıyla ve gerekçeyle tutar.
- Sürüm: satırın sürümü; farklıysa 409 ve gelir kaydındaki ileti ("Bu dönem ve kanalın geliri başka bir oturumda değişti…"). İstek
  kimliği tekrarı aynı yanıtı (204) alır, aynı kimlik başka içerikle 409; satır yoksa 404 "Gelir kaydı bulunamadı."
- Kasa ve kanal etkisi satırdan türediği için onunla kalkar. Kilitli dönemdeki gelir ay kilidinde (AyKilidiKurallari) 409 ile reddedilir.
- Kayıt (`PUT /api/gelenler`) silinen satırı geri getirmez: satırı sürümüyle (Surum > 0) gören istemci, satır arada silindiyse
  eklemez, 409 alır; satır olmadığını bilen kayıt (sürüm 0) yeni gelir girer.
  İstemci gördüğü satırın kimliğini de gönderir (`GelenYaz.Id`): silinip aynı dönem ve kanala yeniden girilen satırın sürümü yine 1'den
  başladığı için yalnız sürüm yetmez; eski form yeni satırın üzerine yazamaz (409). Kimlik göndermeyen eski istemci yalnız sürümle denetlenir.
- Hesap hareketine bağlı gelir silinmez (409 "Hesap hareketine bağlı gelir buradan silinemez."); tutarı da burada değiştirilemiyor.
- Eski yinelenen gelir grubunun satırları silinmez (409): veritabanı tetikleyicileri (TR_Gelenler_EskiGrup_*) bu satırları geçmiş
  tutarları korumak için salt okunur tutar. Bu korumayı kaldırmak göç gerektiren ayrı bir karardır; sahibine soruldu.

## Arayüz

İşlemler'in "Kanal geliri" kartında "Dönem toplamını kaydet"in yanında kırmızı yazılı "Dönem gelirini sil"; yalnız editörde, gelirler
yüklüyken ve seçili dönem ve kanalın tek normal satırı varken görünür. Tek pencere hem uyarır hem gerekçe ister ("{kanal} · {dönem}:
{tutar} ₺ dönem geliri silinecek. Bu işlem geri alınamaz. Silme nedenini yazın."; "Sil" / "Vazgeç"). Silinecek satır pencere açılmadan
alınır; pencere açıkken dönem ya da kanal değişirse silinmez. Silinince gelirler yeniden yüklenir ve "Kanal geliri silindi: …" yazar;
sunucu reddederse ileti gösterilir ve gelirler yeniden yüklenir.
