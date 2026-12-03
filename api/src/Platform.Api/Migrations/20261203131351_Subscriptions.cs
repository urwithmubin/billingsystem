using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Api.Migrations
{
    /// <inheritdoc />
    public partial class Subscriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "grace_days",
                schema: "core",
                table: "tenants",
                type: "integer",
                nullable: false,
                defaultValue: 15);

            migrationBuilder.AddColumn<Guid>(
                name: "plan_id",
                schema: "core",
                table: "tenants",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "subscription_ends_on",
                schema: "core",
                table: "tenants",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "plans",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    features = table.Column<List<string>>(type: "text[]", nullable: false),
                    max_users = table.Column<int>(type: "integer", nullable: true),
                    max_companies = table.Column<int>(type: "integer", nullable: true),
                    max_projects = table.Column<int>(type: "integer", nullable: true),
                    max_storage_mb = table.Column<int>(type: "integer", nullable: true),
                    max_invoices_per_month = table.Column<int>(type: "integer", nullable: true),
                    default_days = table.Column<int>(type: "integer", nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plans", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_plans_code",
                schema: "core",
                table: "plans",
                column: "code",
                unique: true);

            // Standard plans. Existing tenants keep no plan (unlimited); new tenants start on the trial.
            migrationBuilder.Sql("""
                INSERT INTO core.plans (id, code, name, description, features, max_users, max_companies, max_projects, max_storage_mb, max_invoices_per_month, default_days, sort_order, is_active)
                VALUES
                  ('0193a000-0000-7000-8000-000000000001', 'TRIAL', 'Trial', '30 days with every module, for a small team.', '{store,sales,expenses,people,reports}', 5, 2, 10, 500, 50, 30, 1, true),
                  ('0193a000-0000-7000-8000-000000000002', 'BASIC', 'Basic', 'Billing, expenses and reports for a small business.', '{sales,expenses,reports}', 10, 1, 25, 2048, 300, 365, 2, true),
                  ('0193a000-0000-7000-8000-000000000003', 'PROFESSIONAL', 'Professional', 'Every module for a growing business.', '{store,sales,expenses,people,reports}', 50, 5, 200, 20480, 3000, 365, 3, true),
                  ('0193a000-0000-7000-8000-000000000004', 'ENTERPRISE', 'Enterprise', 'Every module, no limits.', '{store,sales,expenses,people,reports}', NULL, NULL, NULL, NULL, NULL, 365, 4, true);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "plans",
                schema: "core");

            migrationBuilder.DropColumn(
                name: "grace_days",
                schema: "core",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "plan_id",
                schema: "core",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "subscription_ends_on",
                schema: "core",
                table: "tenants");
        }
    }
}
