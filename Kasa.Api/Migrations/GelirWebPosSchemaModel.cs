using Microsoft.EntityFrameworkCore;

namespace Kasa.Api.Migrations;

// Migration models are frozen and never call runtime entity configuration.
internal static class GelirWebPosSchemaModel
{
    internal static void Build(ModelBuilder b)
    {
        YapayZekaSchemaModel.Build(b);
        b.Entity("Kasa.Api.Data.GelenEntity", e =>
            e.Property<decimal>("WebPosTutarTl").ValueGeneratedOnAdd().HasColumnType("TEXT").HasDefaultValue(0m));
    }
}
