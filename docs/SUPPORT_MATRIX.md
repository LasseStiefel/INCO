# Connector support matrix

Inco targets Windows x64. The installer includes .NET and checks for WebView2. Optional connectors may require additional software, accounts, or network access. The bundled example uses built-in components and runs without connector credentials.

| Connector | What you need | Verification in the repository |
| --- | --- | --- |
| Excel workbook | An accessible .xlsx or .xlsm file. Excel installation is optional. | Local workbook integration checks. |
| SQL Query | SQLite file, or a reachable PostgreSQL or SQL Server instance with a configured connection and suitable permissions. | SQLite query and read-only checks. Live PostgreSQL and SQL Server verification pending. |
| API | A reachable REST or SOAP endpoint and credentials if required. WSDL import is optional for SOAP. | Local HTTP and SOAP fixture checks. Production endpoint verification depends on the service. |
| Azure Data Explorer | Azure CLI sign-in and permission to query the target cluster and database. | Live Azure authentication and queries are outside the checked-in suite. |
| Python | Python 3.11 or newer. Create .venv beside the saved project and install its requirements. | Isolated Python execution, errors, and timeout checks. Project-specific packages need their own verification. |
| TypeScript | Node.js available on PATH. The app packages the TypeScript compiler. | Local execution from a saved project folder. |
| Plant Simulation | A compatible Siemens Plant Simulation installation, an accessible model, and pyplantsim in the project environment. | Integration checks use a simulated runtime. A real licensed installation and model still need verification. |
| Run External Program | The configured program and any argument or response files it needs. | Response handling and cancellation checks. Verify each target program separately. |

Workflow execution requires a trusted project. See the [component catalog](CONNECTORS.md) for configuration and [operations guide](OPERATIONS.md) for installer and release checks.
