# Proposal

## Why

Implements work item **1003 · Public vulnerabilities in the support tickets container image** (Severity 1 - Critical, Sprint 49, related to 1002). The merge gate's *Container image* check (Trivy, HIGH and CRITICAL, fix available) fails on `supporttickets:demo` with **35 findings (2 CRITICAL, 33 HIGH)**. All of them come from the base image, none from the application or its NuGet packages (the gate's Dependencies check passes).

Observed in `demo-kit\out\gate-report.txt` and `demo-kit\out\trivy-image.json`, and in `src/SupportTickets/Dockerfile`:

- The final stage is pinned to `mcr.microsoft.com/dotnet/aspnet:10.0.0`, the first 10.0 release. It ships `Microsoft.AspNetCore.App` 10.0.0 (2 CRITICAL, 12 HIGH) and `Microsoft.NETCore.App` 10.0.0 (14 HIGH).
- The same image carries Ubuntu 24.04 packages that are behind their security updates (7 HIGH): `apt` and `libapt-pkg6.0t64` 2.8.3, `gpgv` 2.4.4-2ubuntu17.3, `openssl` and `libssl3t64` 3.0.13-0ubuntu3.6.
- The build stage is `mcr.microsoft.com/dotnet/sdk:10.0`, a floating tag. It is not shipped, so it adds no findings to the image, but it breaks "base images stay pinned to specific version tags".

### Which version fixes what

Every runtime finding lists the patch release that fixes it on the 10.0 line (the line the app targets, `net10.0`):

| Component | Installed | Fix needed on 10.0 line | Highest fix version |
|---|---|---|---|
| `Microsoft.AspNetCore.App` | 10.0.0 | 10.0.4, 10.0.6, 10.0.8, 10.0.9, 10.0.13, 10.0.15 | **10.0.15** (CVE-2026-114146, -114147, -114149) |
| `Microsoft.NETCore.App` | 10.0.0 | 10.0.4, 10.0.10, 10.0.11, 10.0.13, 10.0.14 | **10.0.14** (GHSA-p3jp-9v83-76w9) |
| `apt`, `libapt-pkg6.0t64` | 2.8.3 | 2.8.4ubuntu0.1 | CVE-2026-109518 |
| `gpgv` | 2.4.4-2ubuntu17.3 | 2.4.4-2ubuntu17.4 | CVE-2025-68973 |
| `openssl`, `libssl3t64` | 3.0.13-0ubuntu3.6 | 3.0.13-0ubuntu3.11 and 3.0.13-0ubuntu3.16 | **3.0.13-0ubuntu3.16** (CVE-2026-45447, CVE-2026-84782) |

The runtime needs at least **10.0.15** to clear every finding (the CRITICAL ones, CVE-2026-70188 and CVE-2026-88092, are fixed at 10.0.13). Fixed versions on the 8.0, 9.0 and 11.0 lines are not options: the app is `net10.0`, and 11.0 is a major framework move.

### Verified during planning

- `mcr.microsoft.com/dotnet/aspnet:10.0.15` exists on MCR (the newest 10.0.x tag listed; `10.0.15-noble` also exists).
- Scanning it with the gate's own Trivy settings (HIGH,CRITICAL, `--ignore-unfixed`) reports **zero findings** for the Ubuntu packages and for both runtime components. The Ubuntu package fixes come with the new tag, so no `apt-get upgrade` layer is needed.
- `mcr.microsoft.com/dotnet/sdk:10.0.404` exists and bundles runtime 10.0.15, so it is the matching SDK pin for the build stage.

## What Changes

- `src/SupportTickets/Dockerfile`: final stage `aspnet:10.0.0` becomes `aspnet:10.0.15`.
- `src/SupportTickets/Dockerfile`: build stage `sdk:10.0` becomes `sdk:10.0.404`, so both base images are pinned to exact version tags and the SDK matches the runtime.
- A test in `RepositoryHygieneTests` fails if a `FROM` image uses a floating tag, or if the `aspnet` tag is below 10.0.15, so a downgrade or re-float is caught without running the gate.
- The spec gains requirements for the patched image and for pinned base images.
- A task confirms each tag exists (registry check) before the Dockerfile uses it, and the gate is rerun to prove the image passes.

No application code, NuGet package or gate change.

## Security

1. **Who may see or change each record?** Unchanged. No endpoint, ownership rule or identity handling changes. The change only replaces the runtime the same code runs on.
2. **What data is handled, and how sensitive is it?** Unchanged: confidential ticket text and owner ids. The vulnerable components (HTTP stack, runtime libraries, OpenSSL, apt) sit in the path of every request, so leaving them unpatched exposes that data; this change removes the known, fixable exposure.
3. **What input is allowed, and what must the client never set?** Unchanged. The request limits and server-owned fields stay as specified. Existing tests must still pass on the newer runtime.
4. **What happens on failure?** Unchanged for requests. For the build: if a chosen tag does not exist or the patched image still has a finding, the gate fails (RED) and the change is not done. Do not suppress findings with ignore files, severity changes or `--ignore-unfixed` changes.
5. **Which secrets are needed, and where are they stored?** None added. The Dockerfile gets no credentials, build args or tokens. Existing `Notifications__ApiKey` handling is untouched.
6. **Which new packages are needed, and why?** No NuGet packages. No OS packages are installed or upgraded by the Dockerfile; the fixed Ubuntu packages arrive through the new base image tag.

## Acceptance criteria from work item 1003 covered by this change

- The image has no HIGH or CRITICAL vulnerabilities that have a fix available; the gate's *Container image* check passes.
- Base images stay pinned to specific version tags; the versions chosen are confirmed to exist.
- The rest of the gate (tests, secrets, dependencies, container configuration) stays green.
- The spec states the requirement, so a future change can't reintroduce a vulnerable image unnoticed.

## Capabilities

### New Capabilities

None.

### Modified Capabilities
- `support-tickets`: adds a requirement that the shipped image has no fixable HIGH or CRITICAL vulnerabilities, and a requirement that every base image is pinned to an exact, existing version tag.

## Impact

- Code: `src/SupportTickets/Dockerfile` (two `FROM` lines).
- Tests: `tests/SupportTickets.Tests/RepositoryHygieneTests.cs` (base image pin and minimum runtime). `EndpointAuthorizationTests` is not touched.
- Runtime: the app moves from .NET 10.0.0 to 10.0.15 (patch releases of the same band; low compatibility risk, covered by the existing 55 tests).
- Dependencies, API, configuration: none.

## Out of scope

- Changes to the gate or its severity thresholds, `--ignore-unfixed`, or ignore files.
- Moving to another base image family (chiseled, Alpine) or to .NET 11.
- Automatic image refresh (Dependabot, scheduled rebuilds) that would keep the pin current; a follow-up should address how pins are kept patched over time.
- Findings without a fix available (the gate does not block on them).
- Application code and NuGet package changes.
