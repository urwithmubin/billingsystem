using System.Net;
using System.Net.Http.Json;
using Platform.Modules.Auth.Endpoints;
using Platform.Modules.Core.Endpoints;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.Modules.Workflow.Domain;
using Platform.Modules.Workflow.Endpoints;
using Platform.Modules.Workflow.Services;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

public sealed class ApprovalRoutingTests
{
    private static ApprovalLevel Rule(int level, string name, decimal min = 0, string? department = null, Guid? project = null) =>
        new() { Level = level, Name = name, MinAmount = min, Department = department, ProjectId = project };

    [Fact]
    public void Most_specific_rule_wins_per_level_and_unmatched_departments_still_need_approval()
    {
        var project = Guid.NewGuid();
        var rules = new[]
        {
            Rule(1, "Manager"), Rule(1, "IT head", department: "IT"), Rule(1, "Project lead", project: project),
            Rule(2, "Director", min: 100_000), Rule(2, "CTO", min: 50_000, department: "it"),
        };

        Assert.Equal("Manager", ApprovalEngine.Route(rules, new("X", "s", 10, null, "Sales"), 0)!.Name);
        Assert.Equal("IT head", ApprovalEngine.Route(rules, new("X", "s", 10, null, " It "), 0)!.Name);
        Assert.Equal("Project lead", ApprovalEngine.Route(rules, new("X", "s", 10, null, "IT", project), 0)!.Name);
        Assert.Null(ApprovalEngine.Route(rules, new("X", "s", 60_000, null, "Sales"), 1));
        Assert.Equal("CTO", ApprovalEngine.Route(rules, new("X", "s", 60_000, null, "IT"), 1)!.Name);

        // Only department-specific rules: other departments fall back to one default level instead of skipping approval.
        var itOnly = new[] { Rule(1, "IT head", department: "IT") };
        Assert.Equal("Approval", ApprovalEngine.Route(itOnly, new("X", "s", 10, null, "Finance"), 0)!.Name);
        Assert.Null(ApprovalEngine.Route(itOnly, new("X", "s", 10, null, "Finance"), 1));
    }
}

[Collection(ApiCollection.Name)]
public sealed class GapsTests(PlatformFactory factory)
{
    private static readonly DateOnly Day = new(2026, 11, 20);

