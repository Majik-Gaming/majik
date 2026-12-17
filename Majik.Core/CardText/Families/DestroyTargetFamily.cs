using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText;

/// <summary>
/// "Destroy target [permanent types]." as the one line of an instant or sorcery (CR 115.1a, 701.8). The parameters are
/// the card types a permanent of the line may have, in printed order, joined by " or ": "artifact or enchantment".
/// "permanent" and "nonland permanent" are all the types of CR 110.4, and all but land.
/// </summary>
public sealed class DestroyTargetFamily() : WholeLineFamily("destroy-target", "CR 701.8", "CR 115.1a", "CR 110.4"),
    IAbilitySourceWriter
{
    private static readonly string[] Types = ["artifact", "battle", "creature", "enchantment", "land", "planeswalker"];
    private static readonly string Permanent = string.Join(" or ", Types);
    private static readonly string Nonland = string.Join(" or ", Types.Where(t => t != "land"));
    private const string Listed = "listed ";

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.IsInstantOrSorcery(card)) return null;
        var m = Regex.Match(text, @"^Destroy target ([a-z, ]+)\.$", RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        var phrase = m.Groups[1].Value;
        if (phrase == "permanent") return new(Name, Permanent);
        if (phrase == "nonland permanent") return new(Name, Nonland);
        var parts = phrase.Replace(", or ", ", ", StringComparison.Ordinal).Replace(" or ", ", ", StringComparison.Ordinal).Split(", ");
        if (!Valid(parts) || PhraseOf(parts) != phrase) return null;
        // Preserve existing citations. An explicit list can name every nonland type and still take an artifact land.
        var list = string.Join(" or ", parts);
        return new(Name, list == Permanent || list == Nonland ? Listed + list : list);
    }

    private static bool Valid(IReadOnlyList<string> kinds) =>
        kinds.All(Types.Contains) && kinds.Distinct().Count() == kinds.Count;

    private static string[]? ExplicitTypes(string parameters)
    {
        if (parameters == Listed + Permanent || parameters == Listed + Nonland) parameters = parameters[Listed.Length..];
        var kinds = parameters.Split(" or ");
        return Valid(kinds) ? kinds : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Parameters == Permanent) return "Destroy target permanent.";
        if (reading.Parameters == Nonland) return "Destroy target nonland permanent.";
        return ExplicitTypes(reading.Parameters) is { } kinds ? $"Destroy target {PhraseOf(kinds)}." : null;
    }

    private static string PhraseOf(IReadOnlyList<string> kinds) =>
        kinds.Count == 1 ? kinds[0]
        : kinds.Count == 2 ? $"{kinds[0]} or {kinds[1]}"
        : string.Join(", ", kinds.Take(kinds.Count - 1)) + ", or " + kinds[^1];

    public override SpellDef? DefineSpell(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null
        && TargetOf(reading.Parameters) is { } target
            ? SpellFor(target)
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell is { Effect: EffectDef.Destroy, Targets: [var target] } && spell == SpellFor(target)
        && SourceOf(target) is { } source
            ? AbilitySourceCall.Needing($"Spell(static targets => targets.Target({source}),\n"
                + "            new EffectDef.Destroy(new Affected.Target(0)))", NamespacesOf(source))
            : null;

    private static SpellDef SpellFor(TargetSpec target) =>
        new(Seq.Of(target), new EffectDef.Destroy(new Affected.Target(0)));

    private static TargetSpec? TargetOf(string parameters)
    {
        if (parameters == Permanent) return TargetSpec.Permanent();
        if (parameters == Nonland) return TargetSpec.NonlandPermanent();
        if (parameters == "creature") return TargetSpec.CreaturePermanent;
        return ExplicitTypes(parameters) is { } kinds
            ? OfTypes([.. kinds.Select(kind => Enum.Parse<CardType>(kind, ignoreCase: true))])
            : null;
    }

    /// <summary>One permanent of any of <paramref name="types"/>, with the label those types print. A generated definition
    /// names the types only and carries no printed words.</summary>
    internal static TargetSpec OfTypes(params CardType[] types) =>
        new(Selector.Permanents(types.Select(ObjectFilter.Is).Aggregate((left, right) => left | right)), 1, 1, new())
        {
            Description = "target " + PhraseOf([.. types.Select(type => type.ToString().ToLowerInvariant())]),
        };

    // Only the target specs TargetOf makes, so a spec with other terms, counts or rules is written by no one.
    private static string? SourceOf(TargetSpec target)
    {
        if (target == TargetSpec.Permanent()) return "TargetSpec.Permanent()";
        if (target == TargetSpec.NonlandPermanent()) return "TargetSpec.NonlandPermanent()";
        if (target == TargetSpec.CreaturePermanent) return "TargetSpec.CreaturePermanent";
        return target.Filter is ZoneSelector { Zone: ZoneType.Battlefield } selector
            && TypesOf(selector.Filter) is { } types && types.Distinct().Count() == types.Count && OfTypes([.. types]) == target
            ? $"DestroyTargetFamily.OfTypes({string.Join(", ", types.Select(type => $"CardType.{type}"))})"
            : null;
    }

    private static List<CardType>? TypesOf(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: var type } when Types.Contains(type.ToString().ToLowerInvariant()) => [type],
        ObjectFilter.Or(var left, var right) when TypesOf(left) is { } a && TypesOf(right) is { } b => [.. a, .. b],
        _ => null,
    };

    private static string[] NamespacesOf(string source) =>
        source.Contains("CardType.", StringComparison.Ordinal)
            ? ["Majik.Core.CardText", "Majik.Core.Cards.Types"]
            : ["Majik.Core.Targeting"];
}
