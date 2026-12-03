using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Auth.Endpoints;
using Platform.Modules.Auth.Services;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.Modules.Workflow.Domain;
using Platform.Modules.Workflow.Endpoints;
using Platform.Modules.Workflow.Services;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

public sealed class TotpTests
{
    [Fact]
    public void Codes_match_the_rfc_6238_test_vector()
    {
        // RFC 6238 appendix B, SHA-1 secret "12345678901234567890", T = 59 s → 94287082 (last 6 digits 287082).
        var secret = Base32.Encode("12345678901234567890"u8.ToArray());
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", secret);
        Assert.Equal("287082", MfaService.Code(secret, 59 / 30));
        Assert.Equal("12345678901234567890"u8.ToArray(), Base32.Decode(secret));
    }
}

[Collection(ApiCollection.Name)]
public sealed class SecurityTests(PlatformFactory factory)
{
    private static long Step => DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;

    private async Task<(HttpClient Client, UserDto Me)> NewUserAsync(HttpClient admin, IReadOnlyList<string> permissions)
    {
        var (client, _) = await factory.CreateUserWithRoleAsync(admin, permissions);
        return (client, (await client.GetFromJsonAsync<UserDto>("/api/v1/auth/me"))!);
    }

    [Fact]
    public async Task Two_factor_sign_in_needs_a_fresh_code_or_a_recovery_code()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var (user, me) = await NewUserAsync(admin, []);
        var anonymous = factory.CreateClient();

        Assert.False((await user.GetFromJsonAsync<MfaStatusDto>("/api/v1/auth/mfa"))!.Enabled);
        var setup = await Read<MfaSetupDto>(await user.PostAsync("/api/v1/auth/mfa/setup", null));
        Assert.StartsWith("otpauth://totp/", setup.OtpAuthUri);
        Assert.Contains($"secret={setup.Secret}", setup.OtpAuthUri);
        Assert.Contains("code", await Problem(await user.PostAsJsonAsync("/api/v1/auth/mfa/enable", new MfaCodeRequest("12345")), HttpStatusCode.BadRequest));

        var step = Step;
        var codes = await Read<RecoveryCodesDto>(await user.PostAsJsonAsync("/api/v1/auth/mfa/enable", new MfaCodeRequest(MfaService.Code(setup.Secret, step))));
        Assert.Equal(10, codes.RecoveryCodes.Distinct().Count());
        Assert.Equal(new MfaStatusDto(true, 10), await user.GetFromJsonAsync<MfaStatusDto>("/api/v1/auth/mfa"));
        Assert.Equal(HttpStatusCode.Conflict, (await user.PostAsync("/api/v1/auth/mfa/setup", null)).StatusCode);

        // The secret is stored encrypted, never in the clear.
        await using (var db = factory.OpenRawConnection())
        {
            await using var cmd = new Npgsql.NpgsqlCommand($"SELECT mfa_secret FROM auth.users WHERE id = '{me.Id}'", db);
            var stored = (string)(await cmd.ExecuteScalarAsync())!;
            Assert.DoesNotContain(setup.Secret, stored);
        }