    [Fact]
    public async Task Invoices_route_by_project_department_and_approvers_get_emails()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"G{s}");
        var project = await Read<ProjectDto>(await admin.PostAsJsonAsync("/api/v1/projects", new ProjectRequest(
            $"P{s}", "Tower fit-out", company.Id, null, null, null, "Telecom", new DateOnly(2026, 4, 1), null, null, ProjectStatus.Active, null, null)));
        var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"G{s}", "Routing Buyer Ltd", null, null, null, null,
            new AddressModel(null, null, "Mumbai", "Maharashtra", null, "IN"), null, null, null, null, 15, null, null, null, null, null)));
        var (material, _, _) = await CreateMaterialAsync(admin, s);
        var gst18 = await IdOf(admin, "/api/v1/tax-categories", "GST18");

        var (clerk, _) = await factory.CreateUserWithRoleAsync(admin, [Permissions.Sales.View, Permissions.Sales.InvoicesManage]);
        var (manager, managerRole) = await factory.CreateUserWithRoleAsync(admin, [Permissions.Sales.View, Permissions.Sales.InvoicesApprove]);
        var (telecom, telecomRole) = await factory.CreateUserWithRoleAsync(admin, [Permissions.Sales.View, Permissions.Sales.InvoicesApprove]);
        var clerkEmail = (await clerk.GetFromJsonAsync<UserDto>("/api/v1/auth/me"))!.Email;
        var telecomEmail = (await telecom.GetFromJsonAsync<UserDto>("/api/v1/auth/me"))!.Email;

        var levels = new List<ApprovalLevelModel> { new(1, "Sales manager", 0, managerRole, null), new(1, "Telecom head", 0, telecomRole, null, "telecom") };
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync("/api/v1/approval-levels/Invoice", levels)).StatusCode);
        try
        {
            var saved = await admin.GetFromJsonAsync<List<ApprovalLevelModel>>("/api/v1/approval-levels/Invoice");
            Assert.Equal(2, saved!.Count);
            Assert.Contains("levels", await Problem(await admin.PutAsJsonAsync("/api/v1/approval-levels/Invoice",
                new List<ApprovalLevelModel> { new(1, "A", 0, null, null, "IT"), new(1, "B", 0, null, null, "it") }), HttpStatusCode.BadRequest));

            InvoiceRequest Request(Guid? projectId) => new(Day, null, company.Id, null, customer.Id, null, projectId, null, null, null, null,
                [new InvoiceLineRequest(InvoiceItemKind.Material, material.Id, null, null, null, null, 1, 1000, 0, gst18)], null);
            async Task<InvoiceDto> Act(HttpClient c, Guid id, string action) =>
                await Read<InvoiceDto>(await c.PostAsJsonAsync($"/api/v1/invoices/{id}/{action}", new ActionRequest(null, null)));

            // Telecom project: the telecom head approves, the general manager cannot.
            var telecomInvoice = await Read<InvoiceDto>(await clerk.PostAsJsonAsync("/api/v1/invoices", Request(project.Id)));
            var submitted = await Act(clerk, telecomInvoice.Id, "submit");
            Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync($"/api/v1/invoices/{telecomInvoice.Id}/approve", new ActionRequest(null, null))).StatusCode);
            Assert.Equal(InvoiceStatus.Approved, (await Act(telecom, telecomInvoice.Id, "approve")).Status);

            // No project: the general rule applies.
            var plain = await Read<InvoiceDto>(await clerk.PostAsJsonAsync("/api/v1/invoices", Request(null)));
            await Act(clerk, plain.Id, "submit");
            Assert.Equal(HttpStatusCode.Forbidden, (await telecom.PostAsJsonAsync($"/api/v1/invoices/{plain.Id}/approve", new ActionRequest(null, null))).StatusCode);
            Assert.Equal(InvoiceStatus.Approved, (await Act(manager, plain.Id, "approve")).Status);

            // E-mails: the telecom head was asked to approve, and the clerk heard it was approved.
            var mail = await admin.GetFromJsonAsync<PagedResult<EmailMessageDto>>($"/api/v1/email-outbox?search={Uri.EscapeDataString(submitted.InvoiceNo!)}&pageSize=50");
            Assert.Contains(mail!.Items, m => m.To == telecomEmail && m.Category == "approval.pending" && m.Body!.Contains($"/sales/invoices/{telecomInvoice.Id}"));
            Assert.Contains(mail.Items, m => m.To == clerkEmail && m.Category == "approval.approved");
            Assert.DoesNotContain(mail.Items, m => m.To == clerkEmail && m.Category == "approval.pending");

            // Another tenant never sees this tenant's e-mail log.
            await factory.CreateTenantAsync($"M{s}", $"admin{s}@m.local");
            var other = await factory.CreateSignedInClientAsync($"M{s}", $"admin{s}@m.local");
            var otherMail = await other.GetFromJsonAsync<PagedResult<EmailMessageDto>>($"/api/v1/email-outbox?search={Uri.EscapeDataString(submitted.InvoiceNo!)}");
            Assert.Empty(otherMail!.Items);
        }
        finally
        {
            await admin.PutAsJsonAsync("/api/v1/approval-levels/Invoice", new List<ApprovalLevelModel>());
        }
    }

    [Fact]
    public async Task Platform_admin_onboards_suspends_and_reactivates_tenants()
    {
        var root = await factory.CreateSignedInClientAsync("PLATFORM", "root@platform.local");
        var demoAdmin = await factory.CreateSignedInClientAsync();
        Assert.True((await root.GetFromJsonAsync<UserDto>("/api/v1/auth/me"))!.IsPlatformAdmin);
        Assert.Equal(HttpStatusCode.Forbidden, (await demoAdmin.GetAsync("/api/v1/platform/tenants")).StatusCode);

        var code = $"N{Unique()}";
        Assert.Contains("adminPassword", await Problem(await root.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest(code, "New Co", "owner@new.local", "Owner", "short")), HttpStatusCode.BadRequest));
        Assert.Contains("code", await Problem(await root.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest("DEMO", "Dup", "owner@new.local", "Owner", "LongEnough@123")), HttpStatusCode.BadRequest));

        var created = await Read<TenantDto>(await root.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest(code.ToLowerInvariant(), "New Co Pvt Ltd", "owner@new.local", "Owner", "LongEnough@123")));
        Assert.Equal(code, created.Code);
        Assert.Equal(TenantStatus.Active, created.Status);
        Assert.Equal(1, created.Users);
        Assert.Equal("owner@new.local", created.AdminEmail);

        var owner = await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(code, "owner@new.local", "LongEnough@123"));
        Assert.Equal(HttpStatusCode.OK, owner.StatusCode);
        var session = await Read<AuthResponse>(owner);
        Assert.False(session.User.IsPlatformAdmin);

        var list = await root.GetFromJsonAsync<List<TenantDto>>("/api/v1/platform/tenants");
        Assert.Contains(list!, t => t.Code == "DEMO");
        Assert.DoesNotContain(list!, t => t.Code == "PLATFORM");

        await Problem(await root.PostAsJsonAsync($"/api/v1/platform/tenants/{created.Id}/suspend", new TenantStatusRequest(null)), HttpStatusCode.UnprocessableEntity);
        Assert.Equal(TenantStatus.Suspended,
            (await Read<TenantDto>(await root.PostAsJsonAsync($"/api/v1/platform/tenants/{created.Id}/suspend", new TenantStatusRequest("Unpaid")))).Status);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(code, "owner@new.local", "LongEnough@123"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(session.RefreshToken))).StatusCode);

        await Read<TenantDto>(await root.PostAsJsonAsync($"/api/v1/platform/tenants/{created.Id}/activate", new TenantStatusRequest(null)));
        Assert.Equal(HttpStatusCode.OK,
            (await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(code, "owner@new.local", "LongEnough@123"))).StatusCode);
    }

    [Fact]
    public async Task Platform_admin_resets_a_tenant_admins_password()
    {
        var root = await factory.CreateSignedInClientAsync("PLATFORM", "root@platform.local");
        var code = $"R{Unique()}";
        var email = $"owner-{code.ToLowerInvariant()}@example.com";
        var tenant = await Read<TenantDto>(await root.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest(code, "Locked Out Co", email, "Owner", PlatformFactory.AdminPassword)));
        var session = await factory.LoginAsync(code, email);
        var owner = await factory.CreateSignedInClientAsync(code, email);
        var clerkResponse = await owner.PostAsJsonAsync("/api/v1/users", new CreateUserRequest($"clerk@{code}.local", "Clerk", PlatformFactory.AdminPassword, false, true, [], []));
        var clerk = await Read<UserListItem>(clerkResponse);
        var anonymous = factory.CreateClient();
        Task<HttpResponseMessage> Login(string password) => anonymous.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(code, email, password));

        // Too many wrong passwords lock the admin out, even with the right one.
        for (var i = 0; i < 10; i++) await Login("Wrong@123456");
        Assert.NotEqual(HttpStatusCode.OK, (await Login(PlatformFactory.AdminPassword)).StatusCode);

        var url = $"/api/v1/platform/tenants/{tenant.Id}/admins";
        var admin = Assert.Single((await root.GetFromJsonAsync<List<TenantAdminDto>>(url))!);
        Assert.Equal(email, admin.Email);
        Assert.True(admin.IsLocked);

        var reset = new SetPasswordRequest("Fresh@123456");
        // Only platform admins, and only for a tenant admin of that tenant.
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync($"{url}/{admin.Id}/password", reset)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync($"{url}/{admin.Id}/password", reset)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await root.PostAsJsonAsync($"{url}/{clerk.Id}/password", reset)).StatusCode);
        var demo = (await root.GetFromJsonAsync<List<TenantDto>>("/api/v1/platform/tenants"))!.Single(t => t.Code == "DEMO");
        Assert.Equal(HttpStatusCode.NotFound, (await root.PostAsJsonAsync($"/api/v1/platform/tenants/{demo.Id}/admins/{admin.Id}/password", reset)).StatusCode);
        var rootUser = (await root.GetFromJsonAsync<UserDto>("/api/v1/auth/me"))!;
        Assert.Equal(HttpStatusCode.NotFound, (await root.GetAsync($"/api/v1/platform/tenants/{rootUser.TenantId}/admins")).StatusCode);
        Assert.Contains("newPassword", await Problem(await root.PostAsJsonAsync($"{url}/{admin.Id}/password", new SetPasswordRequest("short")), HttpStatusCode.BadRequest));

        Assert.Equal(HttpStatusCode.NoContent, (await root.PostAsJsonAsync($"{url}/{admin.Id}/password", reset)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(PlatformFactory.AdminPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(session.RefreshToken))).StatusCode);
        var again = await factory.CreateSignedInClientAsync(code, email, "Fresh@123456");

        // Recorded in the tenant's own audit trail, without the password.
        var events = (await again.GetFromJsonAsync<PagedResult<AuditEventDto>>("/api/v1/audit-events?action=PASSWORD_RESET"))!;
        Assert.Equal(admin.Id, Assert.Single(events.Items).EntityId);
        Assert.DoesNotContain("Fresh@123456", events.Items[0].Remarks);

        await Read<TenantDto>(await root.PostAsJsonAsync($"/api/v1/platform/tenants/{tenant.Id}/suspend", new TenantStatusRequest("Unpaid")));
        await Problem(await root.PostAsJsonAsync($"{url}/{admin.Id}/password", reset), HttpStatusCode.UnprocessableEntity);
    }
}
