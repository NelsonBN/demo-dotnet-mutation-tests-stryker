# Demo .NET Mutation Tests with Stryker

## Goal and requirements

**Goal:** show how to run [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) mutation tests in CI/CD: only the differences on each PR (fast), the full solution every week (complete).

| # | Requirement | Status |
|---|---|---|
| 1 | Per PR: mutate only the changed code | ✅ PR workflow |
| 2 | Weekly: full mutation run | ✅ Weekly workflow |
| 3 | Support solutions with multiple projects | ✅ `.slnx` with 4 source + 3 test projects |
| 4 | Mutation report with the results | ✅ HTML/JSON reports + SonarCloud |
| 5 | Document the changes made: all variations tried and the pitfalls found | ✅ see [Decision](#decision---mutate-instead-of---since), [Why --since did not work](#why---since-did-not-work) and [Other Stryker.NET gotchas](#other-strykernet-gotchas) and [xUnit v3 + MTP](#xunit-v3--mtp-with-stryker-step-by-step-results) |

Demo of mutation testing with [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) on a multi-project .NET 10 solution, with two GitHub Actions workflows:

- **Pull requests**: mutation tests only for the code changed in the PR (fast feedback).
- **Weekly**: mutation tests for the whole solution (complete picture).

Both workflows are prepared to publish the results to SonarCloud.

This README also documents **why the PR workflow does not use Stryker's built-in `--since` option**, what went wrong with it, and other pitfalls found while setting this up, so the same approach can be reused in other projects.


## Solution structure

| Project | Path | Tested by |
|---|---|---|
| Domain | `src/Demo.Domain` | `tests/Demo.Domain.Tests` (unit tests) |
| Application | `src/Demo.Application` | `tests/Demo.Application.Tests` (unit tests with NSubstitute) |
| Infrastructure | `src/Demo.Infrastructure` | no dedicated test project, only indirectly by `tests/Demo.Api.Tests` |
| Api | `src/Demo.Api` | `tests/Demo.Api.Tests` (integration tests: `WebApplicationFactory` + Testcontainers MySQL) |

- The solution file is [demo-dotnet-mutation-tests-stryker.slnx](demo-dotnet-mutation-tests-stryker.slnx) and the SDK is pinned in [global.json](global.json).
- The tests use **xUnit v2 + VSTest**. xUnit v3 on Microsoft Testing Platform (MTP) also works with Stryker, but with conditions, see [xUnit v3 + MTP with Stryker](#xunit-v3--mtp-with-stryker-step-by-step-results).
- `Demo.Api.Tests` starts a MySQL container through Testcontainers, so **Docker must be running**, locally and in CI (`ubuntu-latest` runners have Docker).
- Stryker is a local .NET tool pinned in [.config/dotnet-tools.json](.config/dotnet-tools.json).


## Running mutation tests locally

Prerequisites: the .NET SDK from [global.json](global.json) and Docker.

Full solution, same as the weekly workflow, with [mutation-tests.bat](mutation-tests.bat):

```bat
dotnet tool restore
dotnet restore demo-dotnet-mutation-tests-stryker.slnx
dotnet build demo-dotnet-mutation-tests-stryker.slnx --no-restore
dotnet stryker --solution demo-dotnet-mutation-tests-stryker.slnx --reporter json --reporter cleartext --reporter html -O StrykerOutput/
```

The HTML report is written to `StrykerOutput/reports/mutation-report.html`.

Only the changed code, same as the PR workflow (Git Bash, Linux or macOS):

```bash
bash .github/scripts/detect-mutation-targets.sh origin/main /tmp/mutate-files.txt

mutate_args=()
while IFS= read -r glob; do mutate_args+=(--mutate "$glob"); done < /tmp/mutate-files.txt

# Never call Stryker with an empty list: no --mutate means "mutate everything"
if [ ${#mutate_args[@]} -gt 0 ]; then
  dotnet stryker --solution demo-dotnet-mutation-tests-stryker.slnx "${mutate_args[@]}"
fi
```


## CI workflows

| | PR workflow | Weekly workflow |
|---|---|---|
| File | [sonarcloud-and-mutations-pr.yml](.github/workflows/sonarcloud-and-mutations-pr.yml) | [sonarcloud-and-mutations-weekly.yml](.github/workflows/sonarcloud-and-mutations-weekly.yml) |
| Trigger | `pull_request` to `main` (opened, reopened, edited, synchronize) | `schedule: '0 20 * * 0'` (Sunday 20:00 **UTC**) and `workflow_dispatch` |
| Mutated code | files changed in the PR + files under test by changed tests | the whole solution |
| Stryker command | `dotnet stryker --solution <slnx> --mutate <glob> ...` | `dotnet stryker --solution <slnx>` |
| Concurrency | one run per PR, older runs are cancelled | n/a |

PR workflow, main steps:

1. Checkout with `fetch-depth: 0` and fetch the PR base branch (needed for `git diff`).
2. **Detect mutation targets** with [.github/scripts/detect-mutation-targets.sh](.github/scripts/detect-mutation-targets.sh). The list, with the reason for each target, is written to the job summary and the step sets the output `has_changes`.
3. **Run Stryker** with one `--mutate` per target, only when `has_changes == 'true'`.
4. Convert the report for SonarCloud and publish the Stryker markdown report to the job summary.
5. When there is nothing to mutate, Stryker is skipped and the summary says so.

### SonarCloud integration

- Stryker's `mutation-report.json` is converted by [tests/mutation-report-to-sonar.jq](tests/mutation-report-to-sonar.jq) into SonarQube's [generic external issues format](https://docs.sonarsource.com/sonarqube-cloud/analyzing-source-code/importing-external-issues/generic-issue-data/) (rules `MutantSurvived` and `MutantNoCoverage`) and passed with `sonar.externalIssuesReportPaths`.
- Code coverage comes from `dotnet-coverage collect "dotnet test ..." -f xml` (`sonar.cs.vscoveragexml.reportsPaths`) and test results from `.trx` files (`sonar.vstest.reportsPaths`).
- The PR workflow adds `sonar.pullrequest.*` for PR decoration, and only passes the mutation report when Stryker actually ran.
- **Currently the "Build and analyze" (SonarCloud) and "Add Stryker Report in PR Comment" steps are commented out.** Uncomment them and configure the secrets below to enable them.

| Secret / variable | Used for |
|---|---|
| `SONAR_TOKEN` (secret) | SonarCloud authentication |
| `SONAR_PROJECT_KEY` (secret) | SonarCloud project key |
| `SONAR_ORGANIZATION` (workflow `env`) | SonarCloud organization |
| `STRYKER_API_KEY` (secret) | only if the Stryker Dashboard reporter (`--reporter dashboard --dashboard-api-key`) is re-enabled for the badge in the PR comment |


## Decision: --mutate instead of --since

### Context

The goal of the PR workflow is to speed up mutation testing by only testing new or modified code. Stryker.NET has an option for exactly that, [`--since:<committish>`](https://stryker-mutator.io/docs/stryker-net/configuration/#since-flag-committish), so the first version of the workflow used:

```bash
dotnet stryker --solution demo-dotnet-mutation-tests-stryker.slnx --since:origin/main ...
```

On PR #3 (4 source files and 3 test files changed) it still mutated the whole solution, including files that were not touched, and took 10m51s.

### Decision

The PR workflow computes the mutation targets itself from

```bash
git diff --name-only --diff-filter=AMR origin/<base>...HEAD
```

in [.github/scripts/detect-mutation-targets.sh](.github/scripts/detect-mutation-targets.sh), and passes each target to Stryker as [`--mutate "<glob>"`](https://stryker-mutator.io/docs/stryker-net/configuration/#mutate-glob). `--since` is not used.

### Why

- In `--solution` mode `--since` classifies **every changed file as a test file**, so it can't tell source changes from test changes ([Problem 1](#problem-1-solution-mode-classifies-every-file-as-a-test-file)).
- `--since` diffs against the **working directory, including untracked files**, so anything a CI step writes into the checkout counts as a change ([Problem 2](#problem-2-the-diff-includes-untracked-files-in-the-workspace)).
- Even when it works as designed, a changed test re-tests **every mutant that test covers**, and an integration test covers most of the application ([Problem 3](#problem-3-by-design-a-changed-test-re-tests-everything-it-covers)).
- With `--mutate` the behaviour is deterministic: we decide exactly which files are mutated and the list is visible in the job summary.

### Consequences

- (+) Only relevant mutants are tested. PR #3 measured locally: 38 mutants tested and 42 "Removed by mutate filter", against 68 tested with `--since`.
- (+) A changed test still triggers mutation tests for the code it tests.
- (-) The test to source mapping relies on naming conventions, with a safe fallback (the whole project) when it can't find a match.
- (-) The granularity is per file: adding 7 lines to `ProductsEndpoints.cs` mutates the whole file. Stryker supports spans (`File.cs{10..100}`), so line-level targeting is a possible future improvement.
- (-) Stryker still builds the solution and runs the initial test run of every test project (including Testcontainers), a fixed overhead of about 3.5 minutes in CI.
- (-) An empty target list must never reach Stryker, because no `--mutate` means "mutate everything". The workflow skips Stryker in that case.
- The PR report only contains the targeted files. The full picture comes from the weekly workflow.


## Why --since did not work

Based on Stryker.NET 5.0.0 source code (links in [References](#references)).

### How --since works internally

1. `GitDiffProvider.ScanDiff()` compares the tree of the target commit with the **working directory** (LibGit2Sharp `Diff.Compare<Patch>(commit.Tree, DiffTargets.WorkingDirectory)`).
2. Each changed file goes to `ChangedTestFiles` if its path starts with one of the test project paths, otherwise to `ChangedSourceFiles`. The test project paths are `options.TestProjects` (`-tp`) and, **when that list is empty, `options.ProjectPath`**.
3. `SinceMutantFilter` then decides, for each source file:
   - if any "changed test file" is **not** a `.cs` file: **all mutants are tested** (`Non-CSharp files in test project were changed`);
   - else, if the file is in `ChangedSourceFiles`: all mutants of that file are tested;
   - else its mutants are ignored, **but** if any changed test file is a `.cs` file, every mutant covered by a test living in a changed test file (or by a test whose source file is unknown) is tested again (`One or more covering tests changed`).

### Problem 1: solution mode classifies every file as a test file

With `--solution` and no `-tp`, `TestProjects` is empty and `ProjectPath` is the directory Stryker was started from, which is the repository root. Every changed file starts with that path, so **every changed file, including `src/**/*.cs`, becomes a "changed test file"** and `ChangedSourceFiles` is always empty. From the PR #3 job log:

```text
Changed test file /home/runner/work/demo-dotnet-mutation-tests-stryker/demo-dotnet-mutation-tests-stryker/src/Demo.Api/ProductsEndpoints.cs
Changed test file /home/runner/work/demo-dotnet-mutation-tests-stryker/demo-dotnet-mutation-tests-stryker/src/Demo.Domain/Product.cs
```

[`since.ignore-changes-in`](https://stryker-mutator.io/docs/stryker-net/configuration/#sinceignore-changes-in-string) can't fix this: it only removes files from the lists, it doesn't change how they are classified.

### Problem 2: the diff includes untracked files in the workspace

Because the diff is against the working directory, untracked (and not git-ignored) files are changes too. The workflow installs `dotnet-sonarscanner` and `dotnet-coverage` into `./.sonar/scanner` **before** running Stryker (see [Tool install/restore problem](#tool-installrestore-problem)). That added 125 "changed" files, most of them not `.cs`, which combined with Problem 1 triggered the "non-C# test file changed, test everything" rule:

```text
132 files changed
Changed test file .../.sonar/scanner/.store/dotnet-coverage/18.11.2/dotnet-coverage/18.11.2/tools/net8.0/any/Microsoft.CodeCoverage.Core.dll
Changed test file .../.sonar/scanner/.store/dotnet-sonarscanner/11.3.0/dotnet-sonarscanner/11.3.0/dotnet-sonarscanner.nuspec
...
68    mutants will be tested because: Non-CSharp files in test project were changed
```

### Problem 3: by design, a changed test re-tests everything it covers

Even with Problems 1 and 2 fixed, the rule "a changed test re-tests every mutant it covers" is too broad here. PR #3 changed `ProductTest.cs` and added an integration test. An integration test through `WebApplicationFactory` executes `Program`, the DI setup, the endpoints and the repository, so most of the solution would be re-tested anyway. What we want is: a changed test mutates the **code under test**.

### Evidence from PR #3

- Changed in the PR: `src/Demo.Api/ProductsEndpoints.cs`, `src/Demo.Application/Setup.cs`, `src/Demo.Application/UseCases/GetLowStockProductsUseCase.cs`, `src/Demo.Domain/Product.cs` and 3 test files.
- Mutated anyway, although unchanged: `Program.cs`, `ProductsRepository.cs`, Infrastructure `Setup.cs`, `AddProductUseCase.cs`, `DeleteProductCommand.cs`, `GetProductsQuery.cs`, `UpdateProductCommand.cs`.
- Timings: analysis + build + initial test runs about 2m20s, coverage capture about 1m15s, mutant runs about 7m20s, 10m51s in total.


## --since vs --mutate

| | `--since:<committish>` | own `git diff` + `--mutate "<glob>"` (chosen) |
|---|---|---|
| Who decides what changed | Stryker (LibGit2Sharp) | the workflow (`git diff`) |
| Compared against | target commit vs **working directory** (includes untracked, non-ignored files) | target commit vs `HEAD` (commits only) |
| `--solution` mode | broken: every file is a "test file" | works: the glob is matched against the full and the relative path |
| Changed source file | all mutants of that file | all mutants of that file |
| Changed test file | all mutants covered by that test (from coverage data) | all mutants of the file declaring the type under test (found by name) |
| Changed non-`.cs` file in a test project | all mutants of the project | ignored |
| Granularity | file | file (spans like `File.cs{10..100}` are possible) |
| Report | only changed mutants get a result | only targeted files get a result |
| Main pitfall | silently tests everything | an empty target list mutates everything, so it must be guarded |
| Configuration | CLI `--since`, config `since.target`, `since.ignore-changes-in` | CLI `-m` / `--mutate` (repeatable), config `mutate` |

Neither gives a full report on a PR. Stryker's [`--with-baseline`](https://stryker-mutator.io/docs/stryker-net/configuration/#with-baseline-flag-committish) merges the partial run with a stored baseline, but it implies `--since` and inherits the same diff problems.


## How mutation targets are detected

```mermaid
flowchart TD
    A["git diff --name-only --diff-filter=AMR origin/base...HEAD -- '*.cs'"] --> P["project = nearest parent folder with a .csproj"]
    P --> B{"project type"}
    B -->|"no project"| X["ignored"]
    B -->|"source project"| C["target: the file itself"]
    B -->|"test project"| E["source projects = its non-test ProjectReference items"]
    E --> F["candidate names: file name without Tests/Test suffix, then parent folder names"]
    F --> G{"type with that name declared in the source projects?"}
    G -->|"yes"| H["target: file(s) declaring the type"]
    G -->|"no candidate matches"| I["target: every .cs file of the referenced source projects"]
    C --> J["deduplicate, one --mutate glob per line"]
    H --> J
    I --> J
    J --> K{"any targets?"}
    K -->|"yes"| L["dotnet stryker --solution ... --mutate glob ..."]
    K -->|"no"| M["skip Stryker"]
```

Rules implemented by [.github/scripts/detect-mutation-targets.sh](.github/scripts/detect-mutation-targets.sh). They don't depend on the folder layout: `src/` + `tests/` (this repository) and flat layouts with every project at the repository root (`Payments.Core`, `Payments.Core.Tests`, ...) both work.

- Only added, modified and renamed `.cs` files are considered (`--diff-filter=AMR`). Deleted files have nothing left to mutate.
- Each file belongs to the **nearest parent folder containing a `.csproj`**. Files outside any project (e.g. a `build.cs` script at the root) are ignored.
- A project is a **test project** when any of these is true:
  - its folder name or `.csproj` name has a `Test`/`Tests` segment: `Demo.Domain.Tests`, `Payments.Core.UnitTests`, `Payments.IntegrationTests`, `Payments.Tests.Shared`;
  - its `.csproj` sets `<IsTestProject>true</IsTestProject>`;
  - its `.csproj` references `Microsoft.NET.Test.Sdk`.

  Every other project is a **source project**.
- File in a source project: the file itself becomes the target `**/<path>`.
- File in a test project:
  1. The source projects are the `<ProjectReference>` items of the test `.csproj` that are not test projects themselves (shared test helpers are skipped).
  2. Candidate type names, in order: the file name without the `Tests` or `Test` suffix, then the parent folder names from the nearest to the farthest (inside the test project).
  3. The first candidate declared as `class`, `record`, `struct` or `interface` in those source projects wins, and the file(s) declaring it become the targets.
  4. If no candidate matches, every `.cs` file of the referenced source projects is targeted (`**/<Project>/**/*.cs`). Slower, but a test change never goes untested.
- Everything else is ignored: `.github/`, docs, `.csproj` files (e.g. Dependabot bumps), SQL seed data, etc.

Examples, all verified against this repository:

| Changed file | Mutation target | Why |
|---|---|---|
| `src/Demo.Infrastructure/ProductsRepository.cs` | `**/src/Demo.Infrastructure/ProductsRepository.cs` | source file |
| `tests/Demo.Domain.Tests/ProductTest.cs` | `**/src/Demo.Domain/Product.cs` | type `Product` |
| `tests/Demo.Application.Tests/UseCases/UpdateProductUseCaseTests.cs` | `**/src/Demo.Application/UseCases/UpdateProductCommand.cs` | type `UpdateProductUseCase` is declared in `UpdateProductCommand.cs` |
| `tests/Demo.Application.Tests/UseCases/GetProductUseCaseTests.cs` | `**/src/Demo.Application/UseCases/GetProductsQuery.cs` | record `GetProductUseCase` |
| `tests/Demo.Api.Tests/ProductsEndpoints/GetProductTests.cs` | `**/src/Demo.Api/ProductsEndpoints.cs` | no type `GetProduct`, parent folder `ProductsEndpoints` matches |
| `tests/Demo.Api.Tests/IntegrationTestsFactory.cs` | `**/src/Demo.Api/**/*.cs` | no match, whole project |
| `tests/Demo.Api.Tests/Api.Tests.csproj` | none | not a `.cs` file |

The same rules on a flat layout (verified with a throwaway repository):

| Changed file | Mutation target | Why |
|---|---|---|
| `Payments.Core/Services/PaymentService.cs` | `**/Payments.Core/Services/PaymentService.cs` | source project |
| `Payments.Core.Tests/Services/PaymentServiceTests.cs` | `**/Payments.Core/Services/PaymentService.cs` | type `PaymentService` |
| `Payments.Worker.Tests/Jobs/ReconcileJobTests.cs` | `**/Payments.Worker/ReconcileJob.cs` | type `ReconcileJob` |
| `Payments.Core.Tests/Helpers.cs` | `**/Payments.Core/**/*.cs` and `**/Payments.Common/**/*.cs` | no match, every referenced source project |
| `Payments.Tests.Shared/Fixture.cs` | none | test helper project that references no source project |
| `build.cs` (repository root, no `.csproj`) | none | not part of a project |

Output for PR #3, as shown in the job summary:

```text
- `**/src/Demo.Api/ProductsEndpoints.cs` (changed `src/Demo.Api/ProductsEndpoints.cs`; test `tests/Demo.Api.Tests/ProductsEndpoints/GetLowStockProductsTests.cs` -> type `ProductsEndpoints`)
- `**/src/Demo.Application/Setup.cs` (changed `src/Demo.Application/Setup.cs`)
- `**/src/Demo.Application/UseCases/GetLowStockProductsUseCase.cs` (changed `...`; test `tests/Demo.Application.Tests/UseCases/GetLowStockProductsUseCaseTests.cs` -> type `GetLowStockProductsUseCase`)
- `**/src/Demo.Domain/Product.cs` (changed `src/Demo.Domain/Product.cs`; test `tests/Demo.Domain.Tests/ProductTest.cs` -> type `Product`)
```

Limitations:

- Tests must follow `<Type>Tests.cs`, `<Type>Test.cs`, or live in a folder named after the type. Otherwise the fallback mutates the whole project.
- Only source projects **directly** referenced by the test project are searched. `Demo.Api.Tests` only references `Demo.Api`, so a change in an integration test never targets Application or Infrastructure. Those are mutated when their own files change, and by the weekly workflow.
- A source project with a name segment ending in `Test`/`Tests` (e.g. an A/B testing feature called `Payments.AbTests`) would be classified as a test project. Rename it, or tweak `name_regex` in `is_test_project`.
- A project at the repository root (`.csproj` next to `.git`) contains every folder below it, so its fallback glob is `**/*.cs`.


## Tool install/restore problem

What both workflows do:

```yaml
- name: "Restore .NET Tools"
  run: dotnet tool restore   # dotnet-stryker, from .config/dotnet-tools.json

- name: "Cache SonarCloud scanner"
  uses: actions/cache@...
  with:
    path: ./.sonar/scanner

- name: "Install SonarCloud scanner"
  if: steps.cache-sonar-scanner.outputs.cache-hit != 'true'
  run: |
    mkdir -p ./.sonar/scanner
    dotnet tool update dotnet-sonarscanner --tool-path ./.sonar/scanner
    dotnet tool update dotnet-coverage --tool-path ./.sonar/scanner
```

### The problem

`--tool-path ./.sonar/scanner` installs the tools (or restores them from the cache) **inside the repository checkout**, and `.sonar/` is not in `.gitignore`. For git they are untracked files, and any tool that inspects the working tree sees them. Stryker's `--since` counted 125 of them (`.dll`, `.json`, `.nuspec`, `.png`, ...) as changes, and together with [Problem 1](#problem-1-solution-mode-classifies-every-file-as-a-test-file) they became "non-C# test files" that forced a full run.

The same would happen with any artifact generated inside the workspace before Stryker runs (reports, coverage files, `.trx`, ...).

`dotnet tool restore` itself was not a problem: local tools from the manifest are restored into the NuGet global packages folder (`~/.nuget/packages`), outside the repository.

### Potential fixes

Needed only if `--since` or `--with-baseline` is used again:

1. **Local tool manifest**: add `dotnet-sonarscanner` and `dotnet-coverage` to [.config/dotnet-tools.json](.config/dotnet-tools.json) (`dotnet tool install <tool>` in the repo root, without `--global`) and run them with `dotnet tool run <command>`. One `dotnet tool restore` for all tools, pinned versions that Dependabot can update, no extra cache/install steps and nothing written into the workspace.
2. **Install outside the workspace**: `--tool-path "${{ runner.temp }}/sonar-scanner"`, and cache that path instead.
3. **Ignore the folder**: add `.sonar/` to `.gitignore`. LibGit2Sharp doesn't report ignored files. Cheapest fix, but every new generated folder has to be remembered.
4. **Order the steps**: run Stryker before any step that writes into the workspace.

General rule: keep everything CI generates outside the checkout or git-ignored.

### Why it is not a problem with the current approach

- [detect-mutation-targets.sh](.github/scripts/detect-mutation-targets.sh) uses `git diff origin/<base>...HEAD`, which compares two commits and never looks at the working tree.
- Stryker without `--since` or `--with-baseline` doesn't read git at all.

So the scanner in `./.sonar/scanner` is harmless and the workflows were left as they are. **If `--since` or `--with-baseline` is reintroduced, apply one of the fixes above first.**


## Other Stryker.NET gotchas

Found while setting up this repository with Stryker.NET 5.0.0. The xUnit v3 / MTP items were validated with 5.1.0 and re-run with 5.2.0, the version pinned now (see [Re-run with Stryker.NET 5.2.0](#re-run-with-strykernet-520)).

1. **Test runner and xUnit version.** The working setup here is xUnit v2 (`xunit` 2.9.3, `Microsoft.NET.Test.Sdk`) with Stryker's default VSTest runner and `--solution`. xUnit v3 needs the MTP runner (`test-runner: mtp`, a preview feature) and a few extra steps. Everything that was tried, with the root cause of each failure, is in [xUnit v3 + MTP with Stryker](#xunit-v3--mtp-with-stryker-step-by-step-results). Short version:
   - With the default VSTest runner, xUnit v3 finds **0 tests** (or, with `xunit.v3.mtp-off`, a silent **0% score**).
   - With `test-runner: mtp` it works, but `--solution` is only usable with `"coverage-analysis": "all"` (config file only, no CLI flag). With the default `perTest` it times out and stalled with 5.1.0; with 5.2.0 it finishes but still logs `Dubious` timeouts.
2. **`--solution` must run from the folder that contains the solution file.** From another folder it fails with "No .csproj or .fsproj file found".
3. **`-o` is `--open-report`.** The output folder is `-O` / `--output` (capital O).
4. **Benign warnings.** These don't affect the results:
   - "Project X simulated build failed. Trying again with a nuget restore." and "Analysis of project X succeeded but simulated build failed; Stryker may fail later." come from Buildalyzer's dry-run build; the real build afterwards succeeds.
   - "Failed to load analyzer 'Microsoft.CodeAnalysis.Razor.Compiler'" with newer SDKs is harmless for projects without Razor.
5. **Moving tests from xUnit v3 to v2.** Replace `TestContext.Current.CancellationToken` with `CancellationToken.None`. `IAsyncLifetime` methods return `Task` instead of `ValueTask`, so a `WebApplicationFactory` fixture needs an explicit `Task IAsyncLifetime.DisposeAsync()`, because `WebApplicationFactory` already has `ValueTask DisposeAsync()`.


## xUnit v3 + MTP with Stryker: step-by-step results

Question: *why can't Stryker use Microsoft Testing Platform (MTP) with xUnit v3?* Answer: **it can**, since Stryker.NET 4.13, as a **preview** feature. What fails is every wrong combination around it. Each step below was run on this repository (Stryker.NET **5.1.0**, `xunit.v3` **4.0.3**, .NET SDK 10.0.404, Windows, Docker running) and validated before the next one. The repository itself was reverted to xUnit v2 + VSTest afterwards.

### The setting name

The Stryker option is **`test-runner`** with the value **`mtp`** (CLI `--test-runner mtp`, default `vstest`). `"runner": "Microsoft.Testing.Platform"` is not a Stryker option. In `stryker-config.json` it is **rejected**:

```text
The allowed keys for the "stryker-config" object are { ..., "test-runner", ... } but "runner" was found in the config file
```

`"runner": "Microsoft.Testing.Platform"` does exist, but in **`global.json`** (step 2), and it configures `dotnet test`, not Stryker. It is easy to mix the two up.

### Steps

| # | What was tried | Result | Cause |
|---|---|---|---|
| 1 | Baseline: xUnit v2 + VSTest, `--solution`, mutate `Domain` | 83.33%, 3m48s, 9 tests | Reference. Time is dominated by the initial test run of every test project (including Testcontainers). |
| 2 | `Demo.Domain.Tests` moved to `xunit.v3`, then `dotnet test` | **Error**: `Testing with VSTest target is no longer supported by Microsoft.Testing.Platform on .NET 10 SDK and later` | On the .NET 10 SDK `dotnet test` must be opted in to MTP mode: `"test": { "runner": "Microsoft.Testing.Platform" }` in [global.json](global.json), and the command changes to `dotnet test --project <csproj>` (the `<csproj>` positional argument no longer works). With it, 9/9 tests pass. |
| 3 | Same project, Stryker with the default VSTest runner | **61.11%** and `No test detected for project ...Domain.Tests.csproj. No cause identified.` | Stryker's VSTest runner finds no tests in the xUnit v3 project (probably because it is an MTP executable; Stryker itself says "No cause identified"). The score is not 0% most likely because the other test projects, still on xUnit v2, kill the mutants they cover (not verified). Never trust a score without checking `Number of tests found`. |
| 4 | `--test-runner mtp`, per project (`-p Domain.csproj`) | **83.33%** in 15s, 9 tests found | Works and matches the baseline. Only warning: `The Microsoft Test Platform testrunner is currently in preview`. |
| 5 | Config file `{"test-runner": "mtp"}` | 83.33%, same as step 4 | Equivalent to the CLI flag. |
| 6 | Config file with `"runner": "Microsoft.Testing.Platform"` | Stryker refuses to start (message above) | Wrong key, see [The setting name](#the-setting-name). |
| 7 | `Demo.Application.Tests` to `xunit.v3`, MTP, per project | **70.83%** in 13s, 15 tests found | Equals the VSTest baseline. No code changes needed. |
| 8 | `Demo.Api.Tests` to `xunit.v3` (Testcontainers), MTP, per project, default `coverage-analysis` (`perTest`) | 91.18% in 4m17s, but 8x `Test run timed out while capturing per-test coverage ... marking as Dubious` | Per-test coverage under MTP is only partially implemented. The timeouts are logged as `marking as Dubious`. Slower and flaky, but the score is still computed. |
| 9 | Same, `"coverage-analysis": "all"` in `stryker-config.json` | **91.18%** in 3m02s, no timeouts | Only the "is this mutant covered by any test" part of coverage is used. `coverage-analysis` has no CLI flag. |
| 10 | All 3 test projects on `xunit.v3`, `--solution`, MTP, default `perTest` | Not finished after **9 minutes** (killed) | 37 tests across 3 assemblies are captured by 6 parallel runners, `Test run timed out while capturing per-test coverage` repeats and the run stalls in the coverage phase. This is the "hang" described in the previous version of this README: a stall caused by timeouts, not a deadlock. |
| 11 | Same, `"coverage-analysis": "all"` | **Finished**: 82.56%, 8m28s | `--solution` + MTP works with `all`. |
| 12 | `xunit.v3.mtp-off` (xUnit v3 on VSTest) + `--test-runner vstest` | 9 tests found, **0.00%**: 24 mutants survived, **no error** | VSTest runs the tests, but they never see the mutated code. Still a silent failure: always check that the score is plausible. |

### Does MTP change the results?

Step 11, per project, against the xUnit v2 + VSTest report of the full solution:

| Project | xUnit v2 + VSTest | xUnit v3 + MTP (`all`) |
|---|---|---|
| Domain | 83.33% | 83.33% |
| Application | 70.83% | 70.83% |
| Infrastructure | 80.00% | 80.00% |
| Api | **52.94%** | **91.18%** |

`Demo.Api` is the only difference: 13 mutants that survive with VSTest (statement removals and string mutations in `ProductsEndpoints.cs`, e.g. line 17) are killed with MTP. Re-running VSTest with `"coverage-analysis": "all"` and `--mutate **/src/Demo.Api/**/*.cs` still gave 52.94%, so it is not the coverage mode. These endpoints are called by the integration tests, so 91.18% looks like the realistic value. The root cause on the VSTest side was **not investigated**. Treat the Api score as unreliable with VSTest in this setup until it is.

### Re-run with Stryker.NET 5.2.0

[5.2.0](https://github.com/stryker-mutator/stryker-net/releases/tag/dotnet-stryker%405.2.0) has several `mtp` fixes: false timeouts in multithreaded runs (#3917), per-test coverage relays reset when a test host is discarded (#3916), each test's reported duration used as its initial run time (#3957) and failure message and stack trace of failing tests (#3988). Steps 10 and 11 were repeated with all 3 test projects on `xunit.v3` 4.0.3, `--solution`, `--test-runner mtp` (.NET SDK 10.0.404, Windows, Docker running). `dotnet test --solution` under MTP passes 37/37.

| # | What was tried | 5.1.0 | 5.2.0 |
|---|---|---|---|
| 10 | `--solution`, MTP, default `perTest`, CLI flags only | Not finished after 9 minutes (killed) | **Finished** in 10m46s, but still 5x `Test run timed out while capturing per-test coverage ... marking as Dubious`. Score **100.00%**: 32 killed, 54 timeout, 0 no coverage |
| 11 | `--solution`, MTP, `"coverage-analysis": "all"` | 82.56% in 8m28s | **94.19%** in 5m18s, no capture timeouts. 32 killed, 49 timeout, 5 no coverage |

What changed:

- `perTest` no longer stalls, and `all` is about 3 minutes faster.
- `perTest` still logs the `Dubious` timeouts, so the fix is partial.
- **The scores moved and nothing in the code changed.** The same tests gave 82.56% with 5.1.0 and give 94.19% with 5.2.0, and the other mode gives 100%. Most mutants are now reported as `Timeout` (a timeout counts as detected), and the cleartext table shows 27 (`perTest`) and 32 (`all`) in the "survived" column while the score ignores them. This was **not investigated**: do not trust these scores before the per-project results are compared with the xUnit v2 + VSTest baseline.
- With a `stryker-config.json` at the repository root (`solution`, `test-runner: mtp`, `coverage-analysis: all`) and no flags besides the reporters and `-O`, `dotnet stryker` gives the same result as step 11: **94.19%** in 5m26s. This is what `mutation-tests.bat` runs now.
- `--coverage-analysis` is still **not** a CLI option (`Unrecognized option '--coverage-analysis'`), so `all` still needs a config file.
- A run that was started while an older Stryker process from the same folder was still alive (an orphan test host, after stopping a run) failed with `Failed to start test server` for every test project. Make sure no `dotnet stryker` or test host process is left over before re-running.

### Conclusions

- **MTP + xUnit v3 is possible** with Stryker 5.1.0 and 5.2.0, but it is a preview runner. You need all of these:
  1. `xunit.v3` in the test projects (instead of `xunit` + `xunit.runner.visualstudio` and `Microsoft.NET.Test.Sdk`), with `<OutputType>Exe</OutputType>` in each test project (xUnit v3 test projects must be executables, otherwise the build fails with `xUnit.net v3 test projects must be executable`) and, for `dotnet test --report-trx`, the `Microsoft.Testing.Extensions.TrxReport` package;
  2. `"test": { "runner": "Microsoft.Testing.Platform" }` in `global.json` and `dotnet test --project ...`, if the .NET 10 SDK is used to run the tests;
  3. `"test-runner": "mtp"` in `stryker-config.json`;
  4. `"coverage-analysis": "all"` in `stryker-config.json`, mandatory for `--solution` and for projects with slow tests such as Testcontainers.
- **Remaining limitations** (from the [documentation](https://stryker-mutator.io/blog/stryker-net-mtp-runner/) and confirmed above): no per-test mutant selection (every covered mutant runs all tests), `disable-mix-mutants` is ignored, `test-case-filter` for xUnit v3 only supports `FullyQualifiedName`, `Name`, `DisplayName` and `ClassName`.
- **CI and SonarCloud with MTP** (tested locally with the Release build, 37/37 tests; the SonarCloud analysis itself only runs in CI because it needs the token):
  - The old command `dotnet test <slnx> --logger trx` **fails** under MTP: `Option '--logger' uses VSTest syntax, which is not supported by Microsoft.Testing.Platform` (exit code 5).
  - `--report-trx` also fails until each test project references the `Microsoft.Testing.Extensions.TrxReport` package (`Unknown option '--report-trx'`).
  - With the package, `dotnet test --solution <slnx> -c Release --no-build --report-trx` writes one `.trx` per test project to `TestResults/`, so the `**/*.trx` glob in `sonar.vstest.reportsPaths` still matches. The files use the same `TestRun` / `UnitTestResult` schema as VSTest.
  - `dotnet-coverage collect "dotnet test --solution ... --report-trx" -f xml` works unchanged: `coverage.xml` has the `Demo.Api`, `Demo.Domain`, `Demo.Application` and `Demo.Infrastructure` modules. The MTP native `--coverage` option was not tried.
  - Both workflows were changed to that command. They have **not** run on GitHub yet, so the SonarCloud result is still unverified.
- **Moving the tests to xUnit v3** only needed one code change here: `IntegrationTestsFactory` has to implement `ValueTask InitializeAsync()` and `ValueTask IAsyncDisposable.DisposeAsync()` (calling `base.DisposeAsync()` after stopping the container). `CancellationToken.None` calls need no change.

Commands used to try it again (from the repository root, after converting the test projects):

```bash
# 1. step 4: one project
cd tests/Demo.Domain.Tests
dotnet stryker -p Domain.csproj --test-runner mtp
cd ../..   # back to the repository root, where stryker-config.json is read from

# 2. steps 9 and 11: stryker-config.json at the repository root
#    { "stryker-config": { "test-runner": "mtp", "coverage-analysis": "all", "solution": "demo-dotnet-mutation-tests-stryker.slnx" } }
dotnet stryker --reporter json --reporter cleartext -O StrykerOutput/
```


## Setups

How to set up Stryker.NET in any .NET solution, with or without Microsoft Testing Platform (MTP). Pick the one that matches the test framework you use. Both setups were validated in this repository, except where a step says otherwise.

| | [Without MTP](#without-mtp-xunit-v2--vstest) | [With MTP](#with-mtp-xunit-v3--microsoft-testing-platform) |
|---|---|---|
| Test packages | `xunit` v2 + `xunit.runner.visualstudio` | `xunit.v3` |
| Stryker runner | `vstest` (default) | `mtp` (preview) |
| Config file needed | no | yes (`coverage-analysis` has no CLI flag) |
| `global.json` change | no | yes, on the .NET 10 SDK |
| Maturity | stable | preview, results must be verified |

### Without MTP (xUnit v2 + VSTest)

1. **Test projects.** Reference `xunit` (2.x), `xunit.runner.visualstudio` and `Microsoft.NET.Test.Sdk`.
2. **Install Stryker as a local tool**, in the repository root:

   ```bash
   dotnet new tool-manifest
   dotnet tool install dotnet-stryker
   ```

   On every other machine and in CI: `dotnet tool restore`.
3. **Run it** from the folder that contains the solution file:

   ```bash
   dotnet stryker --solution <Solution>.slnx
   ```

   For a single project, without `--solution`, from the test project folder: `dotnet stryker -p <Project>.csproj`. `-tp/--test-projects` cannot be combined with `--solution`.
4. **Limit what is mutated** (optional), one `--mutate` per glob: `--mutate "**/src/MyProject/**/*.cs"`.
5. **Reports** (optional): `--reporter json --reporter html --reporter cleartext -O <output-folder>/` (capital `O`).
6. **No config file is required.** Stryker's defaults (`vstest`, `perTest` coverage) are what this setup uses.
7. **Validate:**
   - the log shows `Number of tests found: N` with `N > 0` for every source project that has tests;
   - the mutation score is plausible (a score of exactly 0% with no error means the tests don't see the mutated code).

### With MTP (xUnit v3 + Microsoft Testing Platform)

1. **Test projects.** Replace `xunit` and `xunit.runner.visualstudio` with `xunit.v3`:

   ```bash
   dotnet package remove xunit --project <Tests>.csproj
   dotnet package remove xunit.runner.visualstudio --project <Tests>.csproj
   dotnet package add xunit.v3 --project <Tests>.csproj
   ```

   Do not use `xunit.v3.mtp-off`: it forces VSTest and gives a silent 0% score.
2. **Opt in to MTP in `dotnet test`** (needed on the .NET 10 SDK and later). In `global.json`:

   ```json
   {
     "sdk": { "version": "<your SDK version>" },
     "test": { "runner": "Microsoft.Testing.Platform" }
   }
   ```

   The command then becomes `dotnet test --project <Tests>.csproj`. Without this opt-in the build fails with `Testing with VSTest target is no longer supported by Microsoft.Testing.Platform`. This setting is for `dotnet test`, not for Stryker.
3. **Adapt the test code** (only if it uses these APIs):
   - fixtures implementing `IAsyncLifetime`: `InitializeAsync()` and `DisposeAsync()` return `ValueTask` instead of `Task`. If the fixture inherits a type that already has `DisposeAsync()` (for example `WebApplicationFactory`), implement `ValueTask IAsyncDisposable.DisposeAsync()` explicitly and call `base.DisposeAsync()`;
   - `TestContext.Current.CancellationToken` is available as an option for the cancellation token (this repository kept `CancellationToken.None`).
4. **Check the tests alone first:** `dotnet test --project <Tests>.csproj` must pass before involving Stryker.
5. **Install Stryker** as in the other setup (`dotnet tool install dotnet-stryker`, `dotnet tool restore`).
6. **Create `stryker-config.json`** in the folder you run Stryker from:

   ```json
   {
     "stryker-config": {
       "test-runner": "mtp",
       "coverage-analysis": "all"
     }
   }
   ```

   - The key is `test-runner`, not `runner`. Unknown keys make Stryker refuse to start and list the allowed ones.
   - `"coverage-analysis": "all"` is what makes `--solution` and slow test projects (containers, integration tests) finish. The default `perTest` is only partially implemented under MTP and timed out or stalled.
   - `solution`, `project`, `mutate` and the other options can go in the file or on the command line.
7. **Run it:**

   ```bash
   # whole solution, from the folder with the solution file and the config file
   dotnet stryker --solution <Solution>.slnx

   # or a single project, from the test project folder
   dotnet stryker -p <Project>.csproj
   ```

   The CLI flag `--test-runner mtp` is equivalent to the config key.
8. **Validate:**
   - the log shows `The Microsoft Test Platform testrunner is currently in preview` (expected) and `Number of tests found: N` with `N > 0`;
   - no `Test run timed out while capturing per-test coverage` warnings;
   - the score matches the VSTest score when the same tests exist in both setups. Differences need an explanation before being trusted.
9. **Known limitations** (preview): no per-test mutant selection (every covered mutant runs all tests), `disable-mix-mutants` is ignored, `test-case-filter` on xUnit v3 only supports `FullyQualifiedName`, `Name`, `DisplayName` and `ClassName`.
10. **CI** (not validated here): anything tied to VSTest has to be reviewed, such as `dotnet test <solution> --logger trx`, `dotnet-coverage collect` and the report paths consumed by SonarCloud. MTP uses its own extensions for TRX and coverage reports.


## Checklist: applying this to another project

1. Make sure Stryker gives realistic scores on the full solution locally first (see the gotchas above).
2. Copy [.github/scripts/detect-mutation-targets.sh](.github/scripts/detect-mutation-targets.sh) and add `*.sh text eol=lf` to `.gitattributes`. Otherwise Windows checkouts with `core.autocrlf=true` get CRLF line endings and the script fails under Git Bash.
3. Check that test projects are recognized: a `Test`/`Tests` name segment, `<IsTestProject>true</IsTestProject>` or a `Microsoft.NET.Test.Sdk` reference. No folder layout is required.
4. Check the test naming convention (`<Type>Tests.cs`, `<Type>Test.cs`, or a folder named after the type). Run the script on a few branches and review the reasons it prints.
5. In the PR workflow: checkout with `fetch-depth: 0`, fetch the base branch, run the script, and guard every Stryker-related step with `steps.changes.outputs.has_changes == 'true'`.
6. Keep a scheduled full run (weekly) for the complete report.
7. Don't reintroduce `--since` without cleaning the workspace first and checking the `Changed file` / `Changed test file` lines in the Stryker log.


## Troubleshooting

| Symptom | What to check |
|---|---|
| Which files were mutated in a PR? | The job summary ("Mutation targets since `origin/main`") or the log of the "Detect mutation targets" step, with the reason for each target. |
| Is the mutate filter working? | The Stryker log shows `N mutants got status Ignored. Reason: Removed by mutate filter`. |
| Stryker mutated everything | Check that the "Run Stryker" step received `--mutate` arguments. Stryker must never run with an empty target list. |
| A test change mutated a whole project | The test name/folder didn't match any type (fallback). Rename the test, or accept the slower run. |
| Script fails with `$'\r': command not found` | CRLF line endings. With `.gitattributes` in place, delete the script and run `git checkout -- .github/scripts/detect-mutation-targets.sh`. |
| Trying `--since` again | Look for `N files changed`, `Changed file` vs `Changed test file`, and `mutants will be tested because: ...` in the Stryker log. |


## References

Stryker.NET documentation:

- [Configuration](https://stryker-mutator.io/docs/stryker-net/configuration/): [`mutate`](https://stryker-mutator.io/docs/stryker-net/configuration/#mutate-glob), [`since`](https://stryker-mutator.io/docs/stryker-net/configuration/#since-flag-committish), [`with-baseline`](https://stryker-mutator.io/docs/stryker-net/configuration/#with-baseline-flag-committish), [`coverage-analysis`](https://stryker-mutator.io/docs/stryker-net/configuration/#coverage-analysis-string), [`test-runner`](https://stryker-mutator.io/docs/stryker-net/configuration/#test-runner-string)
- [Introducing the Microsoft Testing Platform runner for Stryker.NET](https://stryker-mutator.io/blog/stryker-net-mtp-runner/)
- [dotnet-stryker 5.2.0 release notes](https://github.com/stryker-mutator/stryker-net/releases/tag/dotnet-stryker%405.2.0): several `mtp` fixes (false timeouts in multithreaded runs, per-test coverage relays reset, test duration as initial run time, failure message and stack trace)

Stryker.NET source code referenced above:

- [GitDiffProvider.cs](https://github.com/stryker-mutator/stryker-net/blob/master/src/Stryker.Core/Stryker.Core/DiffProviders/GitDiffProvider.cs): diff against the working directory and test/source classification
- [SinceMutantFilter.cs](https://github.com/stryker-mutator/stryker-net/blob/master/src/Stryker.Core/Stryker.Core/MutantFilters/SinceMutantFilter.cs): which mutants `--since` tests
- [FilePatternMutantFilter.cs](https://github.com/stryker-mutator/stryker-net/blob/master/src/Stryker.Core/Stryker.Core/MutantFilters/FilePatternMutantFilter.cs): `--mutate` matches the full and the relative path
- [MutantFilterFactory.cs](https://github.com/stryker-mutator/stryker-net/blob/master/src/Stryker.Core/Stryker.Core/MutantFilters/MutantFilterFactory.cs): filters are created with the global options (no per-project test paths in solution mode)
- [TestProjectsInput.cs](https://github.com/stryker-mutator/stryker-net/blob/master/src/Stryker.Configuration/Options/Inputs/TestProjectsInput.cs): `-tp` values
- [StrykerOptions.cs](https://github.com/stryker-mutator/stryker-net/blob/master/src/Stryker.Configuration/Options/StrykerOptions.cs): `ProjectPath`, `TestProjects`, `DiffIgnoreChanges`

SonarCloud:

- [Generic issue import format](https://docs.sonarsource.com/sonarqube-cloud/analyzing-source-code/importing-external-issues/generic-issue-data/)
