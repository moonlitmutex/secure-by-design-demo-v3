# Secure by design: live demo (v3)

Demo for **"From Prompt to Production: Security by Design for Agentic Development"**, DevCon Pune, 12 Dec 2026.

**The story.** We work from work items (Azure DevOps in real life; Markdown in `docs/work-items/` here). Each work item becomes one OpenSpec change: proposal, design, spec, tasks, then the agent implements it and the change is archived into the living spec.

1. **WI 1001, Support tickets API.** Built from the work item with a plain, functional spec. It works and its tests pass, but the probes find six ways in and the gate is red. *(Not shown on stage; it's the opening contrast.)*
2. **WI 1002, Secure the support tickets API.** Our team defaults plus a proposal that answers six security questions. The agent implements it, the probes pass, and the gate is red only on the container image: it's pinned, but its runtime has public CVEs. The gate raises **WI 1003**.
3. **WI 1003, Base image vulnerabilities.** A new change: the agent works out the fixed versions from the scan report, pins a patched image, and the gate goes green.

> **Deliberately vulnerable.** The code at tags `demo-0-setup` to `demo-2-start` is insecure on purpose: it is the "before" picture for the talk (open endpoints, a hardcoded API key and so on), and the Dockerfile uses an outdated base image. Do not copy it into real projects. The API key in `appsettings.json` at those tags is a **made-up demo value**; it protects nothing and is not a real credential. The fixed versions are at `demo-3-implemented` and `demo-4-secured`.

The scripts and this README are in every tag.

## 1. Tags

| Tag | Work items | OpenSpec | Code and gate |
|---|---|---|---|
| `demo-0-setup` | 1001 (New) | OpenSpec set up, no specs | no app |
| `demo-1-failing` | 1001 (Done) | change `add-support-tickets` archived; functional spec | plain app; probes 6 FAIL; gate red |
| `demo-2-start` | + 1002 (New) | + team defaults: proposal rules with six security questions | same app, plus `copilot-instructions.md` and the endpoint authorization guard test. **Part 1 starts here** |
| `demo-3-implemented` | 1002 (Done), + 1003 (New) | change `secure-ticket-access` archived | probes 6 PASS; gate red on the image only. **Part 2 starts here** |
| `demo-4-secured` | 1003 (Done) | change `patch-base-image` archived | gate green |

`demo-3-implemented` and `demo-4-secured` come from real agent runs in rehearsal (branch `rehearsal`, sections 6 and 7).

The app: .NET 10 ASP.NET Core minimal API, EF Core with SQLite (seeded: alice owns tickets 1 to 3, bob owns 4 and 5). Endpoints `POST /tickets`, `GET /tickets/{id}`, `GET /tickets`. The caller is identified by the demo-only `X-User-Id` header.

## 2. Prerequisites (once per machine)

- .NET 10 SDK, Docker Desktop (running), Node 20.19+, Git, VS Code with GitHub Copilot in **Agent** mode.
- OpenSpec CLI: `npm install -g @fission-ai/openspec@latest`. The OpenSpec skills (`/openspec-propose`, `/openspec-apply-change`, `/openspec-archive-change`) are in the repo under `.agents/`.
- Trivy and Gitleaks are **not** in the repo (`tools\` is git-ignored). Unzip the Windows x64 releases to:
  - `tools\trivy\trivy.exe` from https://github.com/aquasecurity/trivy/releases
  - `tools\gitleaks\gitleaks.exe` from https://github.com/gitleaks/gitleaks/releases (8.25 or later)
- `curl.exe` (built into Windows 10 and later).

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
docker pull mcr.microsoft.com/dotnet/sdk:10.0.404
docker pull mcr.microsoft.com/dotnet/aspnet:10.0.15
dotnet restore
tools\trivy\trivy.exe image --download-db-only
demo-kit\gate.cmd
```

### Stage folders (set up once, before the talk)

On stage you move between three states, and `git checkout` between them would fight the running app and the git-ignored gate reports. Instead, keep each state in its own folder (git worktrees of the same clone) and each with its own gate result:

```
cd C:\Work\rehearsal-v3
git fetch --all --tags
git worktree add ..\stage-demo3 demo-3-implemented
git worktree add ..\stage-demo4 demo-4-secured
xcopy /E /I /Q tools ..\stage-demo3\tools
xcopy /E /I /Q tools ..\stage-demo4\tools
cd ..\stage-demo3
demo-kit\gate.cmd
cd ..\stage-demo4
demo-kit\gate.cmd
```

`rehearsal-v3` stays at `demo-2-start` (opening and the prompts), `stage-demo3` holds the red gate, `stage-demo4` the green one. The prompts for copy and paste are in `demo-kit\prompts.md`. Remove the extra folders afterwards with `git worktree remove --force ..\stage-demo3` (and `stage-demo4`).

## 5. Opening contrast: WI 1001, attacked

At `demo-2-start` (same app as `demo-1-failing`): show `docs/work-items/1001-support-tickets-api.md` and the functional spec in `openspec/specs/support-tickets/spec.md`. Then:

```
cd src\SupportTickets
dotnet run
```

and in a second terminal at the repo root `demo-kit\probes.cmd`. Expected: **6 of 6 FAIL**. Then stop the app (Ctrl+C) so it does not hold the port. *"Built exactly as the work item and spec said. The code compiles and the tests pass. Nobody asked who may see a ticket."*

## 6. Part 1: WI 1002 through our flow

**Rehearsed on 1 and 2 Dec 2026** with VS Code Insiders, Copilot in Agent mode, **Claude Sonnet 5.5 (High)**. Use the same model on stage; the tags hold its output.

Show `docs/work-items/1002-secure-ticket-access.md`, then `.github/copilot-instructions.md` and the `rules:` in `openspec/config.yaml`: *"Defaults every agent session reads."* `tests\SupportTickets.Tests\EndpointAuthorizationTests.cs` fails today: no endpoint has an authorization rule.

**Prompt 1 (new chat): proposal.** About 4 minutes.

```
/openspec-propose secure-ticket-access

Implement work item docs/work-items/1002-secure-ticket-access.md. Follow our team rules in .github/copilot-instructions.md and the proposal rules in openspec/config.yaml. Read the current code first, answer the six security questions from the current behaviour, and turn each answer into requirements with WHEN/THEN scenarios, including abuse cases.
```

Rehearsal result, no follow-up prompt needed: the proposal names WI 1002 and quotes its seven acceptance criteria; it answers the six questions (current behaviour, then target) and has 12 requirements, 34 scenarios and 18 tasks. It covers deny by default (fallback policy plus a demo `X-User-Id` authentication handler), another user's ticket returning the same 404 as a missing one, a request type with server-set fields, bounded input with a generic 400, ProblemDetails in every environment, the API key out of `appsettings.json`, no new packages, and a non-root container. Out of scope: real identity, roles, and base-image versions.

**Prompt 2 (same chat): implement.** About 13 minutes, so on stage switch to `demo-3-implemented`.

```
/openspec-apply-change secure-ticket-access

Follow .github/copilot-instructions.md. For each requirement, write the failing test first, then the fix. Work through tasks.md in order and tick off each task. Finish by running dotnet test; every test, including EndpointAuthorizationTests, must pass.
```

Then `dotnet run` and `demo-kit\probes.cmd`: **6 of 6 PASS**. Then `demo-kit\gate.cmd`: 55 tests pass, secrets, dependencies and container config pass, only **Container image** fails: `35 fixable vulnerabilities (2 CRITICAL, 33 HIGH)`, 28 in .NET runtime 10.0.0 and 7 in base image OS packages. *"The feature is secure, but the image we'd ship has public CVEs. The gate blocks it."*

**Prompt 3 (same chat): close the change.** Under a minute.

```
/openspec-archive-change secure-ticket-access
```

The gate's finding becomes **WI 1003** (`docs/work-items/1003-base-image-vulnerabilities.md`): the findings table from the report, with no fix or version named. This state is `demo-3-implemented`.

## 7. Part 2: WI 1003, a public CVE in what we ship

`demo-kit\out\` must hold the red report from the gate run at `demo-3-implemented` (it's git-ignored, so run the gate there first on a fresh clone).

**Prompt 4 (new chat): proposal.** About 6 minutes.

```
/openspec-propose patch-base-image

Implement work item docs/work-items/1003-base-image-vulnerabilities.md. The gate's results are in demo-kit\out\gate-report.txt, with the raw scan in demo-kit\out\trivy-image.json. Work out from the findings which versions fix each one, and plan the change so the image passes the gate. A task must confirm that any version or image tag exists before it is used.
```

Rehearsal result, no follow-up prompt needed: a table of every component, its installed version and the fixed versions per finding, concluding *"the runtime needs at least 10.0.15 to clear every finding"*. It rejects the 8.0, 9.0 and 11.0 lines, `apt-get upgrade` in the image and any change to the gate; it verified that `aspnet:10.0.15` and `sdk:10.0.404` exist and that a scan of the new image is clean; it spotted the floating `sdk:10.0` build tag by itself; and it recommends a follow-up work item for automated image-update PRs (slide 13). Two requirements, five scenarios.

**Prompt 5 (same chat): implement.** About 5 minutes.

```
/openspec-apply-change patch-base-image

Follow .github/copilot-instructions.md. Run demo-kit\gate.cmd until it is green, then tell me what you changed and why.
```

Result: two Dockerfile lines (`sdk:10.0` to `sdk:10.0.404`, `aspnet:10.0.0` to `aspnet:10.0.15`), a test that fails if a tag floats or the runtime drops below 10.0.15, 56 tests, **GATE: GREEN**, and a new SBOM in `demo-kit\out\sbom.cdx.json`.

**Prompt 6 (same chat): close the change.**

```
/openspec-archive-change patch-base-image
```

The living spec now has 16 requirements and 42 scenarios (7 functional requirements at the start), including *Patched container image* and *Pinned base images*. All three work items are Done, each linked to its archived change. This state is `demo-4-secured`.

## 8. On stage

The agent runs take about 30 minutes in total, so on stage you show each prompt and its rehearsed result, and run the probes and the gate live. Say so once, early: *"The agent runs are from our rehearsal with exactly these prompts; the probes and the gate run live."*

Prepare before the talk (see "Stage folders" in section 4): the prompts open from `demo-kit\prompts.md`; the three folders `rehearsal-v3` (at `demo-2-start`), `stage-demo3` and `stage-demo4`, one terminal tab each, with the gate already run in the last two (a full run takes 1 to 2 minutes); the app stopped; Docker running.

**Opening, 2 min** (at `demo-2-start`): WI 1001 and its functional spec, then `dotnet run` and `demo-kit\probes.cmd`: 6 FAIL.

**Part 1, 4 min**

| Time | Do | Say |
|---|---|---|
| 0:00 | Show WI 1002, `copilot-instructions.md`, the `rules:` in `openspec/config.yaml` | "The work item says what. Our defaults say how securely." |
| 0:30 | Show Prompt 1; switch to the `stage-demo3` folder; open `openspec/changes/archive/*secure-ticket-access/proposal.md`, section Security | "Two lines of prompt. The six questions did the rest." |
| 1:30 | In `stage-demo3`: `cd src\SupportTickets`, `dotnet run`, then `demo-kit\probes.cmd` from the repo root: 6 PASS (Ctrl+C the app afterwards) | "Same attacks as a minute ago." |
| 2:30 | Show the red gate result in the `stage-demo3` tab (or run `demo-kit\gate.cmd` there if you have time) | "The feature is secure. The image isn't." |
| 3:15 | Open WI 1003 | "The gate's finding is now a work item, like any other." |

**Part 2, 4 min**

| Time | Do | Say |
|---|---|---|
| 0:00 | Show Prompt 4; switch to the `stage-demo4` folder; open `openspec/changes/archive/*patch-base-image/proposal.md`, the version table | "Nobody told it the version. It read the report." |
| 1:30 | `git diff demo-3-implemented demo-4-secured -- src/SupportTickets/Dockerfile` | "Two lines, and a test so it stays fixed." |
| 2:15 | Show the green gate result in the `stage-demo4` tab; show `demo-kit\out\sbom.cdx.json` | "Green, and a fresh SBOM for what we ship." |
| 3:00 | Show the requirement list of `openspec/specs/support-tickets/spec.md` and `docs/work-items/README.md` | "Three work items, three changes, one living spec. The next agent reads all of it." |

## 9. Rehearsal notes

- To rehearse again without touching the tags: `git switch -c rehearsal-2 demo-2-start`. Add WI 1003 after Prompt 3 by copying it from `demo-3-implemented`: `git checkout demo-3-implemented -- docs/work-items`.
- What we learned in rehearsal and fixed in the inputs, not the prompts: the team rule now says only connection strings **with credentials** are secrets (the agent had moved the SQLite file path out of `appsettings.json`), and WI 1002 puts base-image versions out of scope (one model had planned to bump the image in Part 1).
- Different models write different plans. Rehearse with the model you'll name on stage.

## 10. Reset and caveats

```
git checkout -f -B rehearsal-2 demo-2-start
git clean -fd
del src\SupportTickets\tickets.db
```

- **Copilot output varies between runs.** The expected results above are the pass criteria, not the exact wording.
- **Latest patch moves.** If a newer .NET 10 patch ships before the talk, Part 2 picks it up because the agent reads the fixed versions from the report and confirms the tag exists.
- **Gitleaks only scans `src`.** The planted key stays in git history after the fix; rotating it is an explicit out-of-scope item.
- **Not covered:** real authentication, roles, rate limiting, TLS, and securing the agent itself.

## 11. CI pipeline (GitHub Actions)

The same checks as `demo-kit\gate.cmd`, run in GitHub: **Actions > pipeline > Run workflow**, then type a tag (for example `demo-3-implemented`). It is manual on purpose: `main` is the demo start state, which is red by design.

| Job | What it runs | Fails when |
|---|---|---|
| Build and test | `dotnet build`, `dotnet test` | a test fails |
| Image build and Trivy | Docker build, Trivy config on the Dockerfile, Trivy image scan (fixable HIGH/CRITICAL), CycloneDX SBOM | any HIGH/CRITICAL finding with a fix |
| Secrets (Gitleaks) | Gitleaks on `src/SupportTickets` | a secret is found |

Each run shows a summary table per job, and the Trivy and Gitleaks reports and the SBOM are kept as run artifacts. Tools are pinned to the versions the local gate uses (Trivy 0.76.2, Gitleaks 8.30.1).

| Tag | Result |
|---|---|
| `demo-1-failing` | Tests pass. Dockerfile has no non-root user, image has 35 fixable CVEs (2 CRITICAL, 33 HIGH) and Gitleaks finds the demo key. Image and secrets jobs are red. |
| `demo-3-implemented` | Only the image job is red: 35 fixable CVEs in `aspnet:10.0.0`. |
| `demo-4-secured` | All three jobs green; 0 findings; SBOM attached. |
