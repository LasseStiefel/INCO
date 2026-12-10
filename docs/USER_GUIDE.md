# ◇ User Guide

> **Purpose:** Build and run workflows, then understand what happened when they finish.

## 1. Open the application

Open the installed app from Start, or run `.\Start.ps1` from the development checkout in PowerShell. The script builds the frontend and starts the Windows desktop host. Keep that terminal open while using the source build. See the [README](../README.md#get-started) for download and setup instructions.

Browser mode is available with `.\Start.ps1 -Browser`. Open the session URL printed in the terminal. The browser is still talking to a local API; see [Configuration and Security](CONFIGURATION_AND_SECURITY.md#local-api-boundary).

## 2. Create a workflow

1. Choose **Start with a blank workflow** if prompted, or select **File → New** to start over. Open **Workflow** and add **Start** from the component library.
2. Add a source node, such as **Excel workbook**, and connect it to **Start**.
3. Select the source and configure its fields in the inspector. Several instances of one component type can have different settings.
4. Add transformation, validation, or output nodes as needed. Configure each node's enabled action.
5. Select **Save** and choose a location for the `.inco` project. Resolve any graph or configuration issues reported when saving or running.
6. Select the play button on the **Start** node. Follow node status and messages in **Run output**. If prompted, review the project and choose **Trust workflow** to enable execution and remember your approval. See [Workflow trust](CONFIGURATION_AND_SECURITY.md#workflow-trust).

Connections specify execution dependencies and carry records in memory. A branch receives an isolated copy. Components receive data from directly connected nodes. A join keeps arriving inputs separate; use **Data Fiddler** to select, merge, or reshape branch records before connecting a single-input component. See [Component Catalog](CONNECTORS.md) for node behavior.

Hold **Shift** and click nodes to add them to or remove them from the selection. Press **Delete** or use **Delete nodes** in the toolbar to remove the selection. Use **Ctrl+C** and **Ctrl+V** to copy and paste nodes within the open workflow. Pasting keeps the node settings and connections between copied nodes. A group deletion or paste can be undone in one step.

## Run the Excel-to-PDF example

1. Copy the entire [Excel-to-PDF example folder](../examples/excel-to-pdf/) to a writable folder. Keep `orders.inco` and `orders.xlsx` together.
2. In SimBridge, choose **File → Open** and select `orders.inco`. Review the three connected nodes and choose **Trust workflow**.
3. Select the play button on **Start**. **Orders** reads the three order lines from the workbook's **Orders** sheet. **Create orders report** writes them to `orders-report.pdf`.
4. Open the PDF beside `orders.inco` in File Explorer. It contains order numbers, items, and quantities. Change a quantity in the workbook, save it, and run again to replace the report.

Both filenames are relative to the [project folder](WORKSPACES_AND_DATA.md#project-folder). The records pass directly from Excel to the PDF node in memory.

## 3. Test and inspect

**Test node** executes a node without upstream data. This works for standalone sources; to test a node that consumes records, run its connected flow. The **Debug** node can print or pause a branch. **Run output** shows progress and errors; the **Logs** page includes application and run messages.

For schema checks, place **Data Checker** after the node whose records you want to validate. It passes successful data through unchanged and reports a configured error plus record/schema details on mismatch. See [Data Checker](DATA_CHECKER.md).

## 4. Save records deliberately

Records moving between nodes are not automatically saved. Add **Save Data** to write records as a JSON artifact in the project folder. **Read Data** can inject a saved records file into a later workflow.

The **Data** page lists and edits records files. **Settings → Project** contains the Python environment and requirements. **Settings → Application** contains local variables and desktop preferences. **Logs** reviews application/run messages.

## 5. Navigate the editor

The editor supports Ctrl+S to save, Ctrl+D to duplicate, Ctrl+Z to undo, Ctrl+Shift+Z to redo, and Delete to remove a selected node. Use Fit, zoom, and the minimap to navigate larger graphs.

## Common questions

**Why does a node test have no input?** Node tests have no upstream run data. Start a connected flow to test consumers.

**Why is my result missing from the Data page?** Flow data is transient until a **Save Data** action writes a file.

**Why does a branch not run?** A closed **Gate** skips downstream nodes; also check the selected Start node, connections, conditions, and run output.

**Why does Python fail to start?** Open **Settings → Project → Python environment** to create the project `.venv` and sync requirements. See [Development](DEVELOPMENT.md#python-environment).


## Related guides

- [Component Catalog](CONNECTORS.md) · [Workspaces and Data](WORKSPACES_AND_DATA.md) · [Data Checker](DATA_CHECKER.md)
- For implementation details, see [Architecture](ARCHITECTURE.md) and [Component Standard](COMPONENT_STANDARD.md).
