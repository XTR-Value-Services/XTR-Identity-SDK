# Public source and package publishing

Source: https://github.com/XTR-Value-Services/XTR-Identity-SDK

RC6 is published on NuGet.org (`0.1.0-rc.6`) and PyPI (`0.1.0rc6`). The [successful run](https://github.com/XTR-Value-Services/XTR-Identity-SDK/actions/runs/45956173004) published source commit `821dd1ac278e8dce43d710ec3f4b786aef142646`. See [installation and release evidence](release-candidate.md). Future package changes require a new version and validation; do not rerun publication merely to update repository documentation.

## Configure GitHub

1. In repository Settings > Environments, create `nuget` and `pypi`.
2. Set required reviewers on both environments and restrict deployment branches to `main`. Reviewers approve actual publication after validation succeeds.
3. In Settings > Secrets and variables > Actions > Variables, add `NUGET_USER`: your NuGet username (profile name), not your email address or an API key.

## Configure registry trust

Use these exact values in both registries:

| Setting | Value |
| --- | --- |
| GitHub owner | `XTR-Value-Services` |
| Repository | `XTR-Identity-SDK` |
| Workflow filename | `publish.yml` |
| NuGet environment | `nuget` |
| PyPI environment | `pypi` |
| PyPI project | `xtr-identity` |
| NuGet package glob | `XTR.Identity.*` |

Allow publication of new packages as well as new versions in the NuGet policy. Policies must use the current repository name and package glob above. The PyPI project `xtr-identity` now exists, so update its existing publisher when settings change. See [migration](xtr-identity-migration.md) for the earlier naming transition.

On NuGet.org, manage the policy under Trusted Publishing. For the existing PyPI project, manage its publisher under the project's Publishing settings. A pending publisher is needed only when creating a new project; the first successful upload converts it into a normal publisher. No long-lived publishing token is required. GitHub organization membership does not automatically grant registry package ownership.

- [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)
- [Create a PyPI project with a Trusted Publisher](https://docs.pypi.org/trusted-publishers/creating-a-project-through-oidc/)

## Validate without publishing

Pushes to main and pull requests only validate. In Actions > Validate and publish SDKs > Run workflow, leaving `publish` unchecked also validates without uploading to a registry. Download `sdk-packages` and `package-inspection` from the successful run.

The Windows job builds browser assets, runs browser fixtures for both providers and combined resources, builds all .NET samples, runs desktop and shared/Server checks, tests actual sample handlers against locally packed NuGet assemblies, and installs/tests Python wheel and source distributions independently. It inspects all six distributions. GitHub-hosted Windows runners need Edge for the browser fixtures. These checks do not contact production services or replace the full release acceptance checklist, advisory review, and clean-consumer evidence documented in [validation](validation.md).

## Publish deliberately

After preparing and reviewing the next version, run the workflow on `main`, check `publish`, and enter the exact NuGet version from Directory.Build.props. Approve the two environment jobs. Only successful validation permits upload; the upload jobs use the artifacts built in that same run. Core is uploaded before the other three NuGet packages. PyPI receives only the wheel and source distribution. The workflow does not deploy provider applications or create GitHub releases/tags.

Record the workflow run and source commit, and verify installation from both public registries. Create a GitHub tag/release for that exact source commit and attach that run's validated artifacts. Update repository documentation to reflect publication; package-embedded README changes ship with a future package version. Retain the publication run's artifacts and inspection report rather than substituting a separate local build.

For RC6, recreating the PyPI publisher resolved `invalid-publisher`. For that error, compare owner, repository, workflow filename, and environment with the token claims; use `publish.yml`, not its full path or display name. After correcting the publisher, use **Re-run failed jobs** on the original GitHub run, approving the environment again if prompted. This reuses its build artifacts and preserves successful jobs.

Publication across registries is not atomic. If an upload partially succeeds, review each registry before retrying. NuGet skips versions already present; PyPI intentionally reports an existing-file conflict. Never overwrite or relabel a released artifact. If contents must change after publication, prepare a new version.
