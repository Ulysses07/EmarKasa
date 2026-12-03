using Kasa.Api.Data;
using Kasa.Api.Migrations;
using Kasa.Api.Servisler;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using static Kasa.Api.Tests.AylikGiderTests;

namespace Kasa.Api.Tests;

/// <summary>Gider türü verisi (docs/specs/2026-12-02-gider-turleri.md "Tür nereden gelir" 1 ve 7): göçün geri dolumu, takipten
/// türetilen satırların kaynak türü ve yeni kayıtların kaynağa göre varsayılan türü. Hepsi uydurma veridir.</summary>
public class GiderTuruVeriTests
{
    [Fact]
    public void Migration_alis_ve_aylik_gider_odemelerini_doldurur_otekileri_bos_birakir()
    {
        using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        connection.Open();
        using var db = new KasaDbContext(new DbContextOptionsBuilder<KasaDbContext>().UseSqlite(connection).Options);
        db.GetService<IMigrator>().Migrate(GelirWebPos.Kimlik);
        var gun = new DateOnly(2026, 9, 10);
        using (var eski = SurumOncesiBaglam.Ayni(db))
        {
            IslemEntity Gider(string cari, decimal tutar) => new() { Tarih = gun, Cari = cari, TutarTl = tutar, Kanal = "Ortak", Tip = GiderTipi.Cari };
            var alisGideri = Gider("Alış gideri", 10m);
            var kira = Gider("Kira ödemesi", 20m);
            var maas = Gider("Maaş ödemesi", 30m);
            var elle = Gider("Elle gider", 40m);
            eski.Islemler.AddRange(alisGideri, kira, maas, elle);
            var alis = new AlisEntity { Tarih = gun, Tedarikci = "Deneme tedarikçi" };
            eski.Alislar.Add(alis);
            eski.SaveChanges();
            eski.AlisOdemeler.Add(new AlisOdemeEntity { AlisId = alis.Id, IslemId = alisGideri.Id, IstekId = Guid.NewGuid(), IstekOzeti = "x" });
            var sablonlar = new[] { new AylikGiderSablonEntity(), new AylikGiderSablonEntity() };
            eski.AylikGiderSablonlar.AddRange(sablonlar);
            eski.SaveChanges();
            var ay = new DateOnly(2026, 9, 1);
            var revizyonlar = new[]
            {
                new AylikGiderRevizyonEntity { SablonId = sablonlar[0].Id, Surum = 1, GecerliAy = ay, Ad = "Kira", Tur = "Kira", Tutar = 20m, OdemeGunu = 10 },
                new AylikGiderRevizyonEntity { SablonId = sablonlar[1].Id, Surum = 1, GecerliAy = ay, Ad = "Maaş", Tur = "Maas", Tutar = 30m, OdemeGunu = 10 },
            };
            eski.AylikGiderRevizyonlar.AddRange(revizyonlar);
            eski.SaveChanges();
            eski.AylikGiderOdemeler.AddRange(
                new AylikGiderOdemeEntity { SablonId = sablonlar[0].Id, RevizyonId = revizyonlar[0].Id, Ay = ay, Tarih = gun, Tutar = 20m, IslemId = kira.Id },
                new AylikGiderOdemeEntity { SablonId = sablonlar[1].Id, RevizyonId = revizyonlar[1].Id, Ay = ay, Tarih = gun, Tutar = 30m, IslemId = maas.Id });
            eski.SaveChanges();
        }

        KasaVeritabaniBaslatici.Baslat(db);

        Assert.Contains(GiderTuruSutunlari.Kimlik, db.Database.GetAppliedMigrations());
        var turler = db.Islemler.AsNoTracking().ToDictionary(i => i.Cari, i => i.GiderTuru);
        Assert.Equal(GiderTurleri.Tedarikci, turler["Alış gideri"]);
        Assert.Equal(GiderTurleri.KiraAidat, turler["Kira ödemesi"]);
        Assert.Equal(GiderTurleri.Maas, turler["Maaş ödemesi"]);
        Assert.Null(turler["Elle gider"]);
        Assert.Equal(new[] { 10m, 20m, 30m, 40m }, db.Islemler.AsNoTracking().OrderBy(i => i.Id).Select(i => i.TutarTl).ToArray());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Rapor_satirlari_kaynak_turunu_tasir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kart = await Post<KartTakipDto>(c, "/api/takip/kartlar", new KartTakipYaz(Guid.NewGuid(), 0, "Deneme kartı", 30_000m, 12, 2, Month.AddMonths(-2), 1_000m, [new(1, 600m), new(2, 400m)]));
        await Post<KartTakipDto>(c, $"/api/takip/kartlar/{kart.Id}/odemeler", new KartTakipOdemeYaz(Guid.NewGuid(), kart.Surum, Today, 500m));
        await Post<KrediTakipDto>(c, "/api/takip/krediler", new KrediTakipYaz(Guid.NewGuid(), "Deneme kredisi", 6_000m, Month.AddMonths(-2), Month.AddMonths(-1), 6, 1_100m, [1, 2]));

        using var scope = f.Services.CreateScope();
        var satirlar = new HesapServisi(scope.ServiceProvider.GetRequiredService<KasaDbContext>()).Satirlar(TestContext.Current.CancellationToken);

        var kartSatirlari = satirlar.Where(s => s.Cari == "Kart ödemesi").ToList();
        Assert.NotEmpty(kartSatirlari);
        Assert.All(kartSatirlari, s => Assert.Equal(GiderTurleri.KartOdemesi, s.GiderTuru));
        var taksitler = satirlar.Where(s => s.Cari.StartsWith("Deneme kredisi / ", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(taksitler);
        Assert.All(taksitler, s => Assert.Equal(GiderTurleri.KrediTaksidi, s.GiderTuru));
    }

    [Fact]
    public async Task Yeni_aylik_gider_odemesi_ve_alis_odemesi_tur_alir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kira = await Post<AylikGiderSablonDto>(c, "/api/aylik-giderler/sablonlar", new AylikGiderSablonYaz(Guid.NewGuid(), 0, "Deneme kira", "Kira", 100m, 31, DagilimBicimleri.Genel, [], Month));
        await Post<AylikGiderSatirDto>(c, $"/api/aylik-giderler/{kira.Id}/ode", Payment(kira));
        var fatura = await Post<AylikGiderSablonDto>(c, "/api/aylik-giderler/sablonlar", new AylikGiderSablonYaz(Guid.NewGuid(), 0, "Deneme fatura", "Fatura", 50m, 31, DagilimBicimleri.Genel, [], Month));
        await Post<AylikGiderSatirDto>(c, $"/api/aylik-giderler/{fatura.Id}/ode", Payment(fatura));

        int bagliId, doluId;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KasaDbContext>();
            var bagli = new IslemEntity { Tarih = Today, Cari = "Bağlanacak gider", TutarTl = 25m, Kanal = KanalEtiketleri.DagilimBekliyor, Tip = GiderTipi.Cari };
            var dolu = new IslemEntity { Tarih = Today, Cari = "Türlü gider", TutarTl = 15m, Kanal = KanalEtiketleri.DagilimBekliyor, Tip = GiderTipi.Cari, GiderTuru = GiderTurleri.KargoNakliye };
            db.Islemler.AddRange(bagli, dolu);
            db.SaveChanges();
            (bagliId, doluId) = (bagli.Id, dolu.Id);
        }
        var alis = await Post<AlisDto>(c, "/api/alis", new AlisYaz(0, Today, "Deneme tedarikçi", null, [new("Mal", 1_000m, [new(1, 1_000m)])]));
        alis = await Post<AlisDto>(c, $"/api/alis/{alis.Id}/odemeler", new AlisOdemeYaz(alis.Surum, Guid.NewGuid(), Today, 100m));
        alis = await Post<AlisDto>(c, $"/api/alis/{alis.Id}/odemeler", new AlisOdemeYaz(alis.Surum, Guid.NewGuid(), Today, 25m, MevcutIslemId: bagliId));
        await Post<AlisDto>(c, $"/api/alis/{alis.Id}/odemeler", new AlisOdemeYaz(alis.Surum, Guid.NewGuid(), Today, 15m, MevcutIslemId: doluId));

        using var kontrol = f.Services.CreateScope();
        var islemler = kontrol.ServiceProvider.GetRequiredService<KasaDbContext>().Islemler.AsNoTracking().ToList();
        Assert.Equal(GiderTurleri.KiraAidat, islemler.Single(i => i.Cari == "Deneme kira").GiderTuru);
        Assert.Equal(GiderTurleri.Fatura, islemler.Single(i => i.Cari == "Deneme fatura").GiderTuru);
        Assert.Equal(GiderTurleri.Tedarikci, islemler.Single(i => i.Cari == "Deneme tedarikçi" && i.TutarTl == 100m).GiderTuru);
        Assert.Equal(GiderTurleri.Tedarikci, islemler.Single(i => i.Id == bagliId).GiderTuru);
        Assert.Equal(GiderTurleri.KargoNakliye, islemler.Single(i => i.Id == doluId).GiderTuru);
    }
}
