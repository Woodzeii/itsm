using itsm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations;

[DbContext(typeof(ItsmDbContext))]
[Migration("20261221143000_AddKnowledgeBaseCategoryColor")]
public sealed class AddKnowledgeBaseCategoryColor : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "color",
            schema: "public",
            table: "knowledge_base_categories",
            type: "character varying(7)",
            maxLength: 7,
            nullable: false,
            defaultValue: "#64748b");

        migrationBuilder.Sql(
            """
            UPDATE "public"."knowledge_base_categories"
            SET "color" = CASE (("id" - 1) % 12)
                WHEN 0 THEN '#2563eb'
                WHEN 1 THEN '#7c3aed'
                WHEN 2 THEN '#db2777'
                WHEN 3 THEN '#ea580c'
                WHEN 4 THEN '#16a34a'
                WHEN 5 THEN '#0891b2'
                WHEN 6 THEN '#ca8a04'
                WHEN 7 THEN '#dc2626'
                WHEN 8 THEN '#4f46e5'
                WHEN 9 THEN '#0d9488'
                WHEN 10 THEN '#9333ea'
                ELSE '#c026d3'
            END;

            ALTER TABLE "public"."knowledge_base_categories"
            ALTER COLUMN "color" DROP DEFAULT;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "color",
            schema: "public",
            table: "knowledge_base_categories");
    }
}
