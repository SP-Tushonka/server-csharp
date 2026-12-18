using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LootDumpProcessor.Utils;

public static class ServerJson
{
    private static readonly JsonSerializerOptions _writeOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NewLine = "\n",
    };

    /// <summary>
    ///     Write a changed server file in the format the server's files use
    /// </summary>
    /// <param name="node">Changed content of the file</param>
    /// <param name="original">Text of the file before the change</param>
    /// <returns>New text of the file</returns>
    public static string Write(JsonNode node, string original)
    {
        // Keep whatever the file ended with, some end without a newline
        return node.ToJsonString(_writeOptions) + original[original.TrimEnd('\r', '\n').Length..];
    }
}
