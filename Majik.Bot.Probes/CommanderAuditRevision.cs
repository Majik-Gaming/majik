using System.Reflection;
using Majik.Bot.Decks.Commander;
using Majik.Core.Api;
using Majik.Core.CardData;

namespace Majik.Bot.Probes;

/// <summary>Requires the executable and every engine assembly used by the audit to identify one Git revision.</summary>
public static class CommanderAuditRevision
{
    public static string Require(string expected, Assembly executable)
    {
        Assembly[] assemblies =
        [
            executable, typeof(CommanderAdmission).Assembly, typeof(BotCommanderDeckCatalog).Assembly,
            typeof(GameFacade).Assembly, typeof(EmbeddedCardRepository).Assembly, typeof(DefinitionPackMarker).Assembly,
        ];
        return Require(expected, assemblies.Select(assembly => (assembly.GetName().Name!,
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)));
    }

    internal static string Require(string expected, IEnumerable<(string Assembly, string? Version)> versions)
    {
        expected = Normalize(expected);

        foreach (var (assembly, version) in versions)
        {
            var separator = version?.IndexOf('+') ?? -1;
            if (separator < 0)
                throw new InvalidDataException($"{assembly} has no build revision. Build with -p:MajikStampCommit=true.");
            if (!version.AsSpan(separator + 1).Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{assembly} does not identify the requested build revision.");
        }
        return expected;
    }

    internal static string Normalize(string expected)
    {
        if (expected.Length != 40 || !expected.All(Uri.IsHexDigit))
            throw new InvalidDataException("The expected revision must be a full 40-character Git commit SHA.");
        return expected.ToLowerInvariant();
    }
}
