using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Vetta.Connector.AspNetCore;

namespace Vetta.Connector.Tests;

public sealed class ReferenceAppTests
{
    [Fact]
    public async Task Reference_flow_keeps_company_token_server_side_and_rechecks_revoked_access()
    {
        var companies = new Companies();
        await using var factory = Factory(companies);
        using var browser = factory.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var stranger = factory.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsJsonAsync("/demo/company", new { action = "choices" })).StatusCode);
        var token = (await browser.GetFromJsonAsync<JsonElement>("/auth/vetta/session")).GetProperty("token").GetString();
        browser.DefaultRequestHeaders.Add("X-Vetta-CSRF", token);
        var start = await browser.PostAsJsonAsync("/auth/vetta/start", new StartRequest(AuthenticationMethod.App, "1234567890"));
        var handle = (await start.Content.ReadFromJsonAsync<LoginReply>())!.Handle;
        var done = await browser.PostAsJsonAsync("/auth/vetta/status", new { handle });
        Assert.Equal("Completed", (await done.Content.ReadFromJsonAsync<LoginReply>())!.State);
        Assert.Equal(Companies.Upstream, companies.OpenedWith);
        var session = await browser.GetStringAsync("/demo/session");
        Assert.DoesNotContain(Companies.Secret, session);
        var state = JsonDocument.Parse(session).RootElement;
        Assert.True(state.GetProperty("companyAvailable").GetBoolean());
        browser.DefaultRequestHeaders.Remove("X-Vetta-CSRF");
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsJsonAsync("/demo/company", new { action = "choices" })).StatusCode);
        browser.DefaultRequestHeaders.Add("X-Vetta-CSRF", state.GetProperty("token").GetString());
        var choose = await browser.PostAsJsonAsync("/demo/company", new { action = "choose", company = "5501692829" });
        Assert.Equal(HttpStatusCode.OK, choose.StatusCode);
        Assert.DoesNotContain(Companies.Secret, await choose.Content.ReadAsStringAsync());
        companies.Revoked = true;
        var revoked = await browser.PostAsJsonAsync("/demo/company", new { action = "choose", company = "5501692829" });
        Assert.Equal(HttpStatusCode.BadRequest, revoked.StatusCode);
        Assert.Contains("company_forbidden", await revoked.Content.ReadAsStringAsync());
        Assert.Equal(2, companies.Choices);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/demo/logout", new { })).StatusCode);
        Assert.False((await browser.GetFromJsonAsync<JsonElement>("/demo/session")).GetProperty("signedIn").GetBoolean());
    }

    private static WebApplicationFactory<global::Program> Factory(Companies companies) => new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Vetta:BaseUrl", "https://vetta.example/"); builder.UseSetting("Vetta:ApplicationId", "sample");
        builder.UseSetting("Vetta:ApiKey", "sample-key"); builder.UseSetting("Vetta:CompanySignIn", "true");
        builder.ConfigureServices(services => { services.AddSingleton<IVettaClient>(new Client()); services.AddSingleton<IVettaCompanyClient>(companies); });
    });
    private sealed class Client : IVettaClient
    {
        public Task<AuthenticationResult> StartAsync(StartRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new AuthenticationResult(AuthenticationState.Started, Companies.Upstream, "1234"));
        public Task<AuthenticationResult> GetStatusAsync(Guid identifier, CancellationToken cancellationToken = default) => WaitForStatusAsync(identifier, cancellationToken);
        public Task<AuthenticationResult> WaitForStatusAsync(Guid identifier, CancellationToken cancellationToken = default) => Task.FromResult(new AuthenticationResult(AuthenticationState.Succeeded, identifier, Identity: new("Sample Person", "1234567890")));
        public Task<AuthenticationResult> AuthenticateSimpleAsync(AuthenticationMethod method, string identifier, string? message = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
    private sealed class Companies : IVettaCompanyClient
    {
        public const string Secret = "server-only-company-capability";
        public static readonly Guid Upstream = Guid.NewGuid();
        public Guid OpenedWith; public bool Revoked; public int Choices;
        private static VettaCompanyChoices List => new([new("5501692829", "Sample Company", "manager", true, null)], [], false);
        public Task<VettaCompanyResult<VettaCompanySession>> OpenSessionAsync(Guid id, CancellationToken ct = default) { OpenedWith = id; return Task.FromResult(new VettaCompanyResult<VettaCompanySession>(new(Secret, DateTime.UtcNow.AddHours(1), "Sample Person", List))); }
        public Task<VettaCompanyResult<VettaCompanyChoices>> GetChoicesAsync(string session, CancellationToken ct = default) { Assert.Equal(Secret, session); return Task.FromResult(new VettaCompanyResult<VettaCompanyChoices>(List)); }
        public Task<VettaCompanyResult<VettaChosenCompany>> ChooseAsync(string session, string companyNationalId, CancellationToken ct = default) { Assert.Equal(Secret, session); Choices++; return Task.FromResult(Revoked ? new VettaCompanyResult<VettaChosenCompany>(null, "company_forbidden") : new(new(companyNationalId, "Sample Company", "manager"))); }
        public Task<VettaCompanyResult<VettaCompanyChoices>> AnswerInvitationAsync(string session, Guid invitationId, bool accept, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<VettaCompanyResult<VettaCompanyAccess>> GetAccessAsync(string session, string companyNationalId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<VettaCompanyResult<VettaCompanyAccess>> InviteAsync(string session, string companyNationalId, string inviteeNationalId, string role, DateTime? expiresUtc = null, string? email = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<VettaCompanyResult<VettaCompanyAccess>> ChangeAccessAsync(string session, string companyNationalId, Guid accessId, Guid revision, string role, DateTime? expiresUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<VettaCompanyResult<bool>> RemoveAccessAsync(string session, Guid accessId, Guid revision, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
