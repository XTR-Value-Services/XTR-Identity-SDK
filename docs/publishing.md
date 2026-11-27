# Public source and package publishing

Source: https://github.com/XTR-Value-Services/XTR-Identity-SDK

The source is public. NuGet and PyPI publication remain separate actions. Current versions are NuGet `0.1.0-rc.6` and Python `0.1.0rc6`. Verify package-name availability and publisher ownership before the first upload. Keep package names and versions unchanged unless intentionally preparing and validating a new candidate.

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

Allow publication of new packages as well as new versions in the NuGet policy. If you already configured the previous names, update the repository field and package glob, and replace the old PyPI pending publisher with `xtr-identity`. The workflow filename and environments remain unchanged. See [migration](xtr-identity-migration.md).

On NuGet.org, open Trusted Publishing under your account and add a policy. On PyPI, add a pending publisher for the new project; its first successful upload creates the project. No long-lived publishing token is required. GitHub organization membership does not automatically grant registry package ownership.

- [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)
- [Create a PyPI project with a Trusted Publisher](https://docs.pypi.org/trusted-publishers/creating-a-project-through-oidc/)

## Validate without publishing

Pushes to main and pull requests only validate. In Actions > Validate and publish SDKs > Run workflow, leaving `publish` unchecked also validates without uploading to a registry. Download `sdk-packages` and `package-inspection` from the successful run.

The Windows job builds browser assets, runs browser fixtures for both providers and combined resources, builds all .NET samples, runs desktop and shared/Server checks, tests actual sample handlers against locally packed NuGet assemblies, and installs/tests Python wheel and source distributions independently. It inspects all six distributions. GitHub-hosted Windows runners need Edge for the browser fixtures. These checks do not contact production services or replace the full release acceptance checklist, advisory review, and clean-consumer evidence documented in [validation](validation.md).

## Publish deliberately

After completing release review, run the workflow on `main`, check `publish`, and enter the exact NuGet version from Directory.Build.props. Approve the two environment jobs. Only successful validation permits upload; the upload jobs use the artifacts built in that same run. Core is uploaded before the other three NuGet packages. PyPI receives only the wheel and source distribution. The workflow does not deploy provider applications or create GitHub releases/tags.

Record the workflow run and source commit, and verify installation from both public registries. Then create a GitHub tag/release for that exact source commit and attach the validated artifacts. Update documentation to reflect actual publication. Do not use the earlier frozen RC6 bundle as evidence for metadata-adjusted packages; retain the new run's artifacts and inspection report.

Publication across registries is not atomic. If an upload partially succeeds, review each registry before retrying. NuGet skips versions already present; PyPI intentionally reports an existing-file conflict. Never overwrite or relabel a released artifact. If contents must change after publication, prepare a new version.
