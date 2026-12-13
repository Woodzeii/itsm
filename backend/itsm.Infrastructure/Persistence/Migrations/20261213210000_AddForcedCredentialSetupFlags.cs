using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using itsm.Infrastructure.Persistence;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations;

[DbContext(typeof(ItsmDbContext))]
[Migration("20261213210000_AddForcedCredentialSetupFlags")]
public partial class AddForcedCredentialSetupFlags : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "must_change_password",
            schema: "public",
            table: "users",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "must_configure_two_factor",
            schema: "public",
            table: "users",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "must_change_password",
            schema: "public",
            table: "users");

        migrationBuilder.DropColumn(
            name: "must_configure_two_factor",
            schema: "public",
            table: "users");
    }
}
