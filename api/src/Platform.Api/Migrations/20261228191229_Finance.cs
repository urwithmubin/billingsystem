using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Platform.SharedKernel.Persistence;

#nullable disable

namespace Platform.Api.Migrations
{
    /// <inheritdoc />
    public partial class Finance : Migration
    {
        private static readonly (string Schema, string Table)[] TenantTables =
        [
            ("finance", "account_groups"),
            ("finance", "vouchers"),
            ("finance", "accounts"),
            ("finance", "bank_clearances"),
            ("finance", "posting_rules"),
            ("finance", "voucher_lines"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "finance");

            migrationBuilder.CreateTable(
                name: "account_groups",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    nature = table.Column<int>(type: "integer", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    system_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_groups", x => x.id);
                    table.ForeignKey(
                        name: "fk_account_groups_account_groups_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "finance",
                        principalTable: "account_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vouchers",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    voucher_type = table.Column<int>(type: "integer", nullable: false),
                    voucher_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    voucher_date = table.Column<DateOnly>(type: "date", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    narration = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    created_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    posted_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vouchers", x => x.id);
                    table.ForeignKey(
                        name: "fk_vouchers_companies_company_id",
                        column: x => x.company_id,
                        principalSchema: "core",
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "accounts",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    system_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    party_kind = table.Column<int>(type: "integer", nullable: true),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accounts", x => x.id);
                    table.ForeignKey(
                        name: "fk_accounts_account_groups_group_id",
                        column: x => x.group_id,
                        principalSchema: "finance",
                        principalTable: "account_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_accounts_company_bank_accounts_bank_account_id",
                        column: x => x.bank_account_id,
                        principalSchema: "core",
                        principalTable: "company_bank_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bank_clearances",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cleared_on = table.Column<DateOnly>(type: "date", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_clearances", x => x.id);
                    table.ForeignKey(
                        name: "fk_bank_clearances_ledger_account_account_id",
                        column: x => x.account_id,
                        principalSchema: "finance",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "posting_rules",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    key = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: true),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_posting_rules", x => x.id);
                    table.ForeignKey(
                        name: "fk_posting_rules_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "finance",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_posting_rules_companies_company_id",
                        column: x => x.company_id,
                        principalSchema: "core",
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "voucher_lines",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: true),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    narration = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_voucher_lines", x => x.id);
                    table.CheckConstraint("ck_voucher_lines_one_side", "debit >= 0 AND credit >= 0 AND (debit = 0 OR credit = 0)");
                    table.ForeignKey(
                        name: "fk_voucher_lines_ledger_account_account_id",
                        column: x => x.account_id,
                        principalSchema: "finance",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_voucher_lines_projects_project_id",
                        column: x => x.project_id,
                        principalSchema: "project",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_voucher_lines_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalSchema: "finance",
                        principalTable: "vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_account_groups_parent_id",
                schema: "finance",
                table: "account_groups",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_account_groups_tenant_id",
                schema: "finance",
                table: "account_groups",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_account_groups_tenant_id_name",
                schema: "finance",
                table: "account_groups",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_account_groups_tenant_id_system_key",
                schema: "finance",
                table: "account_groups",
                columns: new[] { "tenant_id", "system_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_accounts_bank_account_id",
                schema: "finance",
                table: "accounts",
                column: "bank_account_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_accounts_group_id",
                schema: "finance",
                table: "accounts",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_accounts_tenant_id",
                schema: "finance",
                table: "accounts",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_accounts_tenant_id_code",
                schema: "finance",
                table: "accounts",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_accounts_tenant_id_system_key",
                schema: "finance",
                table: "accounts",
                columns: new[] { "tenant_id", "system_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bank_clearances_account_id",
                schema: "finance",
                table: "bank_clearances",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_bank_clearances_tenant_id",
                schema: "finance",
                table: "bank_clearances",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_bank_clearances_tenant_id_account_id_source_type_source_id",
                schema: "finance",
                table: "bank_clearances",
                columns: new[] { "tenant_id", "account_id", "source_type", "source_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_posting_rules_account_id",
                schema: "finance",
                table: "posting_rules",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_posting_rules_company_id",
                schema: "finance",
                table: "posting_rules",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_posting_rules_tenant_id",
                schema: "finance",
                table: "posting_rules",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_posting_rules_tenant_id_kind_key_company_id",
                schema: "finance",
                table: "posting_rules",
                columns: new[] { "tenant_id", "kind", "key", "company_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_voucher_lines_account_id",
                schema: "finance",
                table: "voucher_lines",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_voucher_lines_party_id",
                schema: "finance",
                table: "voucher_lines",
                column: "party_id");

            migrationBuilder.CreateIndex(
                name: "ix_voucher_lines_project_id",
                schema: "finance",
                table: "voucher_lines",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_voucher_lines_tenant_id",
                schema: "finance",
                table: "voucher_lines",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_voucher_lines_voucher_id",
                schema: "finance",
                table: "voucher_lines",
                column: "voucher_id");

            migrationBuilder.CreateIndex(
                name: "ix_vouchers_company_id",
                schema: "finance",
                table: "vouchers",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_vouchers_tenant_id",
                schema: "finance",
                table: "vouchers",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_vouchers_tenant_id_voucher_date",
                schema: "finance",
                table: "vouchers",
                columns: new[] { "tenant_id", "voucher_date" });

            migrationBuilder.CreateIndex(
                name: "ix_vouchers_tenant_id_voucher_no",
                schema: "finance",
                table: "vouchers",
                columns: new[] { "tenant_id", "voucher_no" },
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
                name: "bank_clearances",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "posting_rules",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "voucher_lines",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "accounts",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "vouchers",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "account_groups",
                schema: "finance");
        }
    }
}
