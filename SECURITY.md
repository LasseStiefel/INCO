# Security policy

## Report a vulnerability privately

Report suspected vulnerabilities in either the development checkout or a published build through the official SimBridge repository's [private vulnerability report form](https://github.com/LasseStiefel/SimBridge/security/advisories/new). If the form is unavailable, open a public issue asking the maintainer for a private reporting channel. Keep the issue to that request and wait for a private channel before sharing technical details.

In the private report, include the app version or commit, the affected connector or feature, the steps you took, and the impact you observed. Use dummy credentials and sample records so the maintainer can investigate without access to your systems.

## Before posting a public issue

For ordinary bug reports, share the smallest log excerpt or example project that shows the problem. Review a copy of each attachment before uploading it.

- Remove the entire browser-mode launch URL and any local API session tokens from logs and screenshots.
- Omit the application-local `.env` file. Replace passwords, API keys, cookies, authorization headers, and credentials in connection strings or URLs with `[REDACTED]`.
- Inspect `.inco` files and older workflow copies for inline credentials, including values in custom headers, scripts, and Python requirements. Replace internal hostnames, database names, usernames, and identifying file paths with fictional values.
- Replace customer or production data in request bodies, query results, run records, and screenshots with a small synthetic sample. Check error messages for echoed inputs.

If you have already posted a live credential, revoke or rotate it and remove it from the issue and its attachments.

See the [configuration and security guide](docs/CONFIGURATION_AND_SECURITY.md) for details on project storage and local API sessions.
