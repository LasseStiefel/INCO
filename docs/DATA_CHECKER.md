# ◇ Data Checker

Data Checker is a workflow **Tool** that validates incoming records at a specific point in the graph. Add it after the source or transformation whose output you want to inspect. On success it passes the incoming records through unchanged. On a schema mismatch it stops that branch and reports the configured **Error message** with the failing record and validation detail.

## Schema modes

| Mode | Behavior |
| --- | --- |
| **No schema** | Checks the standard table format and passes the table through. |
| **Automatic** | Infer a candidate from a selected sample file or the first incoming batch. Review and confirm the schema before later runs enforce it. |
| **Table** | Define columns with JSON types, required status, and nullable values. Unknown columns are rejected. |
| **Custom JSON Schema** | Enter a JSON Schema for one table row. |

Automatic inference uses the column names and types of the sample table and allows nulls in columns where a null was observed. It requires a sample with at least one row.

## Error message

Set **Error message** to identify the validation point, for example `Orders returned by supplier API`. If a record fails, the run output includes that message followed by the checker name, record number, and schema validation detail.

## Workflow input

Connect the checker directly to one source. If multiple branches feed it, merge them first with Data Fiddler. Data Checker checks its incoming input and passes its workflow data onward without changing records.

Data Checker validates fields and types; it does not coerce or transform values. Use Data Fiddler to edit records before or after the check.

## Example

Consider a table with a fractional quantity.

```json
{
  "table": [
    { "order_id": "A-104", "quantity": 12 },
    { "order_id": "A-105", "quantity": 8.5 }
  ]
}
```

A schema that requires an integer quantity rejects the second row. Both quantities are JSON numbers, so the input satisfies the base table format. The checker reports row 2 and the rule that failed. See [Component Standard](COMPONENT_STANDARD.md) and [User Guide](USER_GUIDE.md).

## Related guides

[Component Catalog](CONNECTORS.md) · [Component Standard](COMPONENT_STANDARD.md) · [Workspaces and Data](WORKSPACES_AND_DATA.md)
