using System.Text;
using System.Text.Json;
using Majik.Core.Definitions.Storage;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: Majik.DefinitionPack.Tool <input-list> <output-pack>");
    return 1;
}

var (list, output) = (args[0], args[1]);
var path = list;
var temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
var utf8 = new UTF8Encoding(false, true);

try
{
    var pack = DefinitionPackWriter.Write(ReadInputs());
    path = output;
    if (!File.Exists(output) || !File.ReadAllBytes(output).AsSpan().SequenceEqual(pack))
    {
        File.WriteAllBytes(temporary, pack);
        File.Move(temporary, output, overwrite: true);
    }
    return 0;
}
catch (JsonException error)
{
    return Diagnostic(error, (error.LineNumber ?? 0) + 1, (error.BytePositionInLine ?? 0) + 1);
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException
                              or DecoderFallbackException or InvalidOperationException or OverflowException)
{
    return Diagnostic(error);
}
finally
{
    if (File.Exists(temporary))
        File.Delete(temporary);
}

IEnumerable<DefinitionPackWriter.Input> ReadInputs()
{
    // The first field drives MSBuild invalidation. The writer only needs the path.
    foreach (var row in File.ReadLines(list))
    {
        path = row.StartsWith("mtime|", StringComparison.Ordinal) ? row[(row.IndexOf('|', 6) + 1)..] : row;
        const string suffix = ".def.json";
        if (!path.EndsWith(suffix, StringComparison.Ordinal))
            throw new FormatException("Expected a .def.json file.");
        var text = File.ReadAllBytes(path);
        _ = utf8.GetCharCount(text);
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        var key = Path.GetFileName(path)[..^suffix.Length];
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String)
            throw new FormatException("Expected a definition envelope with a string name.");
        yield return new(key, name.GetString()!, text);
    }
}

int Diagnostic(Exception error, long line = 1, long column = 1)
{
    Console.Error.WriteLine($"{path}({line},{column}): error MJP001: {error.Message.ReplaceLineEndings(" ")}");
    return 1;
}
