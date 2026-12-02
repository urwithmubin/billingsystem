using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Platform.Modules.Store.Persistence;
using Platform.SharedKernel.Persistence;

#nullable disable

namespace Platform.Api.Migrations
{
    /// <inheritdoc />
    public partial class Store : Migration
    {
        private static readonly (string Schema, string Table)[] TenantTables =
        [
            ("store", "stores"),
            ("store", "stock_documents"),
            ("store", "stock_movements"),
            ("store", "store_locations"),
            ("store", "stock_balances"),
            ("store", "stock_document_lines"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "store");

            migrationBuilder.CreateTable(
                name: "stores",
                schema: "store",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    allow_negative_stock = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stores", x => x.id);
                    table.ForeignKey(
                        name: "fk_stores_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "core",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stores_companies_company_id",
                        column: x => x.company_id,
                        principalSchema: "core",
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_documents",
                schema: "store",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<int>(type: "integer", nullable: false),
                    document_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reference_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    remarks = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_documents", x => x.id);
                    table.ForeignKey(
                        name: "fk_stock_documents_companies_company_id",
                        column: x => x.company_id,
                        principalSchema: "core",
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_documents_projects_project_id",
                        column: x => x.project_id,
                        principalSchema: "project",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_documents_vendors_vendor_id",
                        column: x => x.vendor_id,
                        principalSchema: "master",
                        principalTable: "vendors",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_documents_warehouse_to_warehouse_id",
                        column: x => x.to_warehouse_id,
                        principalSchema: "store",
                        principalTable: "stores",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_documents_warehouse_warehouse_id",
                        column: x => x.warehouse_id,
                        principalSchema: "store",
                        principalTable: "stores",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_movements",
                schema: "store",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    movement_type = table.Column<int>(type: "integer", nullable: false),
                    movement_date = table.Column<DateOnly>(type: "date", nullable: false),
                    material_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    batch_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    brand_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_document_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_document_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    balance_after = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_movements", x => x.id);
                    table.ForeignKey(
                        name: "fk_stock_movements_materials_material_id",
                        column: x => x.material_id,
                        principalSchema: "master",
                        principalTable: "materials",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_projects_project_id",
                        column: x => x.project_id,
                        principalSchema: "project",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_warehouse_warehouse_id",
                        column: x => x.warehouse_id,
                        principalSchema: "store",
                        principalTable: "stores",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "store_locations",
                schema: "store",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_store_locations", x => x.id);
                    table.ForeignKey(
                        name: "fk_store_locations_warehouse_warehouse_id",
                        column: x => x.warehouse_id,
                        principalSchema: "store",
                        principalTable: "stores",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_balances",
                schema: "store",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    material_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    batch_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    average_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_balances", x => x.id);
                    table.ForeignKey(
                        name: "fk_stock_balances_materials_material_id",
                        column: x => x.material_id,
                        principalSchema: "master",
                        principalTable: "materials",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_balances_store_location_location_id",
                        column: x => x.location_id,
                        principalSchema: "store",
                        principalTable: "store_locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_balances_warehouse_warehouse_id",
                        column: x => x.warehouse_id,
                        principalSchema: "store",
                        principalTable: "stores",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_document_lines",
                schema: "store",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    stock_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    material_id = table.Column<Guid>(type: "uuid", nullable: false),
                    brand_id = table.Column<Guid>(type: "uuid", nullable: true),
                    uom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    base_quantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    batch_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    remarks = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_document_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_stock_document_lines_brands_brand_id",
                        column: x => x.brand_id,
                        principalSchema: "master",
                        principalTable: "brands",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_document_lines_materials_material_id",
                        column: x => x.material_id,
                        principalSchema: "master",
                        principalTable: "materials",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_document_lines_stock_documents_stock_document_id",
                        column: x => x.stock_document_id,
                        principalSchema: "store",
                        principalTable: "stock_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_stock_document_lines_store_location_location_id",
                        column: x => x.location_id,
                        principalSchema: "store",
                        principalTable: "store_locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_document_lines_store_location_to_location_id",
                        column: x => x.to_location_id,
                        principalSchema: "store",
                        principalTable: "store_locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_document_lines_uoms_uom_id",
                        column: x => x.uom_id,
                        principalSchema: "master",
                        principalTable: "uoms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stock_balances_location_id",
                schema: "store",
                table: "stock_balances",
                column: "location_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_balances_material_id",
                schema: "store",
                table: "stock_balances",
                column: "material_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_balances_tenant_id",
                schema: "store",
                table: "stock_balances",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_balances_tenant_id_material_id_warehouse_id_location_",
                schema: "store",
                table: "stock_balances",
                columns: new[] { "tenant_id", "material_id", "warehouse_id", "location_id", "batch_no" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_stock_balances_warehouse_id",
                schema: "store",
                table: "stock_balances",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_brand_id",
                schema: "store",
                table: "stock_document_lines",
                column: "brand_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_location_id",
                schema: "store",
                table: "stock_document_lines",
                column: "location_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_material_id",
                schema: "store",
                table: "stock_document_lines",
                column: "material_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_stock_document_id",
                schema: "store",
                table: "stock_document_lines",
                column: "stock_document_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_tenant_id",
                schema: "store",
                table: "stock_document_lines",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_to_location_id",
                schema: "store",
                table: "stock_document_lines",
                column: "to_location_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_uom_id",
                schema: "store",
                table: "stock_document_lines",
                column: "uom_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_company_id",
                schema: "store",
                table: "stock_documents",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_project_id",
                schema: "store",
                table: "stock_documents",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_tenant_id",
                schema: "store",
                table: "stock_documents",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_tenant_id_document_no",
                schema: "store",
                table: "stock_documents",
                columns: new[] { "tenant_id", "document_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_tenant_id_document_type_status_document_date",
                schema: "store",
                table: "stock_documents",
                columns: new[] { "tenant_id", "document_type", "status", "document_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_to_warehouse_id",
                schema: "store",
                table: "stock_documents",
                column: "to_warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_vendor_id",
                schema: "store",
                table: "stock_documents",
                column: "vendor_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_warehouse_id",
                schema: "store",
                table: "stock_documents",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_material_id",
                schema: "store",
                table: "stock_movements",
                column: "material_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_project_id",
                schema: "store",
                table: "stock_movements",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_source_document_type_source_document_id",
                schema: "store",
                table: "stock_movements",
                columns: new[] { "source_document_type", "source_document_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_id",
                schema: "store",
                table: "stock_movements",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_id_material_id_warehouse_id_movement",
                schema: "store",
                table: "stock_movements",
                columns: new[] { "tenant_id", "material_id", "warehouse_id", "movement_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_id_project_id_movement_date",
                schema: "store",
                table: "stock_movements",
                columns: new[] { "tenant_id", "project_id", "movement_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_warehouse_id",
                schema: "store",
                table: "stock_movements",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_store_locations_tenant_id",
                schema: "store",
                table: "store_locations",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_store_locations_warehouse_id_code",
                schema: "store",
                table: "store_locations",
                columns: new[] { "warehouse_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stores_branch_id",
                schema: "store",
                table: "stores",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_stores_company_id",
                schema: "store",
                table: "stores",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_stores_tenant_id",
                schema: "store",
                table: "stores",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_stores_tenant_id_code",
                schema: "store",
                table: "stores",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            foreach (var (schema, table) in TenantTables)
            {
                migrationBuilder.Sql(RowLevelSecurity.Enable(schema, table));
            }

            migrationBuilder.Sql(StockSql.MakeLedgerImmutable);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS stock_movements_immutable ON store.stock_movements; DROP FUNCTION IF EXISTS store.reject_movement_change();");

            migrationBuilder.DropTable(
                name: "stock_balances",
                schema: "store");

            migrationBuilder.DropTable(
                name: "stock_document_lines",
                schema: "store");

            migrationBuilder.DropTable(
                name: "stock_movements",
                schema: "store");

            migrationBuilder.DropTable(
                name: "stock_documents",
                schema: "store");

            migrationBuilder.DropTable(
                name: "store_locations",
                schema: "store");

            migrationBuilder.DropTable(
                name: "stores",
                schema: "store");
        }
    }
}
