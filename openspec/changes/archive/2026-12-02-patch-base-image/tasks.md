# Tasks

## 1. Confirm the versions exist

- [x] 1.1 Confirm the final-stage tag exists: `docker manifest inspect mcr.microsoft.com/dotnet/aspnet:10.0.15` (or `docker pull`) succeeds. If it does not, stop and pick the lowest existing 10.0.x tag at or above the highest fixed version in `demo-kit\out\trivy-image.json` (10.0.15)
- [x] 1.2 Confirm the build-stage tag exists: `docker manifest inspect mcr.microsoft.com/dotnet/sdk:10.0.404` succeeds, and `docker run --rm mcr.microsoft.com/dotnet/sdk:10.0.404 dotnet --list-runtimes` shows 10.0.15 for `Microsoft.NETCore.App` and `Microsoft.AspNetCore.App`

## 2. Test for pinned, patched base images

- [x] 2.1 In `tests/SupportTickets.Tests/RepositoryHygieneTests.cs`, for requirements "Pinned base images" and "Patched container image", add a test that reads every `FROM` line of the `Dockerfile` (all stages), asserts each image tag matches an exact `major.minor.patch` version (fails for `latest`, `10.0`, or a missing tag), and asserts the `dotnet/aspnet` tag is at least 10.0.15. Run it and confirm it fails against the current `Dockerfile` (`aspnet:10.0.0`, `sdk:10.0`)

## 3. Update the Dockerfile

- [x] 3.1 In `src/SupportTickets/Dockerfile`, change the build stage to `FROM mcr.microsoft.com/dotnet/sdk:10.0.404 AS build` and the final stage to `FROM mcr.microsoft.com/dotnet/aspnet:10.0.15 AS final`; change nothing else (keep `/data` ownership, `ENV` lines, `EXPOSE 8080`, `USER $APP_UID`, `ENTRYPOINT`). Do not add `apt-get` steps, `USER root`, secrets or build args
- [x] 3.2 Run the new test from 2.1 and the existing container tests in `RepositoryHygieneTests` (non-root, port 8080, `/data`); confirm they pass

## 4. Verify the image

- [x] 4.1 Run `demo-kit\gate.cmd` without editing the gate, `demo-kit\gate.ps1`, `demo-kit\gitleaks.toml` or any ignore file; confirm the *Container image* line says "no fixable HIGH or CRITICAL vulnerabilities" and the verdict is `GATE: GREEN` with Build and tests, Secrets, Dependencies and Container config still PASS
- [x] 4.2 In `demo-kit\out\trivy-image.json`, confirm there are no remaining findings. If the vulnerability database now reports a new fixable finding, bump to the version it lists after confirming that tag exists as in 1.1, rather than suppressing it
- [x] 4.3 Start the built image (`docker run --rm -p 8080:8080 supporttickets:demo`) and confirm `GET /tickets` with `X-User-Id: alice` returns 200, `GET /tickets` without the header returns 401, and the container runs as a non-root user and writes `/data/tickets.db` without a permission error; stop the container afterwards

## 5. Final check

- [x] 5.1 Run `dotnet test` for the whole solution and confirm it passes, with `EndpointAuthorizationTests` unchanged and passing

## Workflow follow-up

- Add a follow-up work item for keeping the pinned base image tags current (for example automated image-update PRs), which is out of scope here.
- Archive the change after review.
