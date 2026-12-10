# ◇ Configuration and Security

> **Purpose:** Understand where configuration is stored and which boundaries matter before connecting real systems.

## Project and application configuration

Relative connector paths resolve from the folder containing the project or workflow file. Unsaved workflows use the workspace folder. See [Workspaces and Data](WORKSPACES_AND_DATA.md).

**Settings** stores named system variables in an application-local `.env` file under `%LOCALAPPDATA%\SimBridge`. Python processes and the API and SQL connectors use these values for scripts and request credentials. The file is ignored by `.gitignore`; keep it private and do not commit it. The code writes quoted values and supports simple `NAME=value` lines; it is not a general shell script.

SQL profiles can reference a password variable for PostgreSQL or SQL Server. Entering a new password stores it in the application-local `.env` and puts the variable name in the workflow. SQL Server also supports Windows authentication. SQLite opens databases read-only.

Before sharing a project, review the **System variables** settings for the names a recipient needs. Share the project file and have recipients supply their own values. Saving an older project moves supported inline credentials into application storage. Older copies can still contain the original values. Review custom headers, scripts, URLs, and Python requirements for any credentials entered directly in those fields.

Azure Data Explorer uses Azure CLI authentication; sign in with `az login` before running an ADX query. Review the selected Azure account and tenant before connecting.

## Local API boundary

The app API binds to `127.0.0.1` on an available port. A random session token is created when the API starts; the launch URL includes the session data used by the frontend. API requests require the session header, and requests with a mismatched browser origin are rejected. The API also sets security-related response headers and limits request bodies to 4 MB.

Treat the printed browser-mode session URL as a local access credential: use it on the same machine, do not share it, and close the app when finished. The code explicitly binds loopback. Do not expose or proxy the API to a network without a reviewed authentication and deployment design.

## Workflow trust

SimBridge remembers trusted workflows in the `trusted-workflows` folder in its local application data directory. App instances using the same application data share these records. Trust is tied to the workflow's absolute path and a SHA-256 fingerprint of its contents. Saving the active project from a trusted session updates the record. If you move a workflow, open a separate copy, or edit the file outside SimBridge, approve it again when you open it. Trust records stay on this computer when you share a project file.

**Review workflow** allows inspection and editing while the local backend blocks runs, schedules, live samples, executable previews, WSDL downloads, and Python runtime actions. To enable them, select **Trust workflow** at the top of Settings. Python requirements stay in the project file. A trusted user can install them explicitly in the project environment.

## Connector boundaries

- API, SQL, and ADX connect to external services using their configured endpoints and credentials/authentication. API secrets are referenced by environment variable name so workflow settings do not store the secret value.
- **Python** and external-program components execute local code/programs. Only run workflows and scripts you trust.
- **Plant Simulation** requires an available local model/runtime and can interact with external files or applications.
- Workflow and records files may contain business data. Apply the same access controls and backup practices as to the source systems.


## Safe configuration habits

1. Keep `.env`, workflow files with passwords, and data artifacts out of source control and shared folders unless approved.
2. Use least-privilege database and API accounts; use TLS where the service supports it.
3. Review SQL queries, KQL, Python scripts, and external-program paths before a run.
4. Avoid putting credentials in connector names, logs, screenshots, or issue reports.
5. Review what a connector writes and what external endpoints it contacts.

## Related guides

[Workspaces and Data](WORKSPACES_AND_DATA.md) · [Component Catalog](CONNECTORS.md) · [Operations](OPERATIONS.md)
