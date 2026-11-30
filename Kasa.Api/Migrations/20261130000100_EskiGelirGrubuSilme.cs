using Kasa.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kasa.Api.Migrations;

/// <summary>
/// Eski yinelenen gelir grubu silme (docs/specs/2026-11-30-kanal-geliri-silme.md, sahip kararı 30 Kasım 2026): eski grubun satırları
/// düzenlenemez ve gruba satır eklenemez (TR_Gelenler_EskiGrup_Insert/Update kalır), ama grup gerekçeyle bütün olarak silinebilir.
/// Yalnız silme tetikleyicisi kaldırılır; bütün grubun birlikte silinmesini DELETE /api/gelenler/{id} denetler. Şema modeli değişmez.
/// </summary>
[DbContext(typeof(KasaDbContext))]
[Migration(Kimlik)]
public sealed class EskiGelirGrubuSilme : Migration
{
    public const string Kimlik = "20261130000100_EskiGelirGrubuSilme";

    protected override void Up(MigrationBuilder m) => m.Sql("""
        DROP TRIGGER IF EXISTS "TR_Gelenler_EskiGrup_Delete";
        """);

    // Silinmiş eski gelir grupları geri getirilemez; tetikleyiciyi yeniden kurmak silinenleri döndürmez.
    protected override void Down(MigrationBuilder m) => throw new NotSupportedException(
        "Silinen eski gelir grupları otomatik geri alınmaz; doğrulanmış yedek kullanın.");

    protected override void BuildTargetModel(ModelBuilder b) => YapayZekaSchemaModel.Build(b);
}
