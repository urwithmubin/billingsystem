using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Platform.SharedKernel.Persistence;

#nullable disable

namespace Platform.Api.Migrations
{
    /// <inheritdoc />
    public partial class CompanyBankAccounts : Migration
    {
        private static readonly (string Schema, string Table)[] TenantTables =
        [
            ("core", "company_bank_accounts"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "company_bank_accounts",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    branch_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    account_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ifsc = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    use_for_receipts = table.Column<bool>(type: "boolean", nullable: false),
                    use_for_payments = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("pk_company_bank_accounts", x => x.id);
                    table.ForeignKey(
                        name: "fk_company_bank_accounts_company_company_id",
                        column: x => x.company_id,
                        principalSchema: "core",
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_company_bank_accounts_company_id",
                schema: "core",
                table: "company_bank_accounts",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_company_bank_accounts_tenant_id",
                schema: "core",
                table: "company_bank_accounts",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_company_bank_accounts_tenant_id_company_id_account_no",
                schema: "core",
                table: "company_bank_accounts",
                columns: new[] { "tenant_id", "company_id", "account_no" },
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
                name: "company_bank_accounts",
                schema: "core");
        }
    }
}
