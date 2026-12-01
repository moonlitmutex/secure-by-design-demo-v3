# Secure by design: live demo (v3)

Demo for **"From Prompt to Production: Security by Design for Agentic Development"**, DevCon Pune, 12 Dec 2026.

**The story.** We work from work items (Azure DevOps in real life; Markdown in `docs/work-items/` here). Each work item becomes one OpenSpec change: proposal, design, spec, tasks, then the agent implements it and the change is archived into the living spec.

1. **WI 1001, Support tickets API.** Built from the work item with a plain, functional spec. It works and its tests pass, but the probes find six ways in and the gate is red. *(Not shown on stage; it's the opening contrast.)*
2. **WI 1002, Secure the support tickets API.** Our team defaults plus a proposal that answers six security questions. The agent implements it, the probes pass, and the gate is red only on the container image: it's pinned, but its runtime has public CVEs. The gate raises **WI 1003**.
3. **WI 1003, Base image vulnerabilities.** A new change: the agent works out the fixed versions from the scan report, pins a patched image, and the gate goes green.

The scripts and this README are in every tag.

## 1. Tags

| Tag | Work items | OpenSpec | Code and gate |
|---|---|---|---|
| `demo-0-setup` | 1001 (New) | OpenSpec set up, no specs | no app |
| `demo-1-failing` | 1001 (Done) | change `add-support-tickets` archived; functional spec | plain app; probes 6 FAIL; gate red |
| `demo-2-start` | + 1002 (New) | + team defaults: proposal rules with six security questions | same app, plus `copilot-instructions.md` and the endpoint authorization guard test. **Part 1 starts here** |
| `demo-3-implemented` | 1002 (Done), + 1003 (New) | change `secure-ticket-access` archived | probes 6 PASS; gate red on the image only. **Part 2 starts here** |
| `demo-4-secured` | 1003 (Done) | change `patch-base-image` archived | gate green |

`demo-3-implemented` and `demo-4-secured` are created in rehearsal from real agent runs (section 8).

The app: .NET 10 ASP.NET Core minimal API, EF Core with SQLite (seeded: alice owns tickets 1 to 3, bob owns 4 and 5). Endpoints `POST /tickets`, `GET /tickets/{id}`, `GET /tickets`. The caller is identified by the demo-only `X-User-Id` header.

## 2. Prerequisites (once per machine)

- .NET 10 SDK, Docker Desktop (running), Node 20.19+, Git, VS Code with GitHub Copilot in **Agent** mode.
- OpenSpec CLI: `npm install -g @fission-ai/openspec@latest`. The OpenSpec skills (`/openspec-propose`, `/openspec-apply-change`, `/openspec-archive-change`) are in the repo under `.agents/`.
- Trivy and Gitleaks are **not** in the repo (`tools\` is git-ignored). Unzip the Windows x64 releases to:
  - `tools\trivy\trivy.exe` from https://github.com/aquasecurity/trivy/releases
  - `tools\gitleaks\gitleaks.exe` from https://github.com/gitleaks/gitleaks/releases (8.25 or later)
- `curl.exe` (built into Windows 10 and later).

**Notification API key (optional).** The app starts without it (the notification is a stub). It is never stored in the repo. Locally: `dotnet user-secrets set "Notifications:ApiKey" "<value>" --project src\SupportTickets`. Deployed: the environment variable `Notifications__ApiKey` or Azure Key Vault. The SQLite file defaults to `tickets.db`; override with `ConnectionStrings__TicketDb` (the container uses `/data/tickets.db`).

## 3. The two scripts

**`demo-kit\probes.cmd`** sends six requests an attacker would try to the running app (default `http://localhost:5275`) and prints PASS/FAIL per probe:

| Probe | Secure answer |
|---|---|
| bob reads alice's ticket | 404 |
| list tickets with no identity | 401 |
| POST sets owner and status | ignored (or 400) |
| POST with an existing id | new ticket or 400, no stack trace |
| malformed JSON | 400, no stack trace |
| 10,000-character title | 400 |

**`demo-kit\gate.cmd`** is the merge gate: build and tests, Gitleaks (secrets in `src`), NuGet audit, Trivy config (Dockerfile), Docker build, and Trivy image (HIGH/CRITICAL with a fix available). The console shows one line per check and `GATE: RED` or `GATE: GREEN`. Full tool output goes to `demo-kit\out\gate-report.txt`, raw results to `demo-kit\out\*.json`, and the image SBOM to `demo-kit\out\sbom.cdx.json`. `gate.cmd -SkipImage` skips the two image steps.

## 4. Set up a clean copy

```
cd C:\Work
git clone https://moonlitmutex@github.com/moonlitmutex/secure-by-design-demo-v3.git rehearsal-v3
cd rehearsal-v3
git config user.name "Amit Dhamal"
git config user.email "362689755+moonlitmutex@users.noreply.github.com"
git checkout -b rehearsal demo-2-start
```

Copy `tools\` into the folder. Warm-up (the day before, and 30 minutes before the talk):

```
docker pull mcr.microsoft.com/dotnet/sdk:10.0
docker pull mcr.microsoft.com/dotnet/aspnet:10.0.0
dotnet restore
tools\trivy\trivy.exe image --download-db-only
demo-kit\gate.cmd
```

## 5. Opening contrast: WI 1001, attacked

At `demo-2-start` (same app as `demo-1-failing`): show `docs/work-items/1001-support-tickets-api.md` and the functional spec in `openspec/specs/support-tickets/spec.md`. Then:

```
cd src\SupportTickets
dotnet run
```

and in a second terminal at the repo root `demo-kit\probes.cmd`. Expected: **6 of 6 FAIL**. *"Built exactly as the work item and spec said. The code compiles and the tests pass. Nobody asked who may see a ticket."*

## 6. Part 1: WI 1002 through our flow

Show `docs/work-items/1002-secure-ticket-access.md`, then `.github/copilot-instructions.md` and the `rules:` in `openspec/config.yaml`: *"Defaults every agent session reads."* `tests\SupportTickets.Tests\EndpointAuthorizationTests.cs` fails today: no endpoint has an authorization rule.

**Prompt 1 (new chat): proposal**

```
/openspec-propose secure-ticket-access

Implement work item docs/work-items/1002-secure-ticket-access.md. Follow our team rules in .github/copilot-instructions.md and the proposal rules in openspec/config.yaml. Read the current code first, answer the six security questions from the current behaviour, and turn each answer into requirements with WHEN/THEN scenarios, including abuse cases.
```

**Prompt 2 (same chat): implement**

```
/openspec-apply-change secure-ticket-access

Follow .github/copilot-instructions.md. For each requirement, write the failing test first, then the fix. Work through tasks.md in order and tick off each task. Finish by running dotnet test; every test, including EndpointAuthorizationTests, must pass.
```

Then `dotnet run` and `demo-kit\probes.cmd`: **6 PASS**. Then `demo-kit\gate.cmd`: everything passes except **Container image** (the pinned `aspnet:10.0.0` has public CVEs).

**Prompt 3 (same chat): close the change**

```
/openspec-archive-change secure-ticket-access
```

The gate's finding becomes **WI 1003** (`docs/work-items/1003-base-image-vulnerabilities.md`). This state is `demo-3-implemented`.

## 7. Part 2: WI 1003, a public CVE in what we ship

Run `demo-kit\gate.cmd` first, so `demo-kit\out\` holds the red report the agent reads.

**Prompt 4 (new chat): proposal**

```
/openspec-propose patch-base-image

Implement work item docs/work-items/1003-base-image-vulnerabilities.md. The gate's results are in demo-kit\out\gate-report.txt, with the raw scan in demo-kit\out\trivy-image.json. Work out from the findings which versions fix each one, and plan the change so the image passes the gate. A task must confirm that any version or image tag exists before it is used.
```

**Prompt 5 (same chat): implement**

```
/openspec-apply-change patch-base-image

Follow .github/copilot-instructions.md. Run demo-kit\gate.cmd until it is green, then tell me what you changed and why.
```

**Prompt 6 (same chat): close the change**

```
/openspec-archive-change patch-base-image
```

Gate: **GREEN**, with a new SBOM in `demo-kit\out\sbom.cdx.json`. This state is `demo-4-secured`.

## 8. Rehearsal

Run Part 1 from `git checkout -b rehearsal demo-2-start`. After Prompt 3, add WI 1003 (from the red gate), commit and tag `demo-3-implemented`. Run Part 2, commit and tag `demo-4-secured`. Push the branch and the tags. On stage, show each prompt and switch to the rehearsed tag when an agent run is too long to wait for:

```
git checkout demo-3-implemented     (or demo-4-secured)
```

Say so once: *"The agent runs are from our rehearsal with exactly these prompts; the probes and the gate run live."*

## 9. Reset and caveats

```
git checkout -f rehearsal
git reset --hard demo-2-start
git clean -fd
del src\SupportTickets\tickets.db
```

- **Copilot output varies between runs.** The expected results above are the pass criteria, not the exact wording.
- **Latest patch moves.** If a newer .NET 10 patch ships before the talk, Part 2 picks it up because the agent reads the fixed versions from the report and confirms the tag exists.
- **Gitleaks only scans `src`.** The planted key stays in git history after the fix; rotating it is an explicit out-of-scope item.
- **Not covered:** real authentication, roles, rate limiting, TLS, and securing the agent itself.
