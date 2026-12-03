using Microsoft.EntityFrameworkCore;

namespace Kasa.Api.Migrations;

// Migration models are frozen and never call runtime entity configuration.
internal static class GiderTuruSchemaModel
{
    internal static void Build(ModelBuilder b)
    {
        GelirWebPosSchemaModel.Build(b);
        b.Entity("Kasa.Api.Data.IslemEntity", e => e.Property<string>("GiderTuru").HasColumnType("TEXT"));
        b.Entity("Kasa.Api.Data.EkstreKayitEntity", e => e.Property<string>("GiderTuru").HasColumnType("TEXT"));
        b.Entity("Kasa.Api.Data.EkstreKuralEntity", e => e.Property<string>("GiderTuru").HasColumnType("TEXT"));
    }
}
