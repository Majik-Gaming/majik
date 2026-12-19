using System.Text.Json;
using System.Text.Json.Serialization;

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
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    static CommanderAuditJson() => Reports.MakeReadOnly(populateMissingResolver: true);
}
