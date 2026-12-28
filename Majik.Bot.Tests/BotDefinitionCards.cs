using System.Reflection;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Bot.Tests;

/// <summary>The declaration cohort for the bot guards that play definitions under CardData.Defined.</summary>
internal static class BotDefinitionCards
{
    private static readonly Lazy<HashSet<string>> HandWritten = new(() =>
        GeneratedCardInventory.HandWrittenTypes
            .Where(type => type.Namespace?.StartsWith("Majik.Core.CardData.Defined", StringComparison.Ordinal) == true)
            .SelectMany(type => type.GetCustomAttributes<CardNameAttribute>().Select(attribute => attribute.Name))
            .ToHashSet(StringComparer.Ordinal));

    internal static IEnumerable<CardDefinition> InDefinedNamespace() =>
        NamedCardFactory.GeneratedDefinitionNames
            .Where(name => GeneratedCardInventory.Contains(name) || HandWritten.Value.Contains(name))
            .Select(NamedCardFactory.RequireDefinition);
}
