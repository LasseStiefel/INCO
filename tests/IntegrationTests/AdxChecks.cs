using System.Text.Json;
using SimBridge;

internal static class AdxChecks
{
    public static void Run()
    {
        const string response = """
            [
              {"FrameType":"DataSetHeader","IsProgressive":false,"Version":"v2.0"},
              {"FrameType":"DataTable","TableKind":"QueryProperties","Columns":[],"Rows":[]},
              {"FrameType":"DataTable","TableKind":"PrimaryResult",
               "Columns":[{"ColumnName":"Id","ColumnType":"long"},{"ColumnName":"Flag","ColumnType":"bool"},{"ColumnName":"Note","ColumnType":"string"}],
               "Rows":[[9007199254740993,true,null]]},
              {"FrameType":"DataSetCompletion","HasErrors":false,"Cancelled":false}
            ]
            """;

        using var success = JsonDocument.Parse(response);
        var native = AdxConnector.ReadRows(success.RootElement, true, CancellationToken.None);
        if (native.Count != 1 || native[0]!["Id"]!.GetValue<long>() != 9007199254740993L ||
            native[0]!["Flag"]!.GetValue<bool>() != true || !native[0]!.AsObject().ContainsKey("Note") || native[0]!["Note"] is not null)
            throw new Exception("ADX should preserve scalars and nulls from the primary table.");

        var legacy = AdxConnector.ReadRows(success.RootElement, false, CancellationToken.None);
        if (legacy[0]!["Id"]!.GetValue<string>() != "9007199254740993" || legacy[0]!["Flag"]!.GetValue<string>() != "True")
            throw new Exception("ADX direct fetch should preserve string-valued output.");

        using var failed = JsonDocument.Parse(response.Replace("\"HasErrors\":false", "\"HasErrors\":true"));
        try
        {
            AdxConnector.ReadRows(failed.RootElement, true, CancellationToken.None);
            throw new Exception("ADX accepted partial rows from a failed response.");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Partial rows were discarded", StringComparison.Ordinal))
        {
            Console.WriteLine("PASS: ADX reads primary results and rejects partial query failures");
        }
    }
}
