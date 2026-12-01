# support-tickets Specification

## Purpose

Lets users of the support portal raise support tickets and view them, with the caller identified by a demo-only request header. Implements work item 1001.

## Requirements

### Requirement: Caller identity
The system SHALL identify the caller by the `X-User-Id` request header and SHALL treat a request with a missing, blank, repeated or malformed header as not authenticated. A valid value is 1-64 characters from letters, digits, `.`, `_` and `-`. This is demo-only identity; real authentication is out of scope.

#### Scenario: Caller identified by header
- **WHEN** a request includes the header `X-User-Id: alice`
- **THEN** the system treats the caller as user `alice`

#### Scenario: Missing identity rejected
- **WHEN** a request to any endpoint has no `X-User-Id` header
- **THEN** the system returns 401 and does not run the endpoint

#### Scenario: Blank identity rejected
- **WHEN** a request has `X-User-Id` empty or containing only whitespace
- **THEN** the system returns 401

#### Scenario: Malformed identity rejected
- **WHEN** a request has an `X-User-Id` longer than 64 characters, containing characters outside letters, digits, `.`, `_` and `-`, or sent more than once
- **THEN** the system returns 401

### Requirement: Create a ticket
The system SHALL allow an authenticated user to create a ticket with a title and a description, and SHALL return the created ticket with its id, status `Open`, owner and creation time. The server SHALL set the id, owner (the caller), status and creation time; the client SHALL NOT be able to set them.

#### Scenario: Ticket created
- **WHEN** user `alice` sends `POST /tickets` with a title and a description
- **THEN** the system returns the created ticket with its id, status `Open`, owner `alice` and creation time

#### Scenario: Server-owned fields in the body are not applied
- **WHEN** user `alice` sends `POST /tickets` with a valid title and description plus extra fields `id`, `ownerId: "bob"`, `status: "Closed"` and `createdAt` in the past
- **THEN** the system creates the ticket with a server-generated id, owner `alice`, status `Open` and the current time as creation time, and no ticket is created for `bob`

#### Scenario: Create without identity rejected
- **WHEN** `POST /tickets` is sent without a valid `X-User-Id`
- **THEN** the system returns 401 and creates no ticket

### Requirement: View a ticket by id
The system SHALL allow an authenticated user to view a ticket by its id only if they own it. A ticket that does not exist and a ticket owned by another user SHALL produce the same 404 response.

#### Scenario: Ticket viewed by id
- **WHEN** a user sends `GET /tickets/{id}` for an existing ticket they own
- **THEN** the system returns that ticket

#### Scenario: Another user's ticket hidden
- **WHEN** user `bob` sends `GET /tickets/{id}` for a ticket owned by `alice`
- **THEN** the system returns 404 with a response indistinguishable from the one for a ticket that does not exist, and the body contains no ticket data

#### Scenario: Unknown ticket
- **WHEN** an authenticated user sends `GET /tickets/{id}` for an id that does not exist
- **THEN** the system returns 404

#### Scenario: View without identity rejected
- **WHEN** `GET /tickets/{id}` is sent without a valid `X-User-Id`
- **THEN** the system returns 401 and no ticket data

### Requirement: List my tickets
The system SHALL allow an authenticated user to list their own tickets, newest first, and SHALL NOT include tickets owned by anyone else under any circumstances.

#### Scenario: Tickets listed newest first
- **WHEN** user `alice` sends `GET /tickets`
- **THEN** the system returns only the tickets owned by `alice`, ordered by creation time with the newest first

#### Scenario: Other users' tickets not listed
- **WHEN** user `bob` sends `GET /tickets`
- **THEN** every returned ticket is owned by `bob` and none is owned by `alice`

#### Scenario: List without identity rejected
- **WHEN** `GET /tickets` is sent with no `X-User-Id` header
- **THEN** the system returns 401 and does not return any tickets (it never returns all tickets)

### Requirement: Ticket data and storage
The system SHALL represent a ticket with an Id (int), Title, Description, Status (`Open`, `InProgress` or `Closed`), OwnerId and CreatedAt, and SHALL store tickets in a SQLite database file named `tickets.db`.

#### Scenario: Ticket persisted
- **WHEN** a ticket is created
- **THEN** it is stored in the SQLite database file `tickets.db`

### Requirement: Demo seed data
The system SHALL seed the database at startup if it is empty, giving user `alice` 3 tickets and user `bob` 2 tickets.

#### Scenario: Empty database seeded
- **WHEN** the system starts and the database contains no tickets
- **THEN** user `alice` has 3 tickets and user `bob` has 2 tickets

#### Scenario: Non-empty database not reseeded
- **WHEN** the system starts and the database already contains tickets
- **THEN** no seed tickets are added

### Requirement: Support team notification
The system SHALL notify the support team when a ticket is created, using the notification service API key read from external configuration (user-secrets, environment variable or Key Vault), never from source code or `appsettings*.json`. For now the notification is a stub that logs the call without logging the key.

#### Scenario: Support team notified
- **WHEN** a ticket is created
- **THEN** the system queues a notification to the support team for that ticket

#### Scenario: Key supplied by external configuration
- **WHEN** `Notifications:ApiKey` is supplied through the environment (`Notifications__ApiKey`)
- **THEN** the notifier reports the key as configured and the key value does not appear in any log output

#### Scenario: Key absent
- **WHEN** no `Notifications:ApiKey` is configured
- **THEN** the system still starts and creates tickets, and the notifier reports the key as not configured

### Requirement: Deny by default
The system SHALL require an authenticated user on every endpoint through an authorization fallback policy. An endpoint SHALL be public only if it is marked anonymous and listed in the allowed list of `EndpointAuthorizationTests`; currently there are none.

