using Kasa.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kasa.Api.Migrations;

/// <summary>
/// Gider türü (docs/specs/2026-12-02-gider-turleri.md): Islemler, EkstreKayitlar ve EkstreKurallar'a boş olabilen GiderTuru sütunu
/// eklenir. Tür yalnız sınıflandırmadır; hiçbir tutar, tarih ya da kanal değişmez. Geri dolum yalnız kaynağı bilinen giderleri
/// doldurur: alış ödemesine bağlı giderler Tedarikci, aylık gider ödemeleri şablon revizyonunun türünden (Kira, Maas, Fatura,
/// Diger). Elle girilmiş ve ekstreden gelmiş öteki giderler boş kalır (uydurulmaz).
/// </summary>
[DbContext(typeof(KasaDbContext))]
[Migration(Kimlik)]
public sealed class GiderTuruSutunlari : Migration
{
    public const string Kimlik = "20261202000100_GiderTuruSutunlari";

    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<string>("GiderTuru", "Islemler", type: "TEXT", nullable: true);
        m.AddColumn<string>("GiderTuru", "EkstreKayitlar", type: "TEXT", nullable: true);
        m.AddColumn<string>("GiderTuru", "EkstreKurallar", type: "TEXT", nullable: true);
        m.Sql("""
            UPDATE "Islemler" SET "GiderTuru" = 'Tedarikci'
            WHERE "Id" IN (SELECT "IslemId" FROM "AlisOdemeler");
            """);
        m.Sql("""
            UPDATE "Islemler" SET "GiderTuru" = (
                SELECT CASE r."Tur" WHEN 'Kira' THEN 'KiraAidat' WHEN 'Maas' THEN 'Maas' WHEN 'Fatura' THEN 'Fatura' WHEN 'Diger' THEN 'Diger' END
                FROM "AylikGiderOdemeler" o JOIN "AylikGiderRevizyonlar" r ON r."Id" = o."RevizyonId"
                WHERE o."IslemId" = "Islemler"."Id")
            WHERE "GiderTuru" IS NULL AND "Id" IN (SELECT "IslemId" FROM "AylikGiderOdemeler" WHERE "IslemId" IS NOT NULL);
            """);
    }

    // Girilmiş ve geri doldurulmuş türler geri alınınca kaybolur; geri dönüş için doğrulanmış yedek kullanılır.
    protected override void Down(MigrationBuilder m) => throw new NotSupportedException(
        "Gider türleri otomatik geri alınmaz; doğrulanmış yedek kullanın.");

    protected override void BuildTargetModel(ModelBuilder b) => GiderTuruSchemaModel.Build(b);
}
