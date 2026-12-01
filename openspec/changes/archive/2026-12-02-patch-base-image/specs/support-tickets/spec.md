## ADDED Requirements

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
