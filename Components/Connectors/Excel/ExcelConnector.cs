using System.IO;
using System.Globalization;
using System.Text.Json.Nodes;
using ClosedXML.Excel;

namespace IncoConnector;

public sealed class ExcelConnector(ConnectorInstance config) : ConnectorBase<ExcelSettings>(config)
{
    public override string TypeName => "excel";
    public override TimeSpan OperationTimeout => TimeSpan.FromSeconds(Math.Max(1, Settings.ReadTimeoutSeconds));

    public override JsonObject FetchJson() => new() { ["table"] = ReadRows(false, CancellationToken.None) };

    public override async Task<JsonArray> FetchPipelineInputAsync(WorkflowData input, CancellationToken token) =>
        await Task.Run(() => ReadRows(true, token), token).WaitAsync(OperationTimeout, token);

    private JsonArray ReadRows(bool nativeTypes, CancellationToken token)
    {
        var source = AppPaths.Resolve(Settings.FilePath);
        var sheetName = Settings.SheetName;
        var headerRow = Math.Max(1, Settings.HeaderRow);
        var removeEmptyColumns = Settings.RemoveEmptyColumns;
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source)) throw new FileNotFoundException($"Excel file not found: {source}");
        if (Path.GetExtension(source).ToLowerInvariant() is not (".xlsx" or ".xlsm")) throw new InvalidOperationException("The C# Excel connector supports .xlsx and .xlsm files.");

        using var workbook = new XLWorkbook(source);
        var worksheet = string.IsNullOrWhiteSpace(sheetName) ? workbook.Worksheets.First() : workbook.Worksheet(sheetName);
        var range = worksheet.RangeUsed();
        var records = new JsonArray();
        if (range is null) return records;

        var firstColumn = range.FirstColumn().ColumnNumber();
        var lastColumn = range.LastColumn().ColumnNumber();
        var lastRow = range.LastRow().RowNumber();
        var headers = new List<(int Column, string Name)>();
        for (var column = firstColumn; column <= lastColumn; column++)
        {
            var header = worksheet.Cell(headerRow, column).GetFormattedString().Trim();
            if (string.IsNullOrWhiteSpace(header))
                // Distinguish blank headers in the preview while keeping them invalid in a final table.
                header = nativeTypes ? "\t" + Convert.ToString(column, 2).Replace('0', ' ').Replace('1', '\t') : $"Column{column}";
            if (!removeEmptyColumns || ColumnHasValue(worksheet, column, headerRow + 1, lastRow)) headers.Add((column, header));
        }
        if (headers.Select(header => header.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Count)
            throw new InvalidOperationException("Worksheet columns must have unique names. Update the header row in Excel.");

        for (var rowNumber = headerRow + 1; rowNumber <= lastRow; rowNumber++)
        {
            token.ThrowIfCancellationRequested();
            var rowObject = new JsonObject();
            var hasValue = false;
            foreach (var (column, name) in headers)
            {
                var cell = worksheet.Cell(rowNumber, column);
                var text = cell.GetFormattedString();
                if (!string.IsNullOrWhiteSpace(text)) hasValue = true;
                rowObject[name] = !nativeTypes ? JsonValue.Create(text) : cell.DataType switch
                {
                    XLDataType.Blank => null,
                    XLDataType.Boolean => JsonValue.Create(cell.GetBoolean()),
                    XLDataType.Number => ConnectorPipeline.SourceValue(cell.GetDouble()),
                    XLDataType.DateTime => ConnectorPipeline.SourceValue(cell.GetDateTime()),
                    XLDataType.TimeSpan => JsonValue.Create(cell.GetTimeSpan().ToString("c", CultureInfo.InvariantCulture)),
                    _ => JsonValue.Create(text)
                };
            }
            if (hasValue) records.Add(rowObject);
        }
        return records;
    }

    private static bool ColumnHasValue(IXLWorksheet worksheet, int column, int firstRow, int lastRow)
    {
        for (var row = firstRow; row <= lastRow; row++)
            if (!string.IsNullOrWhiteSpace(worksheet.Cell(row, column).GetFormattedString())) return true;
        return false;
    }
}

public sealed class ExcelConnectorDefinition : ConnectorDefinition<ExcelSettings>
{
    public override bool AcceptsData => false;
    public override string Type => "excel";
    public override string DisplayName => "Excel workbook";
    public override string HelpText => "Reads the selected workbook sheet and writes its rows to the configured JSON output.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[]
    {
        new ConfigField("file_path", "Excel file", FieldKind.File, true, FileFilter: "Excel files (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|All files (*.*)|*.*"),
        new ConfigField("sheet_name", "Sheet name", FieldKind.Text),
        new ConfigField("header_row", "Header row", FieldKind.Integer),
        new ConfigField("remove_empty_columns", "Remove empty columns", FieldKind.Boolean),
        new ConfigField("read_timeout_seconds", "Read timeout (seconds)", FieldKind.Integer)
    };
    public override ConnectorBase Create(ConnectorInstance instance) => new ExcelConnector(instance);
}
