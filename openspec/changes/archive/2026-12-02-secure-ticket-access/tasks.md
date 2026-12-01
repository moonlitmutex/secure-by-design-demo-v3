# Tasks

## 1. Authentication and deny by default

- [x] 1.1 Add the demo `X-User-Id` authentication handler (single value, 1-64 characters of letters, digits, `.`, `_`, `-`), register it, set the authorization fallback policy to require an authenticated user, and call `UseAuthentication()`/`UseAuthorization()`; verify with `dotnet build`
- [x] 1.2 Tests in `TicketApiTests.cs` for requirement "Caller identity": missing, blank, whitespace, over-64-character, invalid-character and duplicated `X-User-Id` each return 401 on `GET /tickets`, `GET /tickets/1` and `POST /tickets` (and no ticket is created); a valid header is accepted. Verify they fail against the pre-change code and pass now
- [x] 1.3 Test for requirement "Deny by default": the authorization fallback policy exists and requires an authenticated user (the endpoints carry no explicit authorization metadata, so the 401 tests in 1.2 prove they are protected by it); run `EndpointAuthorizationTests` and confirm it passes unchanged

## 2. Owner-only access and server-owned fields

- [x] 2.1 Add `CreateTicketRequest` and `TicketResponse` types; make `POST /tickets` bind the request type, set id, owner (from the authenticated principal), status `Open` and `CreatedAt` on the server, and return `TicketResponse`; verify with `dotnet build`
- [x] 2.2 Make `GET /tickets/{id}` filter by id and owner in the query (404 for missing and not-owned) and `GET /tickets` filter by the caller, returning `TicketResponse`; verify with `dotnet build`
- [x] 2.3 Tests for requirements "View a ticket by id" and "List my tickets": bob reading alice's ticket gets 404 with the same status and body shape as a non-existent id and no ticket data; alice's and bob's lists contain only their own tickets; list newest-first and owner view still work
- [x] 2.4 Tests for requirement "Create a ticket": a body containing `id`, `ownerId: "bob"`, `status: "Closed"` and an old `createdAt` yields a ticket owned by the caller, status `Open`, a server-generated id and a current creation time, and bob's list does not contain it

## 3. Input validation and limits

- [x] 3.1 Add validation for `title` (required, 1-200 after trimming) and `description` (required, 1-4000 after trimming), a 16 KB body limit enforced by the endpoint's own bounded read on `POST /tickets`, and generic 400/413/415 responses that never echo input; verify with `dotnet build`
- [x] 3.2 Tests for requirement "Restricted ticket input": 200/4000-character values accepted; missing, empty, whitespace, 201-character title and 4001-character description return 400; invalid JSON, empty body, JSON array, `null` body and numeric `title` return 400; `text/plain` returns 415; a body over 16 KB returns 413 (adding an explicit length check if TestServer does not enforce the limit); `GET /tickets/abc` returns 404; no ticket is created in any rejected case

## 4. Errors and logging

- [x] 4.1 Replace `UseDeveloperExceptionPage` with `AddProblemDetails`, `UseExceptionHandler` and `UseStatusCodePages` in every environment; introduce `ISupportNotifier` so tests can substitute it; verify with `dotnet build`
- [x] 4.2 Tests for requirement "Generic error responses": with the host in Development and Production, a notifier that throws produces a 500 problem details body containing no stack trace, exception type or exception message; a 400 caused by a body with a distinctive string does not contain that string in its response
- [x] 4.3 Test for requirement "Log hygiene": with a capturing `ILoggerProvider` and `Notifications:ApiKey` set to a test value, creating a ticket with a distinctive title and description logs neither of them, nor the key, nor the `X-User-Id` value

## 5. Secrets and configuration

- [x] 5.1 Remove the `Notifications` section from `appsettings.json`, add `UserSecretsId` to `SupportTickets.csproj`, make the connection string configurable (`ConnectionStrings:TicketDb`, default `Data Source=tickets.db`), and document `dotnet user-secrets set "Notifications:ApiKey" ...` and `Notifications__ApiKey` in `README.md`; verify `dotnet build` and that the app starts without the key
- [x] 5.2 Tests in new `RepositoryHygieneTests.cs` for requirements "No secrets in source or configuration files" and "Support team notification": no `appsettings*.json` has a non-empty value for a key containing `ApiKey`, `Password`, `Secret` or `Token`; the notifier reports the key configured when supplied through configuration and not configured when absent, and ticket creation still works without it

## 6. Container and dependencies

- [x] 6.1 Update the `Dockerfile`: create `/data` owned by the `app` user, set `ConnectionStrings__TicketDb` to `Data Source=/data/tickets.db`, run as `USER $APP_UID` as the last instruction before `ENTRYPOINT`, keep a single `EXPOSE 8080`; if Docker is available, verify `docker build` and that the container starts and `GET /tickets` with `X-User-Id: alice` returns 200
- [x] 6.2 Tests in `RepositoryHygieneTests.cs` for requirements "Hardened container" and "Built-in security features only": the final stage sets a non-root `USER`, the only `EXPOSE` is 8080 and `ASPNETCORE_HTTP_PORTS` is 8080, `/data` is configured for the database; the `PackageReference` lists of both projects equal the pre-change lists

## 7. Client docs and final check

- [x] 7.1 Update `src/SupportTickets/requests.http`: remove "should this work?", show bob getting 404 for alice's ticket and a request without `X-User-Id` getting 401; verify the file's requests match the spec
- [x] 7.2 Run `dotnet test` for the whole solution and verify it passes, with `EndpointAuthorizationTests` unchanged and passing

## Workflow follow-up

- Rotate the notification API key that was committed in `appsettings.json` (operational step for the key owner).
- Archive the change after review.
