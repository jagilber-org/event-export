# Security Policy

## Supported versions

`EventExport` is a preview. Only the latest commit on `main` receives security fixes.

## Reporting a vulnerability

Report suspected vulnerabilities privately through GitHub's security-advisory workflow for this repository. Do not include customer traces, parsed customer payloads, credentials, or personal data in an issue.

## Diagnostic-data boundary

EventPipe, ETW, and Windows Event Log files can contain sensitive process, application, or user metadata. The tool performs offline reads only. Operators are responsible for approved access-controlled storage and review before sharing generated output.

## Network egress

CI jobs and hooks are expected to reach only the hosts declared in `.github/network-egress.json`. The repository drift test verifies hard-coded destinations, but runtime egress is not yet restricted by the runner. See `.instructions/shared/network-egress-policy.md`.

## Credential Lifecycle

Every credential read by a workflow is listed here. Prefer short-lived credentials, pass secrets only through a step's `env:`, never interpolate them directly into scripts, and never use `secrets: inherit`.

| Secret | Read by | Scope (least privilege) | Lifetime and rotation | If exposed |
|--------|---------|-------------------------|-----------------------|------------|
| `GITHUB_TOKEN` | GitHub Actions workflows | Minted per job with permissions declared by each workflow | Expires when the job ends; nothing to rotate | Review the affected run and repository audit evidence |
| `GITGUARDIAN_API_KEY` | `ggshield-secret-scans.yml` | GitGuardian token limited to secret scanning | Expiry of 90 days or less; rotate at expiry, maintainer change, or suspicion | Revoke in GitGuardian and replace the repository secret; Gitleaks remains the mandatory independent gate |

Adding or removing a workflow credential requires updating this table in the same change.