#### Scenario: Every endpoint is protected
- **WHEN** `EndpointAuthorizationTests` enumerates all endpoints
- **THEN** each has an authorization rule or the fallback policy applies, and no endpoint is anonymous

#### Scenario: Endpoint without explicit rule is still protected
- **WHEN** an endpoint with no explicit authorization metadata is called without identity
- **THEN** the system returns 401

### Requirement: Restricted ticket input
The system SHALL accept for `POST /tickets` only a JSON body with `title` (required, 1-200 characters after trimming) and `description` (required, 1-4000 characters after trimming), and SHALL ignore any other field.

#### Scenario: Valid input accepted
- **WHEN** an authenticated user posts a title of 200 characters and a description of 4000 characters
- **THEN** the system creates the ticket

#### Scenario: Missing or blank field rejected
- **WHEN** the body omits `title` or `description`, or either is empty or whitespace
- **THEN** the system returns 400 and creates no ticket

#### Scenario: Oversized field rejected
- **WHEN** `title` is longer than 200 characters or `description` is longer than 4000 characters
- **THEN** the system returns 400 and creates no ticket

#### Scenario: Malformed input rejected
- **WHEN** the body is not valid JSON, is empty, is a JSON array or `null`, or a field has the wrong type (for example `title` is a number)
- **THEN** the system returns 400 and creates no ticket

#### Scenario: Wrong content type rejected
- **WHEN** the request content type is not JSON
- **THEN** the system returns 415 and creates no ticket

#### Scenario: Oversized body rejected
- **WHEN** the request body is larger than 16 KB
- **THEN** the system returns 413 and creates no ticket

#### Scenario: Non-numeric id rejected
- **WHEN** a request is sent to `GET /tickets/abc`
- **THEN** the system does not run the ticket lookup and returns 404

### Requirement: Generic error responses
The system SHALL return errors as problem details with a generic title and status in every environment, including Development, and SHALL NOT include stack traces, exception messages, file paths, SQL or any part of the request in an error body.

#### Scenario: Validation error does not echo input
- **WHEN** a request is rejected with 400 and its body contained a distinctive string
- **THEN** the response body does not contain that string

#### Scenario: Unexpected failure returns generic 500
- **WHEN** an unexpected exception occurs while handling a request, in the Development environment as well as Production
- **THEN** the system returns 500 with a generic problem details body that contains no stack trace, exception type or exception message

### Requirement: Log hygiene
The system SHALL NOT log secrets, request bodies, ticket titles or descriptions, or the `X-User-Id` header value.

#### Scenario: Ticket creation logs no sensitive data
- **WHEN** a ticket is created with a distinctive title and description while `Notifications:ApiKey` is configured
- **THEN** no log entry contains the title, the description or the key value

### Requirement: No secrets in source or configuration files
The system SHALL NOT contain API keys, passwords, tokens or credential-bearing connection strings in source code or in any `appsettings*.json` file.

#### Scenario: Configuration files are clean
- **WHEN** the `appsettings*.json` files of the API project are inspected
- **THEN** none has a non-empty value for a key whose name contains `ApiKey`, `Password`, `Secret` or `Token`

### Requirement: Built-in security features only
The system SHALL implement authentication, authorization, error handling and secret loading with built-in .NET features and SHALL NOT add new NuGet packages for this change.

#### Scenario: Package list unchanged
- **WHEN** the API project file and the test project file are inspected
- **THEN** their package references are exactly those present before this change

### Requirement: Hardened container
The container image SHALL run as a non-root user, SHALL expose only port 8080, and SHALL keep the SQLite database in a directory writable by that user.

#### Scenario: Runs as non-root
- **WHEN** the final stage of the `Dockerfile` is inspected
- **THEN** it sets a non-root `USER` after all steps that need root

#### Scenario: Only port 8080 exposed
- **WHEN** the `Dockerfile` is inspected
- **THEN** its only `EXPOSE` is 8080 and `ASPNETCORE_HTTP_PORTS` is 8080

#### Scenario: Database writable as non-root
- **WHEN** the container starts as the non-root user
- **THEN** the application creates and writes its SQLite database without a permission error

### Requirement: Patched container image
The container image SHALL contain no HIGH or CRITICAL vulnerability for which a fixed version is available, in its operating system packages or its .NET runtime components, as reported by the merge gate's *Container image* check.

#### Scenario: Image scan finds no fixable vulnerabilities
- **WHEN** the merge gate builds the image and scans it for HIGH and CRITICAL vulnerabilities with fixes available
- **THEN** the scan reports none and the *Container image* check passes

#### Scenario: Runtime at or above the fixed release
- **WHEN** the `Dockerfile` is inspected
- **THEN** the runtime base image of the final stage is `mcr.microsoft.com/dotnet/aspnet` at version 10.0.15 or later in the 10.0 line

#### Scenario: Patching does not weaken the gate
- **WHEN** the image is made to pass the check
- **THEN** the gate's scan options, severity thresholds and ignore settings are unchanged, and the other gate checks (tests, secrets, dependencies, container configuration) still pass

### Requirement: Pinned base images
Every base image in the `Dockerfile` SHALL be referenced by an exact version tag, never by a floating tag such as `latest` or a major.minor tag, and each pinned tag SHALL exist in its registry.

#### Scenario: No floating tags
- **WHEN** the `FROM` lines of the `Dockerfile` are inspected
- **THEN** each image tag is an exact three-part version (for example `10.0.15`), with no `latest`, no major.minor-only tag and no missing tag

#### Scenario: Pinned tag exists
- **WHEN** a base image tag is chosen or changed
- **THEN** the registry confirms that the tag exists before it is used, and the image builds from it
