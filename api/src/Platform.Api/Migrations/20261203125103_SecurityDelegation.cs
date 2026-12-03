using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Platform.SharedKernel.Persistence;

#nullable disable

namespace Platform.Api.Migrations
{
    /// <inheritdoc />
    public partial class SecurityDelegation : Migration
    {
        private static readonly (string Schema, string Table)[] TenantTables =
        [
            ("workflow", "approval_delegations"),
            ("auth", "password_reset_tokens"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "mfa_enabled",
                schema: "auth",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "mfa_last_step",
                schema: "auth",
                table: "users",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "mfa_recovery_codes",
                schema: "auth",
                table: "users",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string>(
                name: "mfa_secret",
                schema: "auth",
                table: "users",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "escalate_at",
                schema: "workflow",
                table: "approval_tasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "escalate_to_role_id",
                schema: "workflow",
                table: "approval_tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "escalate_to_user_id",
                schema: "workflow",
                table: "approval_tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "escalated_at",
                schema: "workflow",
                table: "approval_tasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "escalate_after_hours",
                schema: "workflow",
                table: "approval_levels",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "escalate_to_role_id",
                schema: "workflow",
                table: "approval_levels",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "escalate_to_user_id",
                schema: "workflow",
                table: "approval_levels",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "on_behalf_of_name",
                schema: "workflow",
                table: "approval_history",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "approval_delegations",
                schema: "workflow",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_user_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    to_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_user_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_delegations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "password_reset_tokens",
                schema: "auth",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    requested_by_ip = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_password_reset_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_password_reset_tokens_user_user_id",
                        column: x => x.user_id,
                        principalSchema: "auth",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_approval_tasks_status_escalate_at",
                schema: "workflow",
                table: "approval_tasks",
                columns: new[] { "status", "escalate_at" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_delegations_tenant_id",
                schema: "workflow",
                table: "approval_delegations",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_delegations_tenant_id_from_user_id_ends_on",
                schema: "workflow",
                table: "approval_delegations",
                columns: new[] { "tenant_id", "from_user_id", "ends_on" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_delegations_tenant_id_to_user_id_ends_on",
                schema: "workflow",
                table: "approval_delegations",
                columns: new[] { "tenant_id", "to_user_id", "ends_on" });

            migrationBuilder.CreateIndex(
                name: "ix_password_reset_tokens_tenant_id",
                schema: "auth",
                table: "password_reset_tokens",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_password_reset_tokens_token_hash",
                schema: "auth",
                table: "password_reset_tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_password_reset_tokens_user_id",
                schema: "auth",
                table: "password_reset_tokens",
                column: "user_id");

            foreach (var (schema, table) in TenantTables)
            {
                migrationBuilder.Sql(RowLevelSecurity.Enable(schema, table));
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "approval_delegations",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "password_reset_tokens",
                schema: "auth");

            migrationBuilder.DropIndex(
                name: "ix_approval_tasks_status_escalate_at",
                schema: "workflow",
                table: "approval_tasks");

            migrationBuilder.DropColumn(
                name: "mfa_enabled",
                schema: "auth",
                table: "users");

            migrationBuilder.DropColumn(
                name: "mfa_last_step",
                schema: "auth",
                table: "users");

            migrationBuilder.DropColumn(
                name: "mfa_recovery_codes",
                schema: "auth",
                table: "users");

            migrationBuilder.DropColumn(
                name: "mfa_secret",
                schema: "auth",
                table: "users");

            migrationBuilder.DropColumn(
                name: "escalate_at",
                schema: "workflow",
                table: "approval_tasks");

            migrationBuilder.DropColumn(
                name: "escalate_to_role_id",
                schema: "workflow",
                table: "approval_tasks");

            migrationBuilder.DropColumn(
                name: "escalate_to_user_id",
                schema: "workflow",
                table: "approval_tasks");

            migrationBuilder.DropColumn(
                name: "escalated_at",
                schema: "workflow",
                table: "approval_tasks");

            migrationBuilder.DropColumn(
                name: "escalate_after_hours",
                schema: "workflow",
                table: "approval_levels");

            migrationBuilder.DropColumn(
                name: "escalate_to_role_id",
                schema: "workflow",
                table: "approval_levels");

            migrationBuilder.DropColumn(
                name: "escalate_to_user_id",
                schema: "workflow",
                table: "approval_levels");

            migrationBuilder.DropColumn(
                name: "on_behalf_of_name",
                schema: "workflow",
                table: "approval_history");
        }
    }
}
