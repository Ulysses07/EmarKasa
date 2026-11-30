# Kredi kartı silme (2026-11-30)

## Neden

Sahibinin genel kuralı: kullanıcının girdiği her kayıt silinebilir ya da geri alınabilir olmalı. Kartlar ekranında kart yalnız yeni
kullanıma kapatılabiliyordu (`POST /api/takip/kartlar/{id}/durum`); harcama ve ödemeleri tek tek iptal edilebiliyor ama yanlış açılan
kart silinemiyordu. Bu değişiklik kredi silmenin (docs/specs/2026-11-30-kredi-silme.md) kalıbıyla takipteki kartın silinmesini ekler.

## Kural (temkinli)

Kartın kasa etkisi yalnız iptal edilmemiş ödemelerinden doğar (açılış borcu ve harcamalar ödenene kadar kasayı değiştirmez; iptal
edilmiş kayıtların etkisi yoktur). Bu yüzden kart, bağımsız olarak silinebilen ya da iptal edilebilen etkin kaydı kalmayınca silinir;
o kayıtları kart silme zincirleme kaldırmaz, kullanıcı önce kendi ekranlarından kaldırır.

Silmeyi engelleyenler (409; ilk bulunan ileti döner):

1. Kullanıcının kaldıramadığı bağlar (sahibinin kararına bırakıldı, zincirleme silinmez):
   - eski sürümden kalan kart ödemesi (`KartOdemeler`, hesap hareketi bağıyla): "Bu kartın eski sürümden kalan ödeme kayıtları var;
     silinemez. Kartı yeni kullanıma kapatın."
   - takip başlangıcından önceki eski kart gideri (eski kuralla kasaya düşmüş; geçişli kartta İşlemler'den silinemez): "Bu kartın takip
     başlangıcından önceki eski giderleri var; geçmiş kasa etkisi korunduğundan kart silinemez. Kartı yeni kullanıma kapatın."
   - PDF İçe Aktarma geçmişi: karta yüklenmiş ekstre belgesi ya da karta, harcamalarına, taksitlerine veya ödemelerine bağlı ekstre satırı
     (iptal edilmiş satır da belgede bağıyla kalır; belge silme yolu yoktur): "Bu karta PDF İçe Aktarma'dan ekstre belgesi ya da satırı
     bağlı; ekstre geçmişi korunduğundan kart silinemez. Yanlış satırları PDF İçe Aktarma bölümünden iptal edip kartı yeni kullanıma
     kapatın."
2. Önce kaldırılması gereken etkin kayıtlar, tek iletide ve yapılacak sırayla ("Kart silinemez; önce …; … ."):
   - iptal edilmemiş ödeme: "{n} ödemeyi Ödemeler sekmesinden gerekçeyle iptal edin" (kilitli avans dağıtımı ayrıca sayılmaz; avansı
     yatıran ödemeyle birlikte iptal olur),
   - kartla yapılmış alış ödemesi: "{n} alış ödemesini (Alış #…) Alışlar ekranından iptal edin",
   - kartla girilmiş gider: "{n} gideri (Gider #…) İşlemler ekranından silin",
   - geçişli kartın etkin eski borç devri: "eski borç devrini Kartı düzenle bölümünden kalan borcu 0 yazarak düzeltin",
   - iptal edilmemiş kart hareketi (harcama, iade, faiz/masraf): "{n} kart hareketini Harcamalar sekmesinden gerekçeyle iptal edin".

Açılış borcu (kartla birlikte girilen ilk hareket) kartındır, engel değildir; ödemesi engeldir. Engel kalmayınca silinenler: kart
(`KrediKartlari`), takip kaydı, açılış borcu, iptal edilmiş harcama/iade/masraflar ve taksitleri, iade hesap kayıtları, iptal edilmiş
ödemeler ve avans dağıtım kayıtları, ekstreler. Karta ait bildirimler iptal edilir: bildirimin Tur'u olay türüdür, kartla bağı hedefidir
(`BildirimTakvimi.KartHedefi`, /#cards/{id}).

Takipte olmayan eski kart bu uçtan silinmez ("Bu kart yeni takipte değil; eski kartlar bu ekrandan silinmez."); eski
`DELETE /api/kredikartlari/{id}` ucu kendi kurallarıyla aynen kalır.

## Ay kilidi

Kilit kuralı (AyKilidiKurallari) en dar biçimde değişti: kart (`KrediKartiEntity`) yalnız takip kaydıyla aynı kayıtta silinirse kilitte
silinebilir; iade hesabı yalnız iade harcamasıyla, avans dağıtım kaydı yalnız dağıtım ve kaynak ödemesiyle birlikte silinebilir. Sahip
kayıtların tarih kuralları aynen geçerlidir: takip başlangıcı ya da herhangi bir hareketi kapanmış aya düşen kart silinmez
("… tarihine kadar dönem kilitli …"); kilitten sonra başlayan kart kilit sürerken silinir. Eski kart ucunun silmesi kilitte reddedilmeye
devam eder.

## Uç

`DELETE /api/takip/kartlar/{id}` (yalnız editör), gövde `KartSilYaz(IstekId, Surum, Aciklama)`; yanıt 204.

- Gerekçe zorunlu (400 "Silme nedenini yazın."); denetim kaydı silinen her satırı bütün alanlarıyla ve gerekçeyle tutar.
- Sürüm: takip kaydının sürümü; farklıysa 409. İstek kimliği tekrarı aynı yanıtı (204) alır, aynı kimlik başka içerikle 409. Kart yoksa 404.

## Arayüz

Kartlar'da seçili takipteki kartın "Kartı düzenle" formunda, "Kullanım durumu" bölümünde "Durumu değiştir"in yanında tehlikeli
(kırmızı yazılı) "Kartı sil". Tek pencere hem uyarır hem gerekçe ister: "{kart adı}: kart, açılış borcu, ekstreleri ve iptal edilmiş
hareketleri silinecek. Bu işlem geri alınamaz. Silme nedenini yazın." ("Sil" / "Vazgeç"). Kart pencere açılmadan yakalanır; pencere
açıkken seçim değişirse silinmez. Sunucunun engel iletisi formun hata satırında görünür. Silinince kart listeden kalkar, seçim ve form
temizlenir, ileti "Kart silindi." olur.
