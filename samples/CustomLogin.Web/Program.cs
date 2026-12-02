using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Caching.Memory;
using Vetta.Connector;
using Vetta.Connector.AspNetCore;
using Vetta.Connector.SqlServer;

var builder = WebApplication.CreateBuilder(args);
// This reference app stores company capabilities in process. Do not deploy it as a customer service.
if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
    throw new InvalidOperationException("The reference app requires Development. Replace its in-memory session store before production use.");
builder.Services.AddMemoryCache();
builder.Services.AddVettaConnector(options =>
{
    options.BaseUrl = new Uri(builder.Configuration["Vetta:BaseUrl"] ?? "https://localhost:7143/");
    options.ApplicationId = builder.Configuration["Vetta:ApplicationId"] ?? "";
    options.ApiKey = builder.Configuration["Vetta:ApiKey"] ?? "";
});
builder.Services.AddAuthentication("Demo").AddCookie("Demo", options =>
{
    options.Cookie.Name = "__Host-VettaDemo";
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(20);
    options.SlidingExpiration = false;
    options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();
builder.Services.AddVettaAuthenticationFlow<DemoCompletion>();
builder.Services.AddVettaCustomerPasskeys();
if (builder.Configuration["Vetta:DeviceLinkCallbackUrl"] is { Length: > 0 } callback)
    builder.Services.AddVettaDeviceLinks(new() { CallbackUrl = new Uri(callback), ReturnPath = "/device-link.html" });
if (builder.Configuration.GetConnectionString("VettaAttempts") is { Length: > 0 } database)
    builder.Services.AddVettaSqlServerAttemptStore(database);
var app = builder.Build();
app.UseHttpsRedirection();
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.MapVettaAuthentication();
app.MapGet("/demo/session", (HttpContext http, IAntiforgery csrf, IMemoryCache cache) =>
{
    var session = DemoSession.Find(http, cache);
    return Results.Ok(new { token = csrf.GetAndStoreTokens(http).RequestToken, signedIn = session is not null,
        name = session?.Name, companyAvailable = session?.CompanyToken is not null,
        companyError = session?.CompanyError, selectedCompany = session?.SelectedCompany, expiresUtc = session?.Expires });
});
var demo = app.MapGroup("/demo").RequireAuthorization();
demo.AddEndpointFilter(async (context, next) =>
{
    var http = context.HttpContext;
    if (!http.Request.IsHttps) return Results.BadRequest();
    try { await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http); }
    catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "invalid_csrf" }); }
    if (DemoSession.Find(http, http.RequestServices.GetRequiredService<IMemoryCache>()) is null)
        return Results.Json(new { error = "session_expired" }, statusCode: 401);
    try { return await next(context); }
    catch (ArgumentException) { return Results.BadRequest(new { error = "invalid_input" }); }
});
demo.MapPost("/logout", async (HttpContext http, IMemoryCache cache) =>
{
    cache.Remove(http.User.FindFirstValue("demo_session")!);
    await http.SignOutAsync("Demo");
    return Results.Ok(new { signedOut = true });
});
demo.MapPost("/company", async (CompanyRequest input, HttpContext http, IMemoryCache cache, IVettaCompanyClient companies, CancellationToken ct) =>
{
    var session = DemoSession.Find(http, cache)!;
    var sessionKey = http.User.FindFirstValue("demo_session")!;
    if (input.Action == "person")
    {
        cache.Set(sessionKey, session with { SelectedCompany = null }, session.Expires);
        return Results.Ok(new { value = true });
    }
    if (session.CompanyToken is not { } token) return Results.BadRequest(new { error = "fresh_audkenni_required" });
    // Every operation goes back to Vetta, including choosing a previously listed company.
    // No client-supplied roles or cached company choice grant application authorisation.
    if (input.Action == "choose")
    {
        var selected = await companies.ChooseAsync(token, input.Company!, ct);
        cache.Set(sessionKey, session with { SelectedCompany = selected.Succeeded ? selected.Value : null }, session.Expires);
        return Reply(selected);
    }
    return input.Action switch
    {
        "choices" => Reply(await companies.GetChoicesAsync(token, ct)),
        "answer" => Reply(await companies.AnswerInvitationAsync(token, input.AccessId, input.Accept, ct)),
        "access" => Reply(await companies.GetAccessAsync(token, input.Company!, ct)),
        "invite" => Reply(await companies.InviteAsync(token, input.Company!, input.Kennitala!, input.Role!, input.ExpiresUtc, input.Email, ct)),
        "change" => Reply(await companies.ChangeAccessAsync(token, input.Company!, input.AccessId, input.Revision, input.Role!, input.ExpiresUtc, ct)),
        "remove" => Reply(await companies.RemoveAccessAsync(token, input.AccessId, input.Revision, ct)),
        _ => Results.BadRequest(new { error = "invalid_action" })
    };
});
app.Run();

static IResult Reply<T>(VettaCompanyResult<T> result) => result.Succeeded
    ? Results.Ok(new { value = result.Value })
    : Results.Json(new { error = result.Error ?? "unavailable" }, statusCode: result.Error == "session_expired" ? 401 : 400);

public sealed record CompanyRequest(string Action, string? Company = null, string? Kennitala = null, string? Role = null,
    DateTime? ExpiresUtc = null, string? Email = null, Guid AccessId = default, Guid Revision = default, bool Accept = false);

public sealed record DemoSession(string Name, string? CompanyToken, string? CompanyError, DateTimeOffset Expires, VettaChosenCompany? SelectedCompany = null)
{
    public static DemoSession? Find(HttpContext http, IMemoryCache cache) =>
        http.User.FindFirstValue("demo_session") is { } key && cache.TryGetValue<DemoSession>(key, out var session) &&
        session!.Expires > DateTimeOffset.UtcNow ? session : null;
}

public sealed class DemoCompletion(IVettaAttemptStore attempts, IVettaCompanyClient companies, IMemoryCache cache,
    IConfiguration configuration) : IVettaLoginCompletion
{
    public async Task<string> CompleteAsync(HttpContext context, VerifiedIdentity identity, string completionId, CancellationToken ct)
    {
        // The completion handle is local, not the upstream authentication identifier. Resolve it
        // only through the browser-bound store while the connector owns the Completing phase.
        var attempt = context.Request.Cookies["__Host-VettaBrowser"] is { } browser ? attempts.Read(completionId, browser) : null;
        if (attempt is not { Phase: AttemptPhase.Completing }) throw new InvalidOperationException("Missing bound completion.");
        string? companyToken = null, companyError = null;
        if (configuration.GetValue<bool>("Vetta:CompanySignIn"))
        {
            if (attempt.Attempt.Kind == "audkenni")
            {
                var opened = await companies.OpenSessionAsync(attempt.Attempt.UpstreamId, ct);
                companyToken = opened.Value?.Token;
                companyError = opened.Error;
            }
            else companyError = "fresh_audkenni_required";
        }
        if (context.User.FindFirstValue("demo_session") is { } previous) cache.Remove(previous);
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var expires = DateTimeOffset.UtcNow.AddMinutes(20);
        cache.Set(id, new DemoSession(identity.Name, companyToken, companyError, expires), expires);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, identity.Ssn), new Claim("demo_session", id)
        ], "Demo"));
        await context.SignInAsync("Demo", principal, new AuthenticationProperties { IsPersistent = false, ExpiresUtc = expires });
        return "/";
    }
}
public partial class Program { }
