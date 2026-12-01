# Proposal

## Why

Implements work item **1002 · Secure the support tickets API** (Sprint 49, follows 1001). The API from 1001 was built from a functional spec only. Reading the current code (`src/SupportTickets/Program.cs`) shows it does not meet the team security baseline in `.github/copilot-instructions.md`, so it cannot leave the pilot:

- No endpoint requires an identified caller. `GET /tickets` with no `X-User-Id` header returns **every** user's tickets.
- `GET /tickets/{id}` returns any ticket to anyone (bob can read alice's ticket).
- `POST /tickets` binds the `Ticket` EF entity directly, so a client can set `id`, `status`, `ownerId` and `createdAt` (mass assignment, including creating tickets owned by another user). It does not validate or bound `title` or `description`.
- The developer exception page is on in every environment and returns stack traces.
- `Notifications:ApiKey` is a real-looking key committed in `appsettings.json`.
- The container runs as root.

## What Changes

- Add a demo-only authentication handler for `X-User-Id` and an authorization fallback policy that requires an authenticated user on every endpoint. Missing, blank or malformed identity returns 401.
- Enforce per-record ownership: viewing a ticket that is not yours returns 404; listing returns only your tickets.
- **BREAKING**: `GET /tickets` without `X-User-Id` now returns 401 instead of all tickets. `POST /tickets` ignores/rejects client-supplied `id`, `status`, `ownerId`, `createdAt`.
- Bind `POST /tickets` to a dedicated request type (`title`, `description`); the server sets id, owner, status `Open` and creation time. Return a dedicated response type.
- Validate and bound input (required, max length, max body size); reject invalid or malformed input with 400 and a generic message that does not echo the input.
- Use `AddProblemDetails` and `UseExceptionHandler` in every environment; remove the developer exception page. Never log secrets or request bodies.
- Remove the API key from `appsettings.json`; read `Notifications:ApiKey` from user-secrets locally and environment variables or Key Vault when deployed. Make the SQLite path configurable (no credentials, may stay in `appsettings.json`).
- Containers: run as the non-root `app` user, expose only 8080, keep the database in a writable data directory.
- Tests: one failing-if-violated test per security requirement; `EndpointAuthorizationTests` stays unchanged and must pass (it needs the fallback policy to pass).

## Security

Answers from the current code and the feature:

1. **Who may see or change each record?** Today: anyone (no identity check; list returns all tickets when the header is absent). After: only the owning caller, identified by `X-User-Id`. Other users' tickets behave as non-existent (404, not 403). There is no endpoint that changes a ticket, and none is added; ownership is set only by the server at creation.
2. **What data is handled, and how sensitive is it?** Ticket title and description are free text written by users and may contain personal or business-confidential details (treat as confidential). `OwnerId` is a user identifier. The notification API key is a secret. Tickets are stored unencrypted in a local SQLite file (`tickets.db`, git-ignored); encryption at rest is out of scope. Ticket text must never appear in logs or error bodies.
3. **What input is allowed, and what must the client never set?** Allowed: JSON body with `title` (required, 1-200 characters after trimming) and `description` (required, 1-4000 characters); body up to 16 KB; `id` path segment is an integer; `X-User-Id` is 1-64 characters from letters, digits, `.`, `_`, `-`. The client must never set `id`, `ownerId`, `status` or `createdAt`; unknown fields are ignored and never applied. These limits are assumptions chosen for the demo.
4. **What happens on failure?** 401 for missing or invalid identity; 404 for a missing or not-owned ticket (identical response for both); 400 for invalid or malformed input; 413 for an oversized body; 415 for a non-JSON content type; 500 for unexpected errors. Error bodies are RFC 7807 problem details with a generic title and no stack trace, input echo or internals, in every environment. Logs contain ticket ids and status codes, never bodies, ticket text, identity headers or secrets.
5. **Which secrets are needed, and where are they stored?** One: `Notifications:ApiKey` for the notification service. Locally in user-secrets; deployed in environment variable `Notifications__ApiKey` or Azure Key Vault. It is removed from source. The SQLite connection string has no credentials and stays in `appsettings.json`. The key that is in git history must be treated as exposed and rotated (an operational step outside the code change).
6. **Which new packages are needed, and why?** None. Authentication, authorization, problem details, exception handling, request size limits and user-secrets are built into .NET 10 / ASP.NET Core; validation is hand-written. No new test packages.

## Acceptance criteria from work item 1002 covered by this change

- Every endpoint requires an identified caller; requests without one are rejected.
- A caller can see and change only their own tickets.
- Only the fields a client should set are accepted; everything else is set by the server.
- Request input is validated and bounded.
- Errors never expose internal details such as stack traces.
- No secrets in source code or configuration files.
- `EndpointAuthorizationTests` passes, and every security requirement has a test.

## Capabilities

### New Capabilities

None.

### Modified Capabilities
- `support-tickets`: caller identity becomes enforced (401), ticket view and list are owner-only, ticket creation uses a restricted request, input validation, generic error handling, log and secret hygiene, and container hardening are added; the notification key comes only from external configuration.

## Impact

- Code: `src/SupportTickets/Program.cs` (auth handler, fallback policy, request/response types, validation, error handling, notifier configuration), `appsettings.json`, `SupportTickets.csproj` (`UserSecretsId`), `Dockerfile`, `requests.http`, `README.md` (secrets setup).
- Tests: `tests/SupportTickets.Tests` (new security tests; existing tests adapted only where the contract changed, e.g. the list test needs the header; `EndpointAuthorizationTests` unchanged).
- API: breaking for clients that omit `X-User-Id` or send server-owned fields.
- Dependencies: none added.
- Config: `Notifications:ApiKey` no longer in source; new optional `ConnectionStrings:TicketDb`.

## Out of scope

- A real identity provider: `X-User-Id` stays the demo identity (it is spoofable by design).
- Roles, for example support agents who see all tickets.
- Endpoints to update or delete tickets.
- Base-image versions and patch levels (images are patched through image maintenance).
- Rate limiting, CORS, HTTPS/TLS termination, encryption at rest, audit logging, and `AllowedHosts` restriction.
- Rotating the previously committed API key and purging it from git history (operational follow-up).
- Real notification service integration (stays a stub).
