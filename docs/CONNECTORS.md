# ◇ Component Catalog

Add components from the Workflow library. Select a node to edit its settings and enabled actions in the inspector. A component instance has its own settings, so several instances of one type can appear in a workflow. Fields and defaults shown in the app come from the component definitions in `Components/`. Source folders follow the same categories: `Components/Tools/`, `Components/Connectors/`, `Components/System/`, and `Components/Advanced/`. Shared registration and runtime code lives in `Components/Infrastructure/`.

See the [support matrix](SUPPORT_MATRIX.md) for runtime requirements and test coverage.

| Component | Role | Data behavior |
| --- | --- | --- |
| Start | System | Starts a connected flow manually or on a recurring interval |
| Data Checker | Tool | Validates incoming records against a schema, reports a custom error on mismatch, and passes the records onward |
| Read Data | Tool | Loads a records file from the workspace into the flow |
| Save Data | Tool | Writes incoming records to a JSON file in the project folder |
| Create PDF | Tool | Creates a titled, paginated PDF report at a chosen location and passes records onward |
| Gate | System | Checks incoming records or a selected data file. Continues when the conditions pass and skips downstream nodes when they fail. |
| Branch | System | Routes incoming records through **True** or **False** using conditions such as **File exists**. |
| SQL Query | Connector | Runs a read query against SQLite, PostgreSQL, or SQL Server |
| API | Connector | Calls REST or SOAP services; imports WSDL operations and generates editable SOAP request templates |
| Debug | System | Prints records or pauses a flow for inspection |
| Azure Data Explorer | Connector | Runs a KQL query using Azure CLI authentication |
| Excel workbook | Connector | Reads rows from an `.xlsx` or `.xlsm` worksheet |
| Data Fiddler | Tool | Merges inputs and applies ordered table steps, including removing empty columns and positional row or column ranges |
| Python | Advanced | Runs a Python script on incoming records |
| Plant Simulation | Connector | Sends records to a model DataTable and returns model results |
| TypeScript | Advanced | Runs a TypeScript script on incoming records |
| Run External Program | Connector | Launches an external program. Enter its JSON response path when **Wait for response file** is enabled. |

Source and transform actions return a `{ "table": [...] }` package in memory. Add **Save Data** to write a file for an external consumer. To transform an existing file, connect **Read Data** to **Data Fiddler**. With multiple streams, append rows, join by key, or choose one stream. Append mappings use the same output column name to align fields from different streams. Appends and outer joins use null for absent cells to keep a consistent set of columns.

Data Checker offers **No schema**, **Automatic**, **Manual table**, and **Custom JSON Schema** modes. See [Data Checker](DATA_CHECKER.md) and the [component data contract](COMPONENT_STANDARD.md).

Credentials and external programs depend on the selected component. SQL connection profiles are configured in their component settings; ADX uses Azure CLI authentication. Python and Plant Simulation use the workspace `.venv`, which can be created from Settings. A Plant Simulation run also needs an available model and runtime. See [Configuration and Security](CONFIGURATION_AND_SECURITY.md).

Create PDF uses the MIT-licensed PDFsharp 6.2.4 library, which permits commercial use without a license fee. Choose a PDF destination in the desktop file-save dialog; relative paths remain available in the project folder.

## ◇ Configure connector output

Open **Configure** in the node inspector to edit the **Connection** tab. Enter the connection settings, then fetch a live sample or use **Sample sources** to select a JSON file. For an API or Plant Simulation test that consumes workflow data, you can supply a separate table. In Plant Simulation, use **Outgoing** for the model, runtime, and data sent to the simulation. Use **Incoming** for the DataTable to read and its output transformations. For a new connector, save Connection and then save each stage in order. Later, save the tab you edited. Update Validation if you want to change the expected output schema.

