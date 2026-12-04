using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Platform.Modules.Masters.Endpoints;
using Platform.SharedKernel.Http;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class ImportTests(PlatformFactory factory)
{
    private static MultipartFormDataContent File(string name, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", name);
        return form;
    }

    private static MultipartFormDataContent Csv(string text) => File("import.csv", Encoding.UTF8.GetBytes(text));

    private static async Task<ImportResult> Import(HttpClient client, string path, MultipartFormDataContent file, bool apply) =>
        await Read<ImportResult>(await client.PostAsync($"/api/v1/{path}/import?dryRun={(!apply).ToString().ToLowerInvariant()}", file));

    [Fact]
    public async Task Template_has_the_columns_in_csv_and_xlsx()
    {
        var client = await factory.CreateSignedInClientAsync();

        var csv = await client.GetStringAsync("/api/v1/customers/import/template?format=csv");
        Assert.StartsWith("Code,Legal name,", csv.TrimStart('﻿'));

        var xlsx = await client.GetByteArrayAsync("/api/v1/materials/import/template");
        using var zip = new ZipArchive(new MemoryStream(xlsx));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet1.xml"));
        var columns = await client.GetFromJsonAsync<List<ImportColumn>>("/api/v1/materials/import/columns");
        Assert.Contains(columns!, c => c is { Name: "Base UOM", Required: true });
    }

    [Fact]
    public async Task Dry_run_reports_every_bad_cell_with_its_line_and_saves_nothing()
    {
        var client = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var file = $"""
            Code,Legal name,Email,Payment terms days,TDS code,Requires PO
            C1{s},Good Co,a@b.com,30,,No
            C2{s},,not-an-email,abc,NOPE{s},maybe
            C1{s},Duplicate Co,,,,
            """;

        var result = await Import(client, "customers", Csv(file), apply: true);

        Assert.False(result.Applied);
        Assert.Equal(3, result.Rows);
        Assert.Contains(result.Errors, e => e is { Line: 3, Field: "Legal name" });
        Assert.Contains(result.Errors, e => e is { Line: 3, Field: "Payment terms days" });
        Assert.Contains(result.Errors, e => e is { Line: 3, Field: "TDS code" });
        Assert.Contains(result.Errors, e => e is { Line: 3, Field: "Requires PO" });
        Assert.Contains(result.Errors, e => e is { Line: 3, Field: "Email" });
        Assert.Single(result.Errors, e => e is { Line: 3, Field: "Legal name" });
        Assert.Contains(result.Errors, e => e.Line == 4 && e.Message.Contains("more than once"));
        var page = await client.GetFromJsonAsync<PagedResult<JsonElement>>($"/api/v1/customers?search=C1{s}");
        Assert.Empty(page!.Items);
    }

    [Fact]
    public async Task Missing_required_column_is_reported_once()
    {
        var client = await factory.CreateSignedInClientAsync();
        var result = await Import(client, "vendors", Csv("Code,Name\nV1,Someone\n"), apply: false);
        Assert.Single(result.Errors);
        Assert.Contains("Legal name", result.Errors[0].Message);
    }

    [Fact]
    public async Task Apply_creates_rows_resolving_codes_and_skips_existing_codes()
    {
        var client = await factory.CreateSignedInClientAsync();
        var s = Unique();
        await Read<NamedDto>(await client.PostAsJsonAsync("/api/v1/material-subtypes",
            new NamedRequest($"ST{s}", "Rebar", (await Read<NamedDto>(await client.PostAsJsonAsync("/api/v1/material-types", new NamedRequest($"T{s}", "Steel", null, null, null)))).Id, null, null)));
        var file = $"""
            Code,Name,Subtype code,Base UOM,HSN code,Tax category,Stockable,Reorder level,Standard rate,Status
            m1{s},TMT 12mm,st{s},PCS,7214,GST18,Yes,"1,000",62.50,Active
            M2{s},Binding wire,ST{s},PCS,,,No,,,Inactive
            """;

        var preview = await Import(client, "materials", Csv(file), apply: false);
        Assert.Empty(preview.Errors);
        Assert.Equal(2, preview.Created);
        Assert.False(preview.Applied);

        var applied = await Import(client, "materials", Csv(file), apply: true);
        Assert.True(applied.Applied);
        Assert.Equal(2, applied.Created);

        var material = await client.GetFromJsonAsync<MaterialDto>($"/api/v1/materials/{await IdOf(client, "/api/v1/materials", $"M1{s}")}");
        Assert.Equal("PCS", material!.BaseUomCode);
        Assert.Equal(1000m, material.ReorderLevel);
        Assert.Equal(62.50m, material.StandardRate);
        Assert.NotNull(material.TaxCategoryId);

        var again = await Import(client, "materials", Csv(file), apply: true);
        Assert.Equal(0, again.Created);
        Assert.Equal(2, again.Skipped);
        Assert.Contains($"M1{s}", again.SkippedCodes);
    }

    [Fact]
    public async Task Xlsx_upload_creates_projects_and_employees()
    {
        var client = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(client, $"CO{s}");

        var projects = Xlsx.Table(["Code", "Name", "Company code", "Start date", "End date", "Budget amount", "Project status"],
            [[$"P{s}", "Fit-out", company.Code, "01/04/2026", "46477", "250000", "On hold"]], "projects");
        var result = await Import(client, "projects", File("projects.xlsx", projects), apply: true);
        Assert.True(result.Applied, string.Join("; ", result.Errors.Select(e => $"{e.Field}: {e.Message}")));
        var project = await client.GetFromJsonAsync<ProjectDto>($"/api/v1/projects/{await IdOf(client, "/api/v1/projects", $"P{s}")}");
        Assert.Equal(new DateOnly(2026, 4, 1), project!.StartDate);
        Assert.Equal(new DateOnly(2027, 3, 31), project.EndDate);
        Assert.Equal(Platform.Modules.Masters.Domain.ProjectStatus.OnHold, project.ProjectStatus);

        var employees = $"""
            Code,Name,Company code,Joined on,Cost method,Hourly cost,Monthly cost
            E{s},Anita,{company.Code},2025-06-01,Timesheet,450,72000
            F{s},Bad rate,{company.Code},,,450,
            """;
        var people = await Import(client, "employees", Csv(employees), apply: true);
        Assert.Contains(people.Errors, e => e is { Line: 3, Field: "Rate from" });

        people = await Import(client, "employees", Csv(employees.Replace($"F{s},Bad rate,{company.Code},,,450,", $"F{s},Fine,{company.Code},,,,")), apply: true);
        Assert.True(people.Applied, string.Join("; ", people.Errors.Select(e => $"{e.Field}: {e.Message}")));
        var employee = await client.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{await IdOf(client, "/api/v1/employees", $"E{s}")}");
        Assert.Equal(450m, employee.GetProperty("costRates")[0].GetProperty("hourlyCost").GetDecimal());
    }

    [Fact]
    public async Task Import_needs_manage_permission()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var viewer = await factory.CreateUserClientAsync(admin, ["masters.view"]);
        var response = await viewer.PostAsync("/api/v1/customers/import", Csv("Code,Legal name\nX,Y\n"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
