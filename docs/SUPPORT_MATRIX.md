# Connector support matrix

SimBridge targets Windows x64. The installer includes .NET and checks for WebView2. Optional connectors may require additional software, accounts, or network access.

| Connector | What you need | Verification in the repository |
| --- | --- | --- |
| Excel workbook | An accessible .xlsx or .xlsm file. Excel installation is optional. | Local workbook integration checks. |
| SQL Query | SQLite file, or a reachable PostgreSQL or SQL Server instance with suitable permissions. SQL Server also requires the separately installed x64 Microsoft ODBC Driver 18. | SQLite query and read-only checks plus SQL Server ODBC profile checks. Live PostgreSQL and SQL Server verification pending. |
| API | A reachable REST or SOAP endpoint and credentials if required. WSDL import is optional for SOAP. | Local HTTP and SOAP fixture checks. Production endpoint verification depends on the service. |
| Azure Data Explorer | Azure CLI sign-in and permission to query a public Azure ADX cluster and database. | REST response parsing and partial-failure checks. Live Azure authentication and queries are outside the checked-in suite. |
| Python | Python 3.11 or newer. Create .venv beside the saved project and install its requirements. | Isolated Python execution, errors, and timeout checks. Project-specific packages need their own verification. |
| TypeScript | Node.js available on PATH. The app packages the TypeScript compiler. | Local execution from a saved project folder. |
| Plant Simulation | A compatible Siemens Plant Simulation installation, an accessible model, and pyplantsim in the project environment. | Manually tested successfully with a licensed Plant Simulation installation and a real model. Automated integration checks also cover connector behavior using a simulated runtime. |
| Run External Program | The configured program and any argument or response files it needs. | Response handling and cancellation checks. Verify each target program separately. |

Workflow execution requires a trusted project. See the [component catalog](CONNECTORS.md) for configuration and [operations guide](OPERATIONS.md) for installer and release checks.