| Tab | What to configure |
| --- | --- |
| Standard | Select the path to the rows using the incoming JSON preview. The data path is relative to the array inside the connector input package. For example, `/0/Response/Row` selects `Response.Row` on the first input item. Choose columns to remove, optionally fill missing cells with null, or use a custom script to build the rows. |
| Data types | Compare the first incoming and outgoing values and choose a scalar type for each column. A failed conversion keeps the original value and reports a warning. |
| Semantics | Rename a column, apply a function to each cell, or create a derived column while keeping its source. Use this stage to convert objects or arrays and give unnamed columns a final name. |
| Validation | Save the schema for the whole table. The schema requires the expected columns and types. Choose which columns allow null, set an optional minimum row count, or edit the advanced JSON Schema. |

Complete the required connection fields to start a run. A connector with unfinished output settings fetches its data, then pauses its branch. Use Latest run in the connector settings to configure the transformation tabs, save Validation, and choose Continue run. The connector uses the data it already fetched.

During a run the connector follows the saved settings and releases a table only after it passes validation. A conversion that cannot produce a table fails the connector and its dependent nodes. **Block entire workflow on error** applies to Validation and defaults to on. Turn it off to let independent branches continue after a validation failure. Use **Preview data** to switch between the saved sample and the latest run. If a node is waiting for retry, select it, edit its settings, and choose **Save and retry node** to continue the run from the failed action.

Scheduled runs record connector errors in run history and finish without waiting for a manual retry. By default, the next recurring trigger starts a fresh run from the Start node. Turn on **Disable recurring starts after an error** in the Start node's Schedule settings to switch recurrence off when its scheduled run fails. To resume the schedule, turn **Enable recurring starts** back on and save.

For Python, define `convert(data)` on Standard to return an array of row objects, or `convert(value)` on Semantics to return one converted value. Use the workspace Python environment. C# runs a statement block with a `return` value using the installed .NET SDK. The variable is `data` on Standard and `value` on Semantics.

## ◇ Connector notes

### SQL Query

SQL Query supports SQLite, PostgreSQL, and SQL Server. It runs a configured query with a row limit and timeout. SQLite opens its selected file in read-only mode. Password-based profiles reference local system variables. See [Configuration and Security](CONFIGURATION_AND_SECURITY.md#project-and-application-configuration).

For SQL Server on Windows, install [Microsoft ODBC Driver 18 for SQL Server](https://learn.microsoft.com/en-us/sql/connect/odbc/download-odbc-driver-for-sql-server) separately. Use the x64 driver with the standard SimBridge installer. Existing profiles continue to use their host, port, authentication, and TLS settings. No ODBC data source (DSN) is required.

### API

Choose REST or SOAP on **Connection**. REST supports HTTP methods, JSON request bodies, headers, and environment-backed bearer, basic, or API-key credentials. For authentication, save the secret in **Settings > System Variables** and enter its variable name in the API editor. SOAP supports SOAP 1.1 and 1.2. Import a WSDL to discover operations, endpoint, action, namespace, and an editable request template. Use `{{table_xml}}` to insert one `<row>` element per incoming table row. Select the location of the response rows on **Standard**.

### Azure Data Explorer

Use the public Azure cluster's HTTPS URL (`https://<cluster>.kusto.windows.net`), database, and KQL query. Sign in with Azure CLI (`az login`) before running the connector. It sends queries over the ADX REST API and emits the first primary result as a table. See [Development](DEVELOPMENT.md) for test coverage limits.

### Python and Plant Simulation

Create the project Python environment from Settings. Python and TypeScript scripts receive a row array in `input_table` when one source is connected and can assign a row array to `output_table`. For multiple sources, use `input_sources`, which contains source IDs and their table packages. Plant Simulation puts the settings for the input DataTables under **Outgoing (to Plant Simulation)** and the settings and processing stages for the result under **Incoming (from Plant Simulation)**. See [Development](DEVELOPMENT.md#python-environment).

### TypeScript and Run External Program

These components execute scripts or programs on the local machine. Confirm code, executable path, file outputs, and side effects before running a workflow. See [Configuration and Security](CONFIGURATION_AND_SECURITY.md#connector-boundaries).

## ◇ Add or change a component

Definitions supply catalog metadata, fields, actions, and port behavior; implementations handle execution. For the shared contract and branch rules, see [Component Standard](COMPONENT_STANDARD.md). For user-level workflow steps, see the [User Guide](USER_GUIDE.md).
