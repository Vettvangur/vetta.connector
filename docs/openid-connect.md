# Optional hosted OpenID Connect login

The direct connector start/status API continues to work unchanged. Hosted OIDC is
an alternative integration using standard ASP.NET Core middleware and Vetta's
hosted login page. Calling `AddVettaOpenIdConnect` is optional and does not modify
existing direct endpoints. It requires an OIDC client registered by the Vetta
operator with exact callback URLs; a direct API key is not an OIDC registration.

```csharp
using Vetta.Connector;
using Vetta.Connector.AspNetCore;

builder.Services.AddAuthentication()
    .AddCookie("external", options => options.ExpireTimeSpan = TimeSpan.FromMinutes(5))
    .AddVettaOpenIdConnect("vetta", options =>
    {
        options.Authority = "https://your-vetta-api.example/";
        options.ClientId = "sample-client";
        options.SignInScheme = "external";
        options.CallbackPath = "/signin-vetta";
        options.Scopes.Add(VettaIdentityScopes.NationalId);
    });
```

The URL and client above are placeholders. The registered callback is the site's
HTTPS origin plus `/signin-vetta`. Use your host's existing external cookie scheme
when one exists. Install `Vetta.Connector.AspNetCore` and enable the host's normal
authentication/authorization middleware. Start with an explicit `Challenge` using
scheme `vetta` and a fixed local completion URL in `AuthenticationProperties.RedirectUri`.
The middleware owns `/signin-vetta`; use a different path for account completion.

At the completion endpoint, authenticate the external cookie, enforce your account
policy, issue your normal application cookie and clear the temporary external
cookie. Read `VettaIdentityClaims.NationalId` only from the validated authenticated
principal. Never take the account-matching identifier from query strings, submitted
form data, or a JWT decoded without signature/issuer/audience/lifetime validation.
Reject missing identity and blocked accounts. Do not silently create or merge
accounts by name; choose an explicit account-linking/provisioning policy.

| Requested scope | Data |
| --- | --- |
| `openid` | Required; opaque `sub` |
| `profile` | Verified `name` |
| `national_id` | Verified Icelandic kennitala in the ID token |

From version 0.6.0 the helper requests the verified name and kennitala by default
(`openid profile national_id`), and new Vetta sign-in clients allow both. To receive
only the name, remove `VettaIdentityScopes.NationalId` from `options.Scopes` (and,
if you like, untick Kennitala for the sign-in client in the Vetta portal). A scope
must be both requested and allowed for the client: requesting `national_id` while
it is switched off for the client refuses the sign-in. Version 0.5.x requests
`openid profile`; add `VettaIdentityScopes.NationalId` there to receive the kennitala.
A direct connector API key does not grant this permission. The helper fails login
if a requested national ID is missing, duplicated or malformed. It does not log
or persist the token. The host controls its cookie and account data retention.

Authorization code + S256 PKCE, HTTPS metadata, standard token validation and raw
claim names are used. The helper does not save tokens or call UserInfo. There is
no refresh-token/offline-access support, email or phone scope. For advanced event
handling, use the standard ASP.NET Core named OIDC options; preserve identity
validation when replacing token-validation events. The existing `VerifiedIdentity.Ssn`
on the direct API retains its existing contract.

## Company sign-in (fyrirtækjaumboð)

When your organisation has the company sign-in add-on and your application has company sign-in switched on, every sign-in gets the `company` scope automatically: you do not need to add it (adding `VettaCompanyClaims.Scope` does no harm). Someone with a company chooses on Vetta's login page whether to sign in as themselves or as a company. The person's own claims are unchanged; a chosen company adds `company_id` (kennitala), `company_name` and `company_role` (`procuration_holder`, `manager` or `member`). Read them with `VettaCompanyClaims.From(User)`, which is null when the person signed in as themselves. For your own sign-in page, see [companies](companies.md).


## Standard logout

Discovery advertises `/connect/logout` as `end_session_endpoint`. Use a standard
OIDC client library to initiate logout (GET or form POST), with `client_id` or a
valid `id_token_hint`, an exactly registered `post_logout_redirect_uri`, and
optional `state`. Vetta asks for confirmation before revoking its browser SSO
session. The confirmed request requires antiforgery; the original state returns
to the registered URI. Clear the application's own session as well. This does
not implement back-channel logout or revoke already issued access tokens.

Existing `/hosted/logout` integrations continue to work. Deploy the server's
`EndSessionPermission` migration before enabling the new endpoint: it adds the
end-session permission to existing authorization clients. Newly registered
clients receive the permission automatically. No client secrets are required
for this browser endpoint.
