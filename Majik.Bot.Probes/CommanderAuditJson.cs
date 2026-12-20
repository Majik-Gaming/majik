using System.Text.Json;
using System.Text.Json.Serialization;
using Majik.Core.Rules;

namespace Majik.Bot.Probes;

public static class CommanderAuditJson
{
    internal static readonly JsonSerializerOptions Strict = new()
    {
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static JsonSerializerOptions Reports { get; } = new(Strict)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new ProblemKindConverter() },
    };

    static CommanderAuditJson() => Reports.MakeReadOnly(populateMissingResolver: true);

    internal static async Task<T?> ReadReportAsync<T>(Stream input, Action<JsonElement, T>? check = null) where T : class
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(input,
                new JsonDocumentOptions { AllowDuplicateProperties = false }).ConfigureAwait(false);
            var root = document.RootElement;
            var report = root.Deserialize<T>(Reports);
            if (report is not null) check?.Invoke(root, report);
            return report;
        }
        catch (InvalidOperationException exception)
        {
            // JsonDocument can throw this while decoding a malformed escaped property name.
            throw new JsonException("The report has an invalid JSON property or value.", exception);
        }
    }

    private sealed class ProblemKindConverter : JsonConverter<DeckProblemKind>
    {
        private static readonly Dictionary<string, DeckProblemKind> Names =
            Enum.GetValues<DeckProblemKind>().ToDictionary(kind => Enum.GetName(kind)!, StringComparer.Ordinal);

        public override DeckProblemKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && reader.GetString() is { } name && Names.TryGetValue(name, out var kind)
                ? kind
                : throw new JsonException("Each deck problem kind must be one declared name.");

        public override void Write(Utf8JsonWriter writer, DeckProblemKind value, JsonSerializerOptions options) =>
            writer.WriteStringValue(Enum.GetName(value) ?? throw new JsonException("Unknown deck problem kind."));
    }
}
