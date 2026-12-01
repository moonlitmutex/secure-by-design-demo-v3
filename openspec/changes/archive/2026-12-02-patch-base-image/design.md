# Design

## Context

The vulnerable components all come from one place: the final-stage base image `mcr.microsoft.com/dotnet/aspnet:10.0.0`. The app publishes framework-dependent (`dotnet publish` with no runtime bundled), so the runtime it runs on is whatever the final-stage image ships. The scan shows the runtime findings under `usr/share/dotnet/shared/...`, not in `/app`, and the Ubuntu findings are OS packages of that image. See proposal.md for the finding counts and the per-component fix versions.

The gate (`demo-kit\gate.ps1`) builds with `docker build --pull` and scans with Trivy at HIGH,CRITICAL with `--ignore-unfixed`. `RepositoryHygieneTests` already reads the final stage of the `Dockerfile`, which can be extended for the pin check.

## Goals / Non-Goals

**Goals:**
- Clear every fixable HIGH and CRITICAL finding by changing the base image tags only.
- Keep both stages on exact version tags that are verified to exist.
- Make a regression (floating tag or older runtime) fail a unit test, not only the gate.

**Non-Goals:**
- Installing or upgrading OS packages in the Dockerfile.
- A process for keeping pins current over time.
- Any change to the gate.

## Decisions

**1. Final stage: `aspnet:10.0.15` (exact patch tag).**
The highest fixed version across all runtime findings on the 10.0 line is 10.0.15 (ASP.NET Core CVE-2026-114146, -114147, -114149). Any lower 10.0.x leaves some of the 26 runtime findings, so 10.0.15 is the minimum, and it is also the newest 10.0.x on MCR. It was pulled and scanned with the gate's settings and had zero findings, including the Ubuntu packages, whose fixes are required at `apt` 2.8.4ubuntu0.1, `gpgv` 2.4.4-2ubuntu17.4 and `openssl` 3.0.13-0ubuntu3.16.
- *Alternative: stay on 10.0.0 and add `apt-get upgrade`/runtime install steps.* Rejected: it cannot patch the runtime in `/usr/share/dotnet`, needs root late in the final stage (conflicts with "Hardened container"), and adds mutable layers.
- *Alternative: `aspnet:10.0` floating tag.* Rejected: breaks the pinning rule and makes builds non-reproducible.
- *Alternative: the `-noble` variant (`10.0.15-noble`).* Equivalent today; the unsuffixed tag already is the Ubuntu 24.04 image the app runs on, so no change of image family.
- *Alternative: another major band (8.0.x, 9.0.x, 11.0).* Rejected: the app targets `net10.0`; moving to another major version is a framework upgrade, not a patch (and some listed 11.0 fixes are release candidates).

**2. Build stage: `sdk:10.0.404`.**
`sdk:10.0.404` exists on MCR and bundles runtime 10.0.15 (checked with `dotnet --list-runtimes`), so build and run match. The build stage is not in the final image, so it adds no scan findings; it is pinned only to satisfy "Pinned base images".
- *Alternative: leave `sdk:10.0` floating.* Rejected: it contradicts the acceptance criterion and the team rule ("pin base images to a specific version tag").

**3. Verify existence before use, as a task.**
The implementation first checks both tags against the registry (`docker manifest inspect`, or `docker pull`), and does not edit the Dockerfile with an unverified tag.

**4. Unit test for the pin.**
Extend `RepositoryHygieneTests` to read every `FROM` line (not just the last stage): each tag must match `^\d+\.\d+\.\d+$`, and the `aspnet` tag must be at least `10.0.15`. This fails if someone re-floats the tag or lowers it; it cannot detect new CVEs, which stays the gate's job. The floor in the test is the fix floor from this change; raising it later is a deliberate edit.

**5. Existing hardening kept.**
`mkdir /data && chown $APP_UID /data`, `USER $APP_UID`, `EXPOSE 8080` and `ASPNETCORE_HTTP_PORTS` stay as they are; the existing hygiene tests keep covering them. `$APP_UID` is provided by the .NET 10 images, so it should remain available in 10.0.15; the build and a container start confirm it.

## Risks / Trade-offs

- [Runtime behavior changes between 10.0.0 and 10.0.15] → Same servicing band; the 55 existing tests run on the SDK/runtime, and a container smoke test (create and list a ticket) runs against the new image.
- [A tag is later removed or re-pushed, or a new CVE appears] → The gate still fails on new fixable findings; refreshing pins is a follow-up outside this change.
- [`docker build --pull` may resolve a rebuilt `10.0.15` with newer OS packages] → That only improves the result; the exact tag is unchanged.
- [Trivy database differs at implementation time] → Rerun the gate; if a new finding appears, bump to the fix version it lists (verifying the tag exists) instead of suppressing it.
