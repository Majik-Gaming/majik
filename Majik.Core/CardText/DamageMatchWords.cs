using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

/// <summary>Live endpoints named by damage instructions (CR 109.2, 120.1, 609.7b).</summary>
internal static class DamageMatchWords
{
    internal static DamageEndpoint? Recipient(string words) => words switch
    {
        "" or "a permanent or player" => DamageEndpoint.Any,
        "you" => new(DamageEndpointKind.You),
        "players" => new(DamageEndpointKind.Players),
        "~" => new(DamageEndpointKind.Self),
        "enchanted creature" or "equipped creature" => new(DamageEndpointKind.Attached),
        _ when words.StartsWith("you and ", StringComparison.Ordinal) => Group(words[8..], DamageEndpointKind.YouAndFiltered),
        _ when words.StartsWith("you or ", StringComparison.Ordinal) => Group(words[7..], DamageEndpointKind.YouAndFiltered),
        _ => Group(words, DamageEndpointKind.Filtered),
    };

    internal static DamageEndpoint? Source(string words)
    {
        switch (words)
        {
            case "" or "a source" or "sources": return DamageEndpoint.Any;
            case "~": return new(DamageEndpointKind.Self);
            case "enchanted creature" or "equipped creature": return new(DamageEndpointKind.Attached);
            case "creatures blocking it": return new(DamageEndpointKind.BlockingSelf);
            case "creatures it's blocking": return new(DamageEndpointKind.BlockedBySelf);
            case "creatures with first strike":
                return new(DamageEndpointKind.Permanent, ObjectFilter.Is(CardType.Creature) & ObjectFilter.HasKeyword("First strike"));
            case "a spell": return new(DamageEndpointKind.Spell);
            case "spells that target it": return new(DamageEndpointKind.SpellTargetingSelf);
            case "instant and sorcery spells":
                return new(DamageEndpointKind.Spell, ObjectFilter.Is(CardType.Instant) | ObjectFilter.Is(CardType.Sorcery));
        }
        var (noun, controller) = words switch
        {
            _ when words.EndsWith(" an opponent controls", StringComparison.Ordinal) =>
                (words[..^" an opponent controls".Length], ObjectFilter.AnOpponentControls),
            _ when words.EndsWith(" you don't control", StringComparison.Ordinal) =>
                (words[..^" you don't control".Length], !ObjectFilter.YouControl),
            _ when words.EndsWith(" you control", StringComparison.Ordinal) =>
                (words[..^" you control".Length], ObjectFilter.YouControl),
            _ => (words, null),
        };
        if (SourceQuality(noun) is { } quality)
            return new(DamageEndpointKind.Filtered, controller is null ? quality : quality & controller);

        if (Group(noun, DamageEndpointKind.Permanent) is not { Filter: { } filter } group
            || !DamageMatch.SupportsSourceFilter(filter)) return null;
        return controller is null ? group : group with { Filter = filter & controller };
    }

    private static ObjectFilter? SourceQuality(string noun)
    {
        if (noun == "a source" || noun == "sources") return ObjectFilter.Any;
        var words = noun.Split(' ');
        var quality = words switch
        {
            [var article, var type, "source"] when LineText.Article(type) == article => type,
            [var type, "sources"] => type,
            _ => null,
        };
        if (quality is null) return null;
        if (Enum.TryParse<ManaColor>(quality, ignoreCase: true, out var value)
            && value is ManaColor.White or ManaColor.Blue or ManaColor.Black or ManaColor.Red or ManaColor.Green
            && value.ToString().ToLowerInvariant() == quality) return ObjectFilter.Is(value);
        // CR 609.7a: a source with the given quality can be a permanent, a spell, or an object in another zone.
        return PermanentPhrase.Read($"{LineText.Article(quality)} {quality}")?.What is { } filter
            && DamageMatch.SupportsSourceFilter(filter) ? filter : null;
    }

    private static DamageEndpoint? Group(string words, DamageEndpointKind endpoint)
    {
        var singular = words.StartsWith("a ", StringComparison.Ordinal) || words.StartsWith("an ", StringComparison.Ordinal)
            || words.StartsWith("another ", StringComparison.Ordinal);
        var other = words.StartsWith("another ", StringComparison.Ordinal);
        var noun = singular ? words[(words.IndexOf(' ') + 1)..] : words;
        var filter = AffectedGroupFamily.ReadLiveDeclarationGroup(noun, each: singular);
        if (filter is null || !LiveDefinition.SupportsStatic(filter)
            || singular && !other && LineText.Article(noun) != words[..words.IndexOf(' ')]) return null;
        return new(endpoint, other ? filter & ObjectFilter.Other : filter);
    }

    internal static string? WriteSource(DamageMatch match, DefinitionSourceWriter writer)
    {
        var from = EndpointSource(match.From, writer);
        var to = EndpointSource(match.To, writer);
        return from is null || to is null ? null : $"new DamageMatch({from}, {to}, DamageKind.{match.Kind}, "
            + (match.EitherEnd ? "true)" : "false)")
            + (match.Relation == DamagePairRelation.Any ? "" : $" {{ Relation = DamagePairRelation.{match.Relation} }}");
    }

    private static string? EndpointSource(DamageEndpoint endpoint, DefinitionSourceWriter writer)
    {
        var filter = endpoint.Filter is { } what ? writer.Filter(what) : "";
        if (filter is null) return null;
        var arguments = filter.Length == 0 ? "" : $", {filter}";
        if (endpoint.Slot != 0) arguments += $", Slot: {DefinitionLiterals.Number(endpoint.Slot)}";
        return $"new DamageEndpoint(DamageEndpointKind.{endpoint.Kind}{arguments})";
    }
}
