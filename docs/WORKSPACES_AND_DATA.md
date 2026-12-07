# ◇ Workspaces and Data

> Learn where workflows and tables live and when a flow writes to disk.

## Project folder

Save the .inco file in a folder for the project. Saved projects resolve relative connector paths from that folder. The Data page shows JSON files in the project folder and its visible subfolders.

```text
Order planning/
  Order planning.inco          # workflow, project ID, and Python requirements
  orders.json                  # project input
  saved_table.json             # explicitly saved output
  .venv/                       # created on this machine when needed
```

Open **Settings → Project → Python environment** to create .venv, edit the embedded requirements, and install packages. Save requirements and install packages are separate actions.

## Application data

Inco keeps local variables, recent project locations, desktop and editor preferences, recovery snapshots, and run history in `%LOCALAPPDATA%\IncoConnector`. These settings follow the Windows user. Share the project folder without .venv, and have the recipient supply local variable values and recreate the environment.

The launcher `-Workspace` option and `INCO_WORKSPACE` select the workspace for JSON workflows, unsaved projects, and the generated example.

## JSON workflows

Open a `.json` workflow from the same project picker as an `.inco` file. Inco preserves the workflow graph and settings and can reopen the file on startup. Relative connector paths in JSON workflows resolve from the workspace folder.

Use **Save as project** to create an `.inco` file with a project ID and embedded Python requirements. Manual and scheduled runs require the saved project. Inco preserves the source JSON. If the destination uses a different data root, copy referenced files or update their paths before running. [JSON workflow support decision](decisions/0002-json-workflows-remain-supported.md)

## What persists?

| Item | Behavior |
| --- | --- |
| Connector sample | Saved under .inco-connector-samples for offline configuration |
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

Inco retains up to five local recovery snapshots of unsaved edits. Use **File → Recover unsaved changes** if you dismissed the prompt. Recovery opens the edits as an unsaved draft so you can review them before saving.
