using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Platform.SharedKernel.Persistence;

#nullable disable

namespace Platform.Api.Migrations
{
    /// <inheritdoc />
    public partial class Messaging : Migration
    {
        private static readonly (string Schema, string Table)[] TenantTables =
        [
            ("core", "email_settings"),
            ("core", "whatsapp_settings"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "channel",
                schema: "core",
                table: "email_outbox",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "provider_message_id",
                schema: "core",
                table: "email_outbox",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sent_from",
                schema: "core",
                table: "email_outbox",
                type: "character varying(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "template_name",
                schema: "core",
                table: "email_outbox",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "template_values",
                schema: "core",
                table: "email_outbox",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "triggered_by",
                schema: "core",
                table: "email_outbox",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "email_settings",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    host = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    port = table.Column<int>(type: "integer", nullable: false),
                    username = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    password_encrypted = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    from_address = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    from_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_email_settings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "whatsapp_settings",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_account_id = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    access_token_encrypted = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    phone_number_id = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    display_phone_number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    verified_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    default_country_code = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    template_status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_whatsapp_settings", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_email_settings_tenant_id",
                schema: "core",
                table: "email_settings",
                column: "tenant_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_settings_tenant_id",
                schema: "core",
                table: "whatsapp_settings",
                column: "tenant_id",
                unique: true);

            foreach (var (schema, table) in TenantTables)
            {
                migrationBuilder.Sql(RowLevelSecurity.Enable(schema, table));
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "email_settings",
                schema: "core");

            migrationBuilder.DropTable(
                name: "whatsapp_settings",
                schema: "core");

            migrationBuilder.DropColumn(
                name: "channel",
                schema: "core",
                table: "email_outbox");

            migrationBuilder.DropColumn(
                name: "provider_message_id",
                schema: "core",
                table: "email_outbox");

            migrationBuilder.DropColumn(
                name: "sent_from",
                schema: "core",
                table: "email_outbox");

            migrationBuilder.DropColumn(
                name: "template_name",
                schema: "core",
                table: "email_outbox");

            migrationBuilder.DropColumn(
                name: "template_values",
                schema: "core",
                table: "email_outbox");

            migrationBuilder.DropColumn(
                name: "triggered_by",
                schema: "core",
                table: "email_outbox");
        }
    }
}
