using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Target nouns shared by the spell's own price and battlefield prices (CR 109.5, 601.2f).</summary>
internal static class CostTargetWords
{
    internal static CostTargetPrice? Read(string words, CardEntity? card = null)
    {
        if (words is "this creature" or "this permanent" or "~") return new(SourceOnly: true);
        if (words == "one or more commanders you control")
            return new(new TargetSpec(Selector.Permanents(new ObjectFilter.IsCommander() & ObjectFilter.YouControl),
                1, 1, TargetRules.None) { Description = words });
        if (words.StartsWith("a ", StringComparison.Ordinal)) words = words[2..];
        else if (words.StartsWith("an ", StringComparison.Ordinal)) words = words[3..];
        else return null;

        var phrase = "target " + words;
        var context = new Phrase(phrase, card);
        if (StackTargetPhrase.ReadSpell(phrase) is { } spell) return new(spell);
        if (GraveyardTargetPhrase.ReadForLibrary(phrase + " from a graveyard", context) is { } grave) return new(grave);
        return new TargetPhraseFamily().Read(context, Grammar.Engine.Start(card)) is { Filter: ZoneSelector } permanent
            ? new(permanent) : null;
    }

    internal static string? Source(CostTargetPrice target, DefinitionSourceWriter writer)
    {
        if (target.Beyond is { } free)
            return $"new CostTargetPrice(Beyond: {DefinitionLiterals.Number(free)}{(target.Strive ? ", Strive: true" : "")})";
        if (target.SourceOnly) return "new CostTargetPrice(SourceOnly: true)";
        if (target.Predicate is not { } spec) return null;
        writer.Namespaces.Add("Majik.Core.Targeting");
        var source = TargetSpecSource.TryWrite(spec, writer);
        if (source is null && spec.Filter is ZoneSelector zone && writer.Filter(zone.Filter) is { } filter)
        {
            writer.Namespaces.Add("Majik.Core.Zones");
            source = $"new TargetSpec(Selector.CardsIn(ZoneType.{zone.Zone}, {filter}), 1, 1, TargetRules.None)"
                + $" {{ Description = {DefinitionLiterals.Literal(spec.Description)} }}";
        }
        return source is null ? null : $"new CostTargetPrice({source})";
    }

    internal static string Condition(CostTargetPrice price)
    {
        var words = price.Predicate!.Description["target ".Length..];
        const string grave = " from a graveyard";
        if (words.EndsWith(grave, StringComparison.Ordinal)) words = words[..^grave.Length];
        return $" if it targets {LineText.Article(words)} {words}";
    }
}
