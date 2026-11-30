# Security Policy

## Reporting a vulnerability

Please do not open a public issue for a vulnerability. Report it on the [Security tab](https://github.com/meelinaa/Elementum/security) with **Report a vulnerability** instead. Only the maintainer can read these reports.

Helpful details:

- The affected part and version (commit)
- Steps to reproduce the problem
- What an attacker could do with it

One person maintains Elementum in their free time, so it can take a few days to get an answer. After the fix, the report is published. If you like, it names you as the finder.

## Supported versions

Only the latest version on the `main` branch gets security fixes.

## Security measures

- **Public, read-only API:** There are no accounts and no personal data. A rate limit per IP address protects the API against overload. The [API documentation](docs/api/API-Endpoints.md) describes the limits and all error responses.
- **No internal details:** In production, error responses do not contain the messages of internal errors. The API sends security headers, also with errors.
- **Secrets:** Passwords only belong in files that Git ignores (`docker/.env` and `appsettings.Development.json`). The CI scans every push for secrets.
- **Network:** By default, all ports of the Docker setup are only reachable from the same computer, except for those of the optional reverse proxy. The proxy has its own network with the API, and not with the database. `X-Forwarded-For` is only accepted from trusted proxies.
- **Containers:** The API and the Worker run without root rights.
- **Dependencies:** The CI fails if a NuGet package or a container image has a known vulnerability with the severity high or critical (for images: if there is a fix). All GitHub Actions are pinned to a commit. Dependabot suggests updates every week.
