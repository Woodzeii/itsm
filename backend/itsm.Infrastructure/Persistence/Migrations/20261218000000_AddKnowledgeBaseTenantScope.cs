using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddKnowledgeBaseTenantScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_system_article",
                schema: "public",
                table: "knowledge_base_articles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "tenant_id",
                schema: "public",
                table: "knowledge_base_articles",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql(
                """
                UPDATE "public"."knowledge_base_articles"
                SET "tenant_id" = 1,
                    "is_system_article" = TRUE;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_knowledge_base_articles_tenant_id",
                schema: "public",
                table: "knowledge_base_articles",
                column: "tenant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_knowledge_base_articles_tenant_id",
                schema: "public",
                table: "knowledge_base_articles");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "public",
                table: "knowledge_base_articles");

            migrationBuilder.DropColumn(
                name: "is_system_article",
                schema: "public",
                table: "knowledge_base_articles");
        }
    }
}