        // Password alone no longer signs in: it returns a challenge.
        async Task<MfaChallenge> Password()
        {
            var response = await anonymous.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("DEMO", me.Email, PlatformFactory.AdminPassword));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var challenge = await Read<MfaChallenge>(response);
            Assert.True(challenge.MfaRequired);
            return challenge;
        }

        var first = await Password();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/v1/auth/login/mfa",
            new MfaLoginRequest(first.MfaToken, MfaService.Code(setup.Secret, step + 10)))).StatusCode);
        // The code used to switch it on cannot be replayed.
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/v1/auth/login/mfa",
            new MfaLoginRequest(first.MfaToken, MfaService.Code(setup.Secret, step)))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/v1/auth/login/mfa",
            new MfaLoginRequest(first.MfaToken[..^2] + "xx", MfaService.Code(setup.Secret, step + 1)))).StatusCode);
        var session = await Read<AuthResponse>(await anonymous.PostAsJsonAsync("/api/v1/auth/login/mfa",
            new MfaLoginRequest(first.MfaToken, MfaService.Code(setup.Secret, step + 1))));
        Assert.Equal(me.Id, session.User.Id);

        // A recovery code works once.
        var recovery = codes.RecoveryCodes[3];
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsJsonAsync("/api/v1/auth/login/mfa", new MfaLoginRequest((await Password()).MfaToken, recovery.ToUpperInvariant()))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/v1/auth/login/mfa", new MfaLoginRequest((await Password()).MfaToken, recovery))).StatusCode);
        Assert.Equal(9, (await user.GetFromJsonAsync<MfaStatusDto>("/api/v1/auth/mfa"))!.RecoveryCodesLeft);

        // Only user admins can switch it off for someone else; then the password alone works again.
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsync($"/api/v1/users/{me.Id}/mfa/reset", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/v1/users/{me.Id}/mfa/reset", null)).StatusCode);
        Assert.NotNull((await factory.LoginAsync("DEMO", me.Email)).AccessToken);

        // Turning it off yourself needs the password.
        setup = await Read<MfaSetupDto>(await user.PostAsync("/api/v1/auth/mfa/setup", null));
        await Read<RecoveryCodesDto>(await user.PostAsJsonAsync("/api/v1/auth/mfa/enable", new MfaCodeRequest(MfaService.Code(setup.Secret, Step))));
        Assert.Contains("password", await Problem(await user.PostAsJsonAsync("/api/v1/auth/mfa/disable", new MfaDisableRequest("wrong")), HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsJsonAsync("/api/v1/auth/mfa/disable", new MfaDisableRequest(PlatformFactory.AdminPassword))).StatusCode);
        Assert.False((await user.GetFromJsonAsync<MfaStatusDto>("/api/v1/auth/mfa"))!.Enabled);
    }

    [Fact]
    public async Task Forgot_password_emails_a_single_use_link()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var (_, me) = await NewUserAsync(admin, []);
        var anonymous = factory.CreateClient();

        // Unknown accounts get the same answer, so the form reveals nothing.
        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest("DEMO", "nobody@demo.local"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest("NOPE", me.Email))).StatusCode);

        async Task<string> RequestLink()
        {
            Assert.Equal(HttpStatusCode.NoContent, (await anonymous.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest("demo", me.Email.ToUpperInvariant()))).StatusCode);
            await using var db = factory.OpenRawConnection();
            await using var cmd = new Npgsql.NpgsqlCommand(
                $"SELECT body FROM core.email_outbox WHERE \"to\" = '{me.Email}' AND category = 'auth.password_reset' ORDER BY created_at DESC LIMIT 1", db);
            var body = (string)(await cmd.ExecuteScalarAsync())!;
            return Uri.UnescapeDataString(Regex.Match(body, @"reset-password\?token=(\S+)").Groups[1].Value);
        }

        var stale = await RequestLink();
        var token = await RequestLink();
        Assert.NotEqual(stale, token);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(stale, "NewSecret@2026"))).StatusCode);
        Assert.Contains("newPassword", await Problem(await anonymous.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(token, "short")), HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(token, "NewSecret@2026"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(token, "Another@20266"))).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("DEMO", me.Email, PlatformFactory.AdminPassword))).StatusCode);
        Assert.NotNull((await factory.LoginAsync("DEMO", me.Email, "NewSecret@2026")).AccessToken);
    }

    [Fact]
    public async Task Delegates_approve_on_behalf_and_waiting_approvals_escalate()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"D{s}");
        var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"D{s}", "Delegation Buyer Ltd", null, null, null, null,
            new AddressModel(null, null, "Chennai", "Tamil Nadu", null, "IN"), null, null, null, null, 15, null, null, null, null, null)));
        var (material, _, _) = await CreateMaterialAsync(admin, s);
        var gst18 = await IdOf(admin, "/api/v1/tax-categories", "GST18");

        var (clerk, clerkMe) = await NewUserAsync(admin, [Permissions.Sales.View, Permissions.Sales.InvoicesManage]);
        var (manager, managerRole) = await factory.CreateUserWithRoleAsync(admin, [Permissions.Sales.View, Permissions.Sales.InvoicesApprove]);
        var managerMe = (await manager.GetFromJsonAsync<UserDto>("/api/v1/auth/me"))!;
        var (deputy, deputyMe) = await NewUserAsync(admin, [Permissions.Sales.View, Permissions.Sales.InvoicesManage]);
        var (director, directorMe) = await NewUserAsync(admin, [Permissions.Sales.View, Permissions.Sales.InvoicesManage]);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync("/api/v1/approval-levels/Invoice", new List<ApprovalLevelModel>
        {
            new(1, "Sales manager", 0, managerRole, null, EscalateAfterHours: 24, EscalateToUserId: directorMe.Id),
        })).StatusCode);
        Assert.Contains("escalateAfterHours", await Problem(await admin.PutAsJsonAsync("/api/v1/approval-levels/Invoice",
            new List<ApprovalLevelModel> { new(1, "X", 0, null, null, EscalateToUserId: directorMe.Id) }), HttpStatusCode.BadRequest));
        try
        {
            async Task<InvoiceDto> Submitted()
            {
                var inv = await Read<InvoiceDto>(await clerk.PostAsJsonAsync("/api/v1/invoices", new InvoiceRequest(new DateOnly(2026, 11, 25), null, company.Id, null, customer.Id,
                    null, null, null, null, null, null, [new InvoiceLineRequest(InvoiceItemKind.Material, material.Id, null, null, null, null, 1, 1000, 0, gst18)], null)));
                return await Read<InvoiceDto>(await clerk.PostAsJsonAsync($"/api/v1/invoices/{inv.Id}/submit", new ActionRequest(null, null)));
            }

            Task<HttpResponseMessage> Approve(HttpClient c, Guid id) => c.PostAsJsonAsync($"/api/v1/invoices/{id}/approve", new ActionRequest(null, null));

            // Delegation: the deputy covers the manager's approvals.
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var invoice = await Submitted();
            Assert.Equal(HttpStatusCode.Forbidden, (await Approve(deputy, invoice.Id)).StatusCode);
            Assert.Contains("toUserId", await Problem(await manager.PostAsJsonAsync("/api/v1/approval-delegations",
                new DelegationRequest(null, managerMe.Id, today, today.AddDays(3), null)), HttpStatusCode.BadRequest));
            Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsJsonAsync("/api/v1/approval-delegations",
                new DelegationRequest(managerMe.Id, deputyMe.Id, today, today.AddDays(3), null))).StatusCode);
            var delegation = await Read<DelegationDto>(await manager.PostAsJsonAsync("/api/v1/approval-delegations",
                new DelegationRequest(null, deputyMe.Id, today, today.AddDays(3), "On leave")));
            Assert.Equal("Active", delegation.State);
            Assert.Contains("startsOn", await Problem(await manager.PostAsJsonAsync("/api/v1/approval-delegations",
                new DelegationRequest(null, directorMe.Id, today.AddDays(1), today.AddDays(5), null)), HttpStatusCode.BadRequest));
            Assert.Contains((await deputy.GetFromJsonAsync<List<DelegationDto>>("/api/v1/approval-delegations"))!, d => d.Id == delegation.Id);

            Assert.Contains((await deputy.GetFromJsonAsync<List<ApprovalTaskDto>>("/api/v1/approvals/inbox"))!, t => t.DocumentId == invoice.Id);
            Assert.Equal(HttpStatusCode.OK, (await Approve(deputy, invoice.Id)).StatusCode);
            var history = (await admin.GetFromJsonAsync<List<ApprovalHistoryDto>>($"/api/v1/approvals/history/Invoice/{invoice.Id}"))!;
            Assert.Contains(history, h => h.Action == ApprovalStepAction.Approved && h.UserId == deputyMe.Id && h.OnBehalfOfName == managerMe.DisplayName);

            // The delegate cannot use it to approve their own document.
            var own = await Read<InvoiceDto>(await deputy.PostAsJsonAsync("/api/v1/invoices", new InvoiceRequest(new DateOnly(2026, 11, 25), null, company.Id, null, customer.Id,
                null, null, null, null, null, null, [new InvoiceLineRequest(InvoiceItemKind.Material, material.Id, null, null, null, null, 1, 500, 0, gst18)], null)));
            await deputy.PostAsJsonAsync($"/api/v1/invoices/{own.Id}/submit", new ActionRequest(null, null));
            Assert.Equal(HttpStatusCode.Forbidden, (await Approve(deputy, own.Id)).StatusCode);

            // Cancelled: the cover ends.
            await Read<DelegationDto>(await manager.PostAsync($"/api/v1/approval-delegations/{delegation.Id}/cancel", null));
            var second = await Submitted();
            Assert.Equal(HttpStatusCode.Forbidden, (await Approve(deputy, second.Id)).StatusCode);

            // Escalation: not due yet, so the director cannot act; once overdue the director can and is e-mailed.
            var escalator = factory.Services.GetRequiredService<ApprovalEscalationService>();
            await escalator.RunOnceAsync(CancellationToken.None);
            Assert.Equal(HttpStatusCode.Forbidden, (await Approve(director, second.Id)).StatusCode);
            await using (var db = factory.OpenRawConnection())
            {
                await using var cmd = new Npgsql.NpgsqlCommand(
                    $"SELECT set_config('app.tenant_id', '{clerkMe.TenantId}', false); UPDATE workflow.approval_tasks SET escalate_at = now() - interval '1 minute' WHERE document_id = '{second.Id}' AND status = 1", db);
                Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
            }

            Assert.True(await escalator.RunOnceAsync(CancellationToken.None) >= 1);
            Assert.Equal(0, await escalator.RunOnceAsync(CancellationToken.None));
            Assert.Contains((await director.GetFromJsonAsync<List<ApprovalTaskDto>>("/api/v1/approvals/inbox"))!, t => t.DocumentId == second.Id && t.EscalatedAt != null);
            Assert.Equal(InvoiceStatus.Approved, (await Read<InvoiceDto>(await Approve(director, second.Id))).Status);
            history = (await admin.GetFromJsonAsync<List<ApprovalHistoryDto>>($"/api/v1/approvals/history/Invoice/{second.Id}"))!;
            Assert.Contains(history, h => h.Action == ApprovalStepAction.Escalated && h.UserName == "System" && h.Remarks!.Contains(directorMe.DisplayName));

            await using (var db = factory.OpenRawConnection())
            {
                await using var cmd = new Npgsql.NpgsqlCommand(
                    $"SELECT count(*) FROM core.email_outbox WHERE \"to\" = '{directorMe.Email}' AND category = 'approval.escalated'", db);
                Assert.Equal(1L, (long)(await cmd.ExecuteScalarAsync())!);
                await using var delegated = new Npgsql.NpgsqlCommand(
                    $"SELECT count(*) FROM core.email_outbox WHERE \"to\" = '{deputyMe.Email}' AND category = 'approval.delegated'", db);
                Assert.Equal(1L, (long)(await delegated.ExecuteScalarAsync())!);
            }

        }
        finally
        {
            await admin.PutAsJsonAsync("/api/v1/approval-levels/Invoice", new List<ApprovalLevelModel>());
        }
    }
}
