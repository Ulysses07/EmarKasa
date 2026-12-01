using Kasa.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kasa.Api.Migrations;

/// <summary>
/// Haftalık kanal gelirinin web POS kısmı (docs/specs/2026-12-01-webpos-komisyon-orani.md): Gelenler'e NOT NULL, varsayılan 0 sütunu
/// eklenir; mevcut satırlar 0 olur. Yalnız sütun ekler; tetikleyiciler, dizinler ve değerler aynen kalır.
/// </summary>
[DbContext(typeof(KasaDbContext))]
[Migration(Kimlik)]
public sealed class GelirWebPos : Migration
{
    public const string Kimlik = "20261201000100_GelirWebPos";

    protected override void Up(MigrationBuilder m) =>
        m.AddColumn<decimal>("WebPosTutarTl", "Gelenler", type: "TEXT", nullable: false, defaultValue: 0m);

    // Girilmiş web POS tutarları geri alınınca kaybolur; geri dönüş için doğrulanmış yedek kullanılır.
    protected override void Down(MigrationBuilder m) => throw new NotSupportedException(
        "Girilen web POS tutarları otomatik geri alınmaz; doğrulanmış yedek kullanın.");

    protected override void BuildTargetModel(ModelBuilder b) => GelirWebPosSchemaModel.Build(b);
}
