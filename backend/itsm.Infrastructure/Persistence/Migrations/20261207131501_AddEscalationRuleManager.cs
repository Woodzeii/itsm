using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEscalationRuleManager : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "manager_user_id",
                schema: "public",
                table: "escalation_rules",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_escalation_rules_manager_user_id",
                schema: "public",
                table: "escalation_rules",
                column: "manager_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_escalation_rules_users_manager_user_id",
                schema: "public",
                table: "escalation_rules",
                column: "manager_user_id",
                principalSchema: "public",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_escalation_rules_users_manager_user_id",
                schema: "public",
                table: "escalation_rules");

            migrationBuilder.DropIndex(
                name: "ix_escalation_rules_manager_user_id",
                schema: "public",
                table: "escalation_rules");

            migrationBuilder.DropColumn(
                name: "manager_user_id",
                schema: "public",
                table: "escalation_rules");
        }
    }
}
