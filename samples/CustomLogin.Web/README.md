# Customer-domain reference application

A development reference for app/SIM login, customer-domain passkeys, and company access. All UI and browser requests stay on this website; its backend calls Vetta. Company capability tokens and API keys never go to browser JavaScript.

## Run

Use .NET 10 and a reachable Vetta environment. Configure `Vetta:BaseUrl`, `Vetta:ApplicationId`, and `Vetta:ApiKey` through user secrets or environment variables, never in a checked-in file. The environment-variable names are `Vetta__BaseUrl`, `Vetta__ApplicationId`, and `Vetta__ApiKey`.

```sh
dotnet run --project samples/CustomLogin.Web --launch-profile https
```

Use the HTTPS address printed at startup. For passkeys, verify that exact domain in Vetta and enable **Own domain** (or **Vetta + own domain**). A verified HTTPS hostname on port 443 is required by the server policy; configure local DNS/reverse proxy and a trusted certificate accordingly. The default localhost development port is sufficient for app/SIM testing, but is not a production-style passkey origin.

For company access, enable the organisation add-on and application setting, then set `Vetta__CompanySignIn=true`. This is optional: plain authentication and passkeys can be demonstrated without it.

Optional QR/app-link configuration: `Vetta__DeviceLinkCallbackUrl`, with that exact publicly reachable HTTPS callback registered at Vetta. The QR page returns to the reference app after completion.

## Walkthrough

1. Sign in with Auðkenni. On completion, stay on the page to add/list/remove customer-domain passkeys. These operations need the fresh login proof, which expires after two minutes from the start; a reload discards the browser's proof. Verify again when prompted.
2. Sign out, then use **Use a passkey**. Passkey login does not create a fresh Auðkenni proof: verify with Auðkenni again to manage keys or open company access.
3. With company access enabled, accept/decline invitations, choose a company, or continue as yourself. **View access** shows the current people. Managers can invite, change roles/expiry and remove access. Each action is revalidated by Vetta; stale revisions and revoked access are refused.
4. Cancel a pending login or use **Check again** after an interrupted request. No automatic duplicate provider requests are sent.

The selected company is saved in the sample’s server-side session as a demonstration of the verified result, not an authorisation grant for a protected business operation. A real application must create its own company context and enforce/recheck its business permissions.

## Security and production boundary

This sample refuses to run outside Development/Testing. It uses expiring in-process capability sessions and rotates the local capability reference on each login; restarting loses them. Cookies are secure/HttpOnly, mutations use antiforgery, and responses use no-store. The connector independently binds authentication and passkey operations to the browser and validates origin/proof at Vetta.

Before adapting it for production, replace the session cache with shared server-side storage, register the SQL attempt store, persist protected keys across replicas, add application account/access policy and abuse controls, and configure a trusted HTTPS ingress. The existing `VettaAttempts` connection-string option enables the SQL attempt store only; it does not replace this sample's capability cache.

No live-provider or real-device tests are implied by the automated sample tests.

## Automated checks

From the connector repository, run `dotnet test tests/Vetta.Connector.Tests`.
The reference endpoint test covers browser/CSRF binding, server-only company
capabilities, revoked access and local logout. Existing connector/server tests
cover passkey origin validation, expiry and cancellation.

For the UI regression, run `npm ci`, `npx playwright install chromium --only-shell`,
and `npm test` in `tests/reference-browser`. It loads the actual HTML/JavaScript
in Chromium with mocked API and device responses; it does not contact Auðkenni.
The GitHub build runs this test too.
