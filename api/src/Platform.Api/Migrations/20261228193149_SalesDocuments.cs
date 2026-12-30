using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Platform.SharedKernel.Persistence;

#nullable disable

namespace Platform.Api.Migrations
{
    /// <inheritdoc />
    public partial class SalesDocuments : Migration
    {
        /// <summary>
        /// Gives orders made before this migration the customer details and totals that new ones store. Row-level security is
        /// lifted from the tables read here for the update, because a migration runs for no tenant and would see no rows.
        /// </summary>
        private const string FillExistingOrders = """
            ALTER TABLE sales.customer_orders NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE sales.customer_order_lines NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE master.customers NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE core.companies NO FORCE ROW LEVEL SECURITY;
            UPDATE sales.customer_order_lines SET line_total = taxable_amount;
            UPDATE sales.customer_orders o SET
                customer_name = c.legal_name, customer_tax_no = c.tax_registration_no,
                billing_line1 = c.billing_line1, billing_line2 = c.billing_line2, billing_city = c.billing_city,
                billing_state = c.billing_state, billing_postal_code = c.billing_postal_code, billing_country = c.billing_country,
                shipping_line1 = c.shipping_line1, shipping_line2 = c.shipping_line2, shipping_city = c.shipping_city,
                shipping_state = c.shipping_state, shipping_postal_code = c.shipping_postal_code, shipping_country = c.shipping_country,
                place_of_supply = c.billing_state,
                supply_type = CASE WHEN lower(trim(k.state)) = lower(trim(c.billing_state)) THEN 1 ELSE 2 END,
                subtotal = t.total, taxable_total = t.total, gross_total = t.total
            FROM master.customers c, core.companies k,
                (SELECT x.id, coalesce(sum(l.taxable_amount), 0) AS total
                 FROM sales.customer_orders x LEFT JOIN sales.customer_order_lines l ON l.customer_order_id = x.id GROUP BY x.id) t
            WHERE c.id = o.customer_id AND k.id = o.company_id AND t.id = o.id;
            ALTER TABLE sales.customer_orders FORCE ROW LEVEL SECURITY;
            ALTER TABLE sales.customer_order_lines FORCE ROW LEVEL SECURITY;
            ALTER TABLE master.customers FORCE ROW LEVEL SECURITY;
            ALTER TABLE core.companies FORCE ROW LEVEL SECURITY;
            """;

