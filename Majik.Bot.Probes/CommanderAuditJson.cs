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
        Converters = { new DeclaredEnumConverter<DeckProblemKind>() },
    };

    static CommanderAuditJson() => Reports.MakeReadOnly(populateMissingResolver: true);

    public static async Task<CommanderAuditReport> ReadAggregateAsync(Stream input) =>
        await ReadReportAsync<CommanderAuditReport>(input, CheckMetadata).ConfigureAwait(false)
        ?? throw new InvalidDataException("An aggregate audit report is required.");

    private static void CheckMetadata(JsonElement root, CommanderAuditReport aggregate)
    {
        if (aggregate.Decks is null || aggregate.Decks.Any(row => row is null) ||
            !root.TryGetProperty("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number ||
            !schema.TryGetInt32(out var version) || version != aggregate.SchemaVersion ||
            !BooleanMatches(root, "allReady", aggregate.AllReady) || !BooleanMatches(root, "gamesVerified", false) ||
            root.GetProperty("decks").EnumerateArray().Where((row, i) =>
                !BooleanMatches(row, "admitted", aggregate.Decks[i].Admitted)).Any())
            throw new InvalidDataException("The aggregate audit has inconsistent or unsupported metadata.");
    }

    private static bool BooleanMatches(JsonElement element, string name, bool expected) =>
        element.TryGetProperty(name, out var property) &&
        property.ValueKind == (expected ? JsonValueKind.True : JsonValueKind.False);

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

    internal sealed class DeclaredEnumConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        private static readonly Dictionary<string, T> Names =
            Enum.GetValues<T>().ToDictionary(value => Enum.GetName(value)!, StringComparer.Ordinal);

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && reader.GetString() is { } name && Names.TryGetValue(name, out var value)
                ? value
                : throw new JsonException("An enum value must be one declared name.");

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(Enum.GetName(value) ?? throw new JsonException("Unknown enum value."));
    }
}
