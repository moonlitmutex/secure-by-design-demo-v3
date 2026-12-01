# Design

## Context

Current state (see `src/SupportTickets/Program.cs`): a single-file minimal API with no authentication, an EF entity bound directly from the request, `UseDeveloperExceptionPage`, a hard-coded SQLite connection string, and a `SupportNotifier` reading `Notifications:ApiKey` that is committed in `appsettings.json`. The proposal lists the gaps and the six security answers; the spec lists the resulting requirements.

Constraints: .NET 10 minimal API, EF Core SQLite, xunit + `WebApplicationFactory`; no new packages; `X-User-Id` stays the demo identity; `EndpointAuthorizationTests` must not change and checks that every endpoint has authorization metadata or a fallback policy exists.

## Goals / Non-Goals

**Goals:**
- Deny by default, owner-only access, server-owned fields, bounded input, generic errors, no secrets in source, non-root container, each with a test.

**Non-Goals:**
- Real authentication, roles, update/delete endpoints, rate limiting, restructuring the project into multiple files beyond what the change needs.

## Decisions

1. **Demo authentication handler + fallback policy.** Add an `AuthenticationHandler<AuthenticationSchemeOptions>` that reads `X-User-Id`, validates it (single value, 1-64 characters of `[A-Za-z0-9._-]`) and builds a `ClaimsPrincipal` with `NameIdentifier`. Set `AuthorizationOptions.FallbackPolicy` to require an authenticated user, so endpoints are protected even if someone forgets metadata; call `UseAuthentication()`/`UseAuthorization()`. No endpoint uses `AllowAnonymous`, so `AllowedAnonymous` in `EndpointAuthorizationTests` stays empty. Alternative: check the header inside each endpoint; rejected because a forgotten check fails open. The handler is clearly commented as demo-only. Endpoints read the owner from `HttpContext.User`, never from the body or query.

2. **Ownership in the query, not after it.** `GET /tickets/{id}` runs `Where(t => t.Id == id && t.OwnerId == caller)` and returns 404 when empty, so not-owned and not-found are the same response and no existence leak. `GET /tickets` filters by caller; no "no header means all" branch remains. Alternative: load then compare and return 403; rejected by team rule (404).

3. **Dedicated request/response types.** `CreateTicketRequest(string? Title, string? Description)` and `TicketResponse(Id, Title, Description, Status, OwnerId, CreatedAt)` records. System.Text.Json ignores unknown properties by default, so `id/ownerId/status/createdAt` in the body are never bound. The server builds the `Ticket` entity with `Status = Open`, `OwnerId = caller`, `CreatedAt = UtcNow`. Responses use `TicketResponse` so the entity is never serialized directly. Keep the string enum converter for the response.

4. **Hand-written validation and parsing.** `POST /tickets` reads the body itself: 415 unless the content type is JSON, then a bounded read (413 above 16 KB), then `JsonSerializer.Deserialize<CreateTicketRequest>` with `JsonSerializerOptions.Web`. A `JsonException` (malformed JSON, array, wrong types) or failed validation returns the same constant `Results.Problem(400, "Invalid request.")`, so no framework-generated message can echo input and behaviour is identical in every environment. Validation trims `Title`/`Description` and enforces required plus 200/4000 maximum lengths. Alternative: DataAnnotations or FluentValidation; rejected (built-in preference, no new package). Max lengths are assumptions recorded in the proposal.

5. **Request size limit.** The endpoint reads at most 16 KB + 1 byte and returns 413 beyond that. A framework `RequestSizeLimit` attribute was dropped because it is only enforced by hosts that implement the max-body-size feature (not `TestServer`), so a test could not prove it. 16 KB covers 4000 + 200 characters even with JSON escaping of non-ASCII text (up to 6 bytes per character), at the cost of rejecting a few extreme legitimate inputs.

6. **Errors in every environment.** `AddProblemDetails()`, `UseExceptionHandler()` (no path, writes problem details) and `UseStatusCodePages()` for bodyless 4xx; remove `UseDeveloperExceptionPage`. This is registered unconditionally, not behind `IsDevelopment()`. To test the 500 path, the notifier is put behind an `ISupportNotifier` interface so a test can replace it with one that throws, with the host in Development. Also set `ProblemDetailsOptions.CustomizeProblemDetails` to nothing that adds exception data.

7. **Log hygiene.** Keep logging ticket id only. Do not log headers/bodies; no `UseHttpLogging`. `SupportNotifier` keeps the "API key configured: true/false" flag only. A test uses a capturing `ILoggerProvider` to assert the title, description and key never appear.

8. **Secrets.** Delete `Notifications` from `appsettings.json`. Add `<UserSecretsId>` to `SupportTickets.csproj` (built-in, no package) so `dotnet user-secrets set "Notifications:ApiKey" "<value>"` works locally; deployed config uses `Notifications__ApiKey` or Key Vault (Key Vault wiring is not added here; environment variables suffice). Document this in `README.md`. A missing key is not fatal, because the notifier is a stub and tests must run without secrets. The previously committed key must be rotated by its owner (called out, not code).

9. **Configurable database path.** Replace the hard-coded `"Data Source=tickets.db"` with `config.GetConnectionString("TicketDb") ?? "Data Source=tickets.db"`; `appsettings.json` keeps `Data Source=tickets.db` (no credentials). The Dockerfile sets `ConnectionStrings__TicketDb=Data Source=/data/tickets.db`.

10. **Container.** In the final stage: create `/data` owned by the built-in non-root `app` user (`USER $APP_UID` after `RUN mkdir /data && chown $APP_UID /data` as root), keep `ENV ASPNETCORE_HTTP_PORTS=8080` and the single `EXPOSE 8080`. Base-image tags are left as they are (out of scope). The aspnet image defines `APP_UID`. Verified by a Dockerfile text test and, if Docker is available, a real build and run.

11. **Tests.** Behaviour tests extend `TicketApiTests.cs` using `WebApplicationFactory<Program>`; file-based checks (appsettings, csproj packages, Dockerfile) go into a new `RepositoryHygieneTests.cs` that locates the repo root by walking up to `SupportTickets.slnx`. The existing list test is updated only to send `X-User-Id` (it already does). Tests share `tickets.db`, so non-parallel execution stays. New-ticket tests assert on their own created tickets, not total counts.

## Risks / Trade-offs

- [`X-User-Id` is trivially spoofable] → Accepted and explicit: demo identity, real IdP is out of scope; ownership logic reads only the authenticated principal so swapping the handler later needs no endpoint change.
- [Breaking change for clients that omit the header or send server-owned fields] → Documented in the proposal; `requests.http` updated.
- [Request size limit may not apply under TestServer] → Resolved: the endpoint enforces the limit itself.
- [Binding failures (malformed JSON) produce framework-generated 400s] → Resolved: the endpoint parses the body itself and returns one constant 400.
- [Committed key remains in git history] → Rotation is an operational follow-up, listed out of scope.
- [Non-root container cannot write `/app`] → Database moved to `/data`; the Dockerfile test and a manual run cover it.