        private static readonly (string Schema, string Table)[] TenantTables =
        [
            ("sales", "customer_order_taxes"),
            ("sales", "delivery_challans"),
            ("sales", "quote_custom_fields"),
            ("sales", "quote_preferences"),
            ("sales", "quotes"),
            ("sales", "delivery_challan_lines"),
            ("sales", "delivery_challan_taxes"),
            ("sales", "eway_bills"),
            ("sales", "quote_lines"),
            ("sales", "quote_taxes"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_customer_order_lines_customer_orders_customer_order_id",
                schema: "sales",
                table: "customer_order_lines");

            migrationBuilder.RenameColumn(
                name: "amount",
                schema: "sales",
                table: "customer_order_lines",
                newName: "taxable_amount");

            migrationBuilder.RenameIndex(
                name: "ix_customer_order_lines_customer_order_id",
                schema: "sales",
                table: "customer_order_lines",
                newName: "ix_customer_order_lines_document_id");

            migrationBuilder.AddColumn<Guid>(
                name: "quote_id",
                schema: "sales",
                table: "invoices",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "addition_total",
                schema: "sales",
                table: "customer_orders",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "billing_city",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_country",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_line1",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_line2",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_postal_code",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_state",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "branch_id",
                schema: "sales",
                table: "customer_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "customer_name",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "customer_tax_no",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "discount_total",
                schema: "sales",
                table: "customer_orders",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "expected_delivery",
                schema: "sales",
                table: "customer_orders",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "gross_total",
                schema: "sales",
                table: "customer_orders",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "place_of_supply",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "quote_id",
                schema: "sales",
                table: "customer_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shipping_city",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shipping_country",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shipping_line1",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shipping_line2",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shipping_postal_code",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shipping_state",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "subtotal",
                schema: "sales",
                table: "customer_orders",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "supply_type",
                schema: "sales",
                table: "customer_orders",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "taxable_total",
                schema: "sales",
                table: "customer_orders",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "terms",
                schema: "sales",
                table: "customer_orders",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "discount_amount",
                schema: "sales",
                table: "customer_order_lines",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "discount_percent",
                schema: "sales",
                table: "customer_order_lines",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "hsn_sac",
                schema: "sales",
                table: "customer_order_lines",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "line_total",
                schema: "sales",
                table: "customer_order_lines",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "tax_amount",
                schema: "sales",
                table: "customer_order_lines",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "tax_category_id",
                schema: "sales",
                table: "customer_order_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "customer_order_taxes",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    tax_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    base_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_order_taxes", x => x.id);
                    table.ForeignKey(
                        name: "fk_customer_order_taxes_customer_orders_document_id",
                        column: x => x.customer_order_id,
                        principalSchema: "sales",
                        principalTable: "customer_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "delivery_challans",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    challan_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    challan_date = table.Column<DateOnly>(type: "date", nullable: false),
                    challan_type = table.Column<int>(type: "integer", nullable: false),
                    reference_no = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    customer_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    transport_mode = table.Column<int>(type: "integer", nullable: true),
                    transporter_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    vehicle_no = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    transport_doc_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    delivered_on = table.Column<DateOnly>(type: "date", nullable: true),
                    close_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_tax_no = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    billing_line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    billing_line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    billing_city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    billing_state = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    billing_postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    billing_country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    shipping_line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    shipping_line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    shipping_city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    shipping_state = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    shipping_postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    shipping_country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    place_of_supply = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    supply_type = table.Column<int>(type: "integer", nullable: false),
                    subtotal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    discount_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    taxable_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    addition_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    gross_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    remarks = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    terms = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delivery_challans", x => x.id);
                    table.ForeignKey(
                        name: "fk_delivery_challans_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "core",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_challans_companies_company_id",
                        column: x => x.company_id,
                        principalSchema: "core",
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_challans_customer_orders_customer_order_id",
                        column: x => x.customer_order_id,
                        principalSchema: "sales",
                        principalTable: "customer_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_challans_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "master",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_challans_invoice_invoice_id",
                        column: x => x.invoice_id,
                        principalSchema: "sales",
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_delivery_challans_projects_project_id",
                        column: x => x.project_id,
                        principalSchema: "project",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "quote_custom_fields",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    type = table.Column<int>(type: "integer", nullable: false),
                    choices = table.Column<List<string>>(type: "text[]", nullable: false),
                    required = table.Column<bool>(type: "boolean", nullable: false),
                    show_in_list = table.Column<bool>(type: "boolean", nullable: false),
                    show_in_print = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quote_custom_fields", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "quote_preferences",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    validity_days = table.Column<int>(type: "integer", nullable: false),
                    terms = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    remarks = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quote_preferences", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "quotes",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    quote_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    quote_date = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: true),
                    reference_no = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    emailed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decline_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    custom_fields = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_tax_no = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    billing_line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    billing_line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    billing_city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    billing_state = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    billing_postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    billing_country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    shipping_line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    shipping_line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    shipping_city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    shipping_state = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    shipping_postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    shipping_country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    place_of_supply = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    supply_type = table.Column<int>(type: "integer", nullable: false),
                    subtotal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    discount_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    taxable_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    addition_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    gross_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    remarks = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    terms = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quotes", x => x.id);
                    table.ForeignKey(
                        name: "fk_quotes_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "core",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_quotes_companies_company_id",
                        column: x => x.company_id,
                        principalSchema: "core",
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_quotes_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "master",
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_quotes_projects_project_id",
                        column: x => x.project_id,
                        principalSchema: "project",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_challan_lines",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_challan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    material_id = table.Column<Guid>(type: "uuid", nullable: true),
                    service_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    hsn_sac = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    uom_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    discount_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    discount_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    taxable_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    tax_category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tax_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    line_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delivery_challan_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_delivery_challan_lines_delivery_challans_delivery_challan_id",
                        column: x => x.delivery_challan_id,
                        principalSchema: "sales",
                        principalTable: "delivery_challans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_delivery_challan_lines_materials_material_id",
                        column: x => x.material_id,
                        principalSchema: "master",
                        principalTable: "materials",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_challan_lines_services_service_id",
                        column: x => x.service_id,
                        principalSchema: "master",
                        principalTable: "services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_challan_lines_tax_categories_tax_category_id",
                        column: x => x.tax_category_id,
                        principalSchema: "master",
                        principalTable: "tax_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_challan_lines_uoms_uom_id",
                        column: x => x.uom_id,
                        principalSchema: "master",
                        principalTable: "uoms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_challan_taxes",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_challan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    tax_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    base_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delivery_challan_taxes", x => x.id);
                    table.ForeignKey(
                        name: "fk_delivery_challan_taxes_delivery_challans_delivery_challan_id",
                        column: x => x.delivery_challan_id,
                        principalSchema: "sales",
                        principalTable: "delivery_challans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "eway_bills",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    challan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sub_supply_type = table.Column<int>(type: "integer", nullable: false),
                    sub_supply_description = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    dispatch_line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    dispatch_line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    dispatch_city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    dispatch_state = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    dispatch_postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    dispatch_country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    delivery_line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    delivery_line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    delivery_city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    delivery_state = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    delivery_postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    delivery_country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    transport_mode = table.Column<int>(type: "integer", nullable: true),
                    distance_km = table.Column<int>(type: "integer", nullable: false),
                    transporter_id = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    transporter_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    vehicle_no = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    over_dimensional = table.Column<bool>(type: "boolean", nullable: false),
                    transport_doc_no = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    transport_doc_date = table.Column<DateOnly>(type: "date", nullable: true),
                    eway_bill_no = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    generated_on = table.Column<DateOnly>(type: "date", nullable: true),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("pk_eway_bills", x => x.id);
                    table.CheckConstraint("ck_eway_bills_source", "(invoice_id IS NULL) <> (challan_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_eway_bills_companies_company_id",
                        column: x => x.company_id,
                        principalSchema: "core",
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_eway_bills_delivery_challans_challan_id",
                        column: x => x.challan_id,
                        principalSchema: "sales",
                        principalTable: "delivery_challans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_eway_bills_invoice_invoice_id",
                        column: x => x.invoice_id,
                        principalSchema: "sales",
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "quote_lines",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quote_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    material_id = table.Column<Guid>(type: "uuid", nullable: true),
                    service_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    hsn_sac = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    uom_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    discount_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    discount_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    taxable_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    tax_category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tax_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    line_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quote_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_quote_lines_materials_material_id",
                        column: x => x.material_id,
                        principalSchema: "master",
                        principalTable: "materials",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_quote_lines_quotes_document_id",
                        column: x => x.quote_id,
                        principalSchema: "sales",
                        principalTable: "quotes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_quote_lines_services_service_id",
                        column: x => x.service_id,
                        principalSchema: "master",
                        principalTable: "services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_quote_lines_tax_categories_tax_category_id",
                        column: x => x.tax_category_id,
                        principalSchema: "master",
                        principalTable: "tax_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_quote_lines_uoms_uom_id",
                        column: x => x.uom_id,
                        principalSchema: "master",
                        principalTable: "uoms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "quote_taxes",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quote_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    tax_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    base_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quote_taxes", x => x.id);
                    table.ForeignKey(
                        name: "fk_quote_taxes_quotes_document_id",
                        column: x => x.quote_id,
                        principalSchema: "sales",
                        principalTable: "quotes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_invoices_quote_id",
                schema: "sales",
                table: "invoices",
                column: "quote_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_orders_branch_id",
                schema: "sales",
                table: "customer_orders",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_orders_quote_id",
                schema: "sales",
                table: "customer_orders",
                column: "quote_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_order_lines_tax_category_id",
                schema: "sales",
                table: "customer_order_lines",
                column: "tax_category_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_order_taxes_document_id",
                schema: "sales",
                table: "customer_order_taxes",
                column: "customer_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_order_taxes_tenant_id",
                schema: "sales",
                table: "customer_order_taxes",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challan_lines_delivery_challan_id",
                schema: "sales",
                table: "delivery_challan_lines",
                column: "delivery_challan_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challan_lines_material_id",
                schema: "sales",
                table: "delivery_challan_lines",
                column: "material_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challan_lines_service_id",
                schema: "sales",
                table: "delivery_challan_lines",
                column: "service_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challan_lines_tax_category_id",
                schema: "sales",
                table: "delivery_challan_lines",
                column: "tax_category_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challan_lines_tenant_id",
                schema: "sales",
                table: "delivery_challan_lines",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challan_lines_uom_id",
                schema: "sales",
                table: "delivery_challan_lines",
                column: "uom_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challan_taxes_delivery_challan_id",
                schema: "sales",
                table: "delivery_challan_taxes",
                column: "delivery_challan_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challan_taxes_tenant_id",
                schema: "sales",
                table: "delivery_challan_taxes",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challans_branch_id",
                schema: "sales",
                table: "delivery_challans",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challans_company_id",
                schema: "sales",
                table: "delivery_challans",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challans_customer_id",
                schema: "sales",
                table: "delivery_challans",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challans_customer_order_id",
                schema: "sales",
                table: "delivery_challans",
                column: "customer_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challans_invoice_id",
                schema: "sales",
                table: "delivery_challans",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challans_project_id",
                schema: "sales",
                table: "delivery_challans",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challans_tenant_id",
                schema: "sales",
                table: "delivery_challans",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challans_tenant_id_challan_date",
                schema: "sales",
                table: "delivery_challans",
                columns: new[] { "tenant_id", "challan_date" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_challans_tenant_id_challan_no",
                schema: "sales",
                table: "delivery_challans",
                columns: new[] { "tenant_id", "challan_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_eway_bills_challan_id",
                schema: "sales",
                table: "eway_bills",
                column: "challan_id",
                unique: true,
                filter: "status <> 3");

            migrationBuilder.CreateIndex(
                name: "ix_eway_bills_company_id",
                schema: "sales",
                table: "eway_bills",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_eway_bills_invoice_id",
                schema: "sales",
                table: "eway_bills",
                column: "invoice_id",
                unique: true,
                filter: "status <> 3");

            migrationBuilder.CreateIndex(
                name: "ix_eway_bills_tenant_id",
                schema: "sales",
                table: "eway_bills",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_eway_bills_tenant_id_eway_bill_no",
                schema: "sales",
                table: "eway_bills",
                columns: new[] { "tenant_id", "eway_bill_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_quote_custom_fields_tenant_id",
                schema: "sales",
                table: "quote_custom_fields",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_quote_custom_fields_tenant_id_sequence",
                schema: "sales",
                table: "quote_custom_fields",
                columns: new[] { "tenant_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_quote_lines_document_id",
                schema: "sales",
                table: "quote_lines",
                column: "quote_id");

            migrationBuilder.CreateIndex(
                name: "ix_quote_lines_material_id",
                schema: "sales",
                table: "quote_lines",
                column: "material_id");

            migrationBuilder.CreateIndex(
                name: "ix_quote_lines_service_id",
                schema: "sales",
                table: "quote_lines",
                column: "service_id");

            migrationBuilder.CreateIndex(
                name: "ix_quote_lines_tax_category_id",
                schema: "sales",
                table: "quote_lines",
                column: "tax_category_id");

            migrationBuilder.CreateIndex(
                name: "ix_quote_lines_tenant_id",
                schema: "sales",
                table: "quote_lines",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_quote_lines_uom_id",
                schema: "sales",
                table: "quote_lines",
                column: "uom_id");

            migrationBuilder.CreateIndex(
                name: "ix_quote_preferences_tenant_id",
                schema: "sales",
                table: "quote_preferences",
                column: "tenant_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_quote_taxes_document_id",
                schema: "sales",
                table: "quote_taxes",
                column: "quote_id");

            migrationBuilder.CreateIndex(
                name: "ix_quote_taxes_tenant_id",
                schema: "sales",
                table: "quote_taxes",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_quotes_branch_id",
                schema: "sales",
                table: "quotes",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_quotes_company_id",
                schema: "sales",
                table: "quotes",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_quotes_customer_id",
                schema: "sales",
                table: "quotes",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_quotes_project_id",
                schema: "sales",
                table: "quotes",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_quotes_tenant_id",
                schema: "sales",
                table: "quotes",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_quotes_tenant_id_quote_date",
                schema: "sales",
                table: "quotes",
                columns: new[] { "tenant_id", "quote_date" });

            migrationBuilder.CreateIndex(
                name: "ix_quotes_tenant_id_quote_no",
                schema: "sales",
                table: "quotes",
                columns: new[] { "tenant_id", "quote_no" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_customer_order_lines_customer_orders_document_id",
                schema: "sales",
                table: "customer_order_lines",
                column: "customer_order_id",
                principalSchema: "sales",
                principalTable: "customer_orders",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_customer_order_lines_tax_categories_tax_category_id",
                schema: "sales",
                table: "customer_order_lines",
                column: "tax_category_id",
                principalSchema: "master",
                principalTable: "tax_categories",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_customer_orders_branches_branch_id",
                schema: "sales",
                table: "customer_orders",
                column: "branch_id",
                principalSchema: "core",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_customer_orders_quote_quote_id",
                schema: "sales",
                table: "customer_orders",
                column: "quote_id",
                principalSchema: "sales",
                principalTable: "quotes",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_invoices_quote_quote_id",
                schema: "sales",
                table: "invoices",
                column: "quote_id",
                principalSchema: "sales",
                principalTable: "quotes",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(FillExistingOrders);

            foreach (var (schema, table) in TenantTables)
            {
                migrationBuilder.Sql(RowLevelSecurity.Enable(schema, table));
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_customer_order_lines_customer_orders_document_id",
                schema: "sales",
                table: "customer_order_lines");

            migrationBuilder.DropForeignKey(
                name: "fk_customer_order_lines_tax_categories_tax_category_id",
                schema: "sales",
                table: "customer_order_lines");

            migrationBuilder.DropForeignKey(
                name: "fk_customer_orders_branches_branch_id",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropForeignKey(
                name: "fk_customer_orders_quote_quote_id",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropForeignKey(
                name: "fk_invoices_quote_quote_id",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropTable(
                name: "customer_order_taxes",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "delivery_challan_lines",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "delivery_challan_taxes",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "eway_bills",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "quote_custom_fields",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "quote_lines",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "quote_preferences",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "quote_taxes",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "delivery_challans",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "quotes",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "ix_invoices_quote_id",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropIndex(
                name: "ix_customer_orders_branch_id",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropIndex(
                name: "ix_customer_orders_quote_id",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropIndex(
                name: "ix_customer_order_lines_tax_category_id",
                schema: "sales",
                table: "customer_order_lines");

            migrationBuilder.DropColumn(
                name: "quote_id",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "addition_total",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "billing_city",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "billing_country",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "billing_line1",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "billing_line2",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "billing_postal_code",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "billing_state",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "branch_id",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "customer_name",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "customer_tax_no",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "discount_total",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "expected_delivery",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "gross_total",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "place_of_supply",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "quote_id",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "shipping_city",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "shipping_country",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "shipping_line1",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "shipping_line2",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "shipping_postal_code",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "shipping_state",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "subtotal",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "supply_type",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "taxable_total",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "terms",
                schema: "sales",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "discount_amount",
                schema: "sales",
                table: "customer_order_lines");

            migrationBuilder.DropColumn(
                name: "discount_percent",
                schema: "sales",
                table: "customer_order_lines");

            migrationBuilder.DropColumn(
                name: "hsn_sac",
                schema: "sales",
                table: "customer_order_lines");

            migrationBuilder.DropColumn(
                name: "line_total",
                schema: "sales",
                table: "customer_order_lines");

            migrationBuilder.DropColumn(
                name: "tax_amount",
                schema: "sales",
                table: "customer_order_lines");

            migrationBuilder.DropColumn(
                name: "tax_category_id",
                schema: "sales",
                table: "customer_order_lines");

            migrationBuilder.RenameColumn(
                name: "taxable_amount",
                schema: "sales",
                table: "customer_order_lines",
                newName: "amount");

            migrationBuilder.RenameIndex(
                name: "ix_customer_order_lines_document_id",
                schema: "sales",
                table: "customer_order_lines",
                newName: "ix_customer_order_lines_customer_order_id");

            migrationBuilder.AddForeignKey(
                name: "fk_customer_order_lines_customer_orders_customer_order_id",
                schema: "sales",
                table: "customer_order_lines",
                column: "customer_order_id",
                principalSchema: "sales",
                principalTable: "customer_orders",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
