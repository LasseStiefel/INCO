# ◇ Workspaces and Data

> Learn where workflows and tables live and when a flow writes to disk.

## Project folder

The **project folder** is the directory containing the open `.inco` file. Put the project in its own folder and keep its workbooks, models, and reports there. For example, an Excel node configured with `orders.xlsx` reads the workbook beside the project file. A Create PDF node configured with `reports/orders.pdf` writes into the project's `reports` subfolder.

The **Data** page shows the current folder path and lists JSON data files in that folder and its visible subfolders. Open Excel workbooks and PDF reports from File Explorer. Before you save or open a project, Data uses the workspace folder. To move or share a project with relative paths, copy its folder including all inputs. **Save As** in another directory changes the base for relative paths. Copy the inputs there too.

```text
Order planning/
  Order planning.inco          # workflow, project ID, and Python requirements
  orders.json                  # project input
  saved_table.json             # explicitly saved output
  .venv/                       # created on this machine when needed
```

Open **Settings → Project → Python environment** to create .venv, edit the embedded requirements, and install packages. Save requirements and install packages are separate actions.

## Application data

SimBridge keeps local variables, recent project locations, desktop and editor preferences, recovery snapshots, and run history in `%LOCALAPPDATA%\SimBridge`. These settings follow the Windows user. Share the project folder without .venv, and have the recipient supply local variable values and recreate the environment.

The launcher `-Workspace` option and `SIMBRIDGE_WORKSPACE` select the workspace for JSON workflows and unsaved projects.

## JSON workflows

Open a `.json` workflow from the same project picker as an `.inco` file. SimBridge preserves the workflow graph and settings and can reopen the file on startup. Relative connector paths in JSON workflows resolve from the folder containing the JSON file.

Use **Save as project** to create an `.inco` file with a project ID and embedded Python requirements. Manual and scheduled runs require the saved project. SimBridge preserves the source JSON. If the destination uses a different project folder, copy referenced files or update their paths before running.

## What persists?

| Item | Behavior |
| --- | --- |
| Connector sample | Saved under .simbridge-connector-samples for offline configuration |
| Tables between nodes | Kept in memory for the current run |
| Save Data output | Explicitly writes a table JSON file in the project folder |
| Read Data input | Reads a chosen table from the project folder |

## Table format

A table uses a JSON object with one `table` array.

```json
{
  "table": [
    { "order_id": "A-104", "quantity": 12 },
    { "order_id": "A-105", "quantity": 8 }
  ]
}
```

Every row is an object with the same set of nonblank, case-sensitive column names. A column's non-null cells share one JSON type, either string, number, or boolean. Use explicit `null` for a missing value when the column's schema allows it. A single row still goes inside the array, and an empty table uses `{"table":[]}`.

## Moving or backing up a project

Stop active runs and copy the .inco and its input files and saved outputs together. Leave .venv behind and recreate it at the destination. Verify any absolute paths and external services before running. The project keeps its ID when moved. Save As creates a new project ID at the new path.

SimBridge retains up to five local recovery snapshots of unsaved edits. Use **File → Recover unsaved changes** if you dismissed the prompt. Recovery opens the edits as an unsaved draft so you can review them before saving.
