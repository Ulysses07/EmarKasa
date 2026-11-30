# Kanal geliri silme (2026-11-30)

## Neden

Sahibinin kararı: girilen her kayıt geri alınabilmeli ya da silinebilmeli. Kanal geliri (dönem + kanal toplamı, İşlemler'deki
"Kanal geliri" kartı) yalnız değiştirilebiliyordu; yanlış girilen gelir kaydı silinemiyordu. Kredi silmeyle aynı kural
(docs/specs/2026-11-30-kredi-silme.md).

## Uç

`DELETE /api/gelenler/{id}` (yalnız editör), gövde `GelenSilYaz(IstekId, Surum, Aciklama, EskiGrup?)`; yanıt 204.

- Gerekçe zorunlu (400); denetim kaydı silinen satırı bütün alanlarıyla ve gerekçeyle tutar.
- Sürüm: satırın sürümü; farklıysa 409 ve gelir kaydındaki ileti ("Bu dönem ve kanalın geliri başka bir oturumda değişti…"). İstek
  kimliği tekrarı aynı yanıtı (204) alır, aynı kimlik başka içerikle 409; satır yoksa 404 "Gelir kaydı bulunamadı."
- Kasa ve kanal etkisi satırdan türediği için onunla kalkar. Kilitli dönemdeki gelir ay kilidinde (AyKilidiKurallari) 409 ile reddedilir.
- Kayıt (`PUT /api/gelenler`) silinen satırı geri getirmez: satırı sürümüyle (Surum > 0) gören istemci, satır arada silindiyse
  eklemez, 409 alır; satır olmadığını bilen kayıt (sürüm 0) yeni gelir girer.
  İstemci gördüğü satırın kimliğini de gönderir (`GelenYaz.Id`): silinip aynı dönem ve kanala yeniden girilen satırın sürümü yine 1'den
  başladığı için yalnız sürüm yetmez; eski form yeni satırın üzerine yazamaz (409). Kimlik göndermeyen eski istemci yalnız sürümle denetlenir.
- Hesap hareketine bağlı gelir silinmez (409 "Hesap hareketine bağlı gelir buradan silinemez."); tutarı da burada değiştirilemiyor.
- Eski yinelenen gelir grubu (eski sürümden kalan aynı dönem ve kanaldaki birden çok satır) düzenlenemez ve gruba satır eklenemez
  (TR_Gelenler_EskiGrup_Insert/Update), ama bütün olarak silinebilir (sahip kararı, 30 Kasım 2026; göç 20261130000100_EskiGelirGrubuSilme
  yalnız silme tetikleyicisini kaldırır). İstemci gördüğü grubun bütün satır kimliklerini `EskiGrup` ile gönderir; sunucu grubu
  tetikleyicinin tanımıyla (aynı dönem, aynı ad NOCASE ya da aynı kanal kimliği) bulur, gönderilenle birebir aynı değilse hiçbir satırı
  silmez (409 "Bu dönem ve kanalın eski gelir kayıtları değişmiş. Listeyi yenileyip tekrar deneyin."). Satırlarından biri hesap
  hareketine bağlıysa grup silinmez. Silinince dönem ve kanal normal gelir girişine açılır; her satırın denetim izi kalır.
  Tek satır silmek yerine bütün grup silinir: arayüz grubu tek toplam olarak gösterir ve kalan satırlar yine salt okunur kalırdı.

## Arayüz

İşlemler'in "Kanal geliri" kartında "Dönem toplamını kaydet"in yanında kırmızı yazılı "Dönem gelirini sil"; yalnız editörde, gelirler
yüklüyken ve seçili dönem ve kanalın tek normal satırı ya da eski yinelenen grubu varken görünür. Tek pencere hem uyarır hem gerekçe
ister ("{kanal} · {dönem}: {tutar} ₺ dönem geliri silinecek." ya da eski grupta "{n} eski gelir kaydı (toplam {tutar} ₺) birlikte
silinecek."; ardından "Bu işlem geri alınamaz. Silme nedenini yazın."; "Sil" / "Vazgeç"). Silinecek satırlar pencere açılmadan alınır;
pencere açıkken dönem, kanal ya da satırlar değişirse silinmez. Silinince gelirler yeniden yüklenir ve "Kanal geliri silindi: …" (eski
grupta "Eski gelir grubu silindi: … {n} kayıt, toplam … ₺ kaldırıldı.") yazar; sunucu reddederse ileti gösterilir ve gelirler yeniden
yüklenir. Eski grup seçiliyken bilgi satırı grubun silinip dönem toplamının yeniden girilebileceğini söyler.
