using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 601.3, 118.8–9, 702.81a, 702.133a. A card's own permission and price for casting it from the graveyard.</summary>
public sealed class PricedGraveyardCastFamily() : WholeLineFamily(FamilyName, "CR 601.3", "CR 118.8", "CR 118.9",
    "CR 601.2h", "CR 702.81a", "CR 702.133a")
{
    public const string FamilyName = "priced-graveyard-cast";
    private const string Begin = "You may cast ";
    private const string By = " from your graveyard by ";
    private const string Additional = " in addition to paying its other costs.";
    private const string Instead = " rather than paying its mana cost.";

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (text is not ("Retrace" or "Jump-start") && !text.StartsWith(Begin, StringComparison.Ordinal)
            && !text.Contains(" — " + Begin, StringComparison.Ordinal)) return null;
        if (card is null || !LineText.HasOneFace(card) || card.Faces.Count != 0) return null;
        var reading = new LineReading(Name, text);
        if (PrintLine(reading) != text) return null;
        // Keep the citations of formerly released cards.
        if (text.StartsWith(Begin + "this card" + By + "exiling ", StringComparison.Ordinal)
            && text.EndsWith(" from your graveyard" + Additional, StringComparison.Ordinal)
            && ReadPrice(reading) is { Costs: [CostDef.ExileGraveyardCards { Other: false } exile] })
            return reading with { Parameters = exile.Noun };
        return reading;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (ReadPrice(reading) is not { } way) return null;
        if (reading.Parameters is "Retrace" or "Jump-start") return reading.Parameters;
        if (!reading.Parameters.Contains(Begin, StringComparison.Ordinal))
            return Begin + "this card" + By + "exiling " + reading.Parameters + " from your graveyard" + Additional;

        var at = reading.Parameters.IndexOf(By, StringComparison.Ordinal);
        var additions = way.Additions().Select(part => ToGerund(CastCostRows.Print(part)!));
        var payment = way.InsteadOfMana is { } mana ? additions.Prepend("paying " + mana) : additions;
        return reading.Parameters[..at] + By + string.Join(" and ", payment)
            + (way.InsteadOfMana is null ? Additional : Instead);
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        ReadPrice(reading) is { } way ? Seq.Of<AbilityDef>(way) : null;

    private static CastWayDef? ReadPrice(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        var text = reading.Parameters;
        if (text is "Retrace" or "Jump-start")
        {
            var cost = CastCostRows.ReadPart(text == "Retrace" ? "discard a land card" : "discard a card")!;
            return new(Seq.Of(cost), ZoneType.Graveyard, ExileOnExit: text == "Jump-start", CastKeyword: text);
        }

        if (!text.Contains(Begin, StringComparison.Ordinal))
            return CastCostRows.ReadPart("exile " + text + " from your graveyard") is CostDef.ExileGraveyardCards { Other: false } exile
                && exile.Noun == text ? new(Seq.Of<CostDef>(exile), ZoneType.Graveyard) : null;
        var label = text.IndexOf(" — " + Begin, StringComparison.Ordinal);
        var start = label >= 0 ? label + 3 : 0;
        var at = text.IndexOf(By, StringComparison.Ordinal);
        if (!text.AsSpan(start).StartsWith(Begin, StringComparison.Ordinal) || at < start + Begin.Length
            || text[(start + Begin.Length)..at] is not ("this card" or "this creature")) return null;
        var terminal = text.EndsWith(Additional, StringComparison.Ordinal) ? Additional
            : text.EndsWith(Instead, StringComparison.Ordinal) ? Instead : null;
        if (terminal is null || text.Length <= at + By.Length + terminal.Length) return null;

        var words = text[(at + By.Length)..^terminal.Length].Split(" and ", StringSplitOptions.None);
        var parts = new List<CostDef>();
        if (terminal == Instead)
        {
            const string paying = "paying ";
            if (!words[0].StartsWith(paying, StringComparison.Ordinal)
                || !ManaCostFamily.IsFixedCost(words[0][paying.Length..])) return null;
            parts.Add(new CostDef.Mana(words[0][paying.Length..]));
        }
        for (var i = parts.Count; i < words.Length; i++)
        {
            var split = words[i].IndexOf(' ');
            if (split < 0 || FromGerund(words[i][..split]) is not { } verb
                || CastCostRows.ReadPart(verb + words[i][split..]) is not { } cost) return null;
            parts.Add(cost);
        }

        return new(new Seq<CostDef>(parts), ZoneType.Graveyard);
    }

    private static string? FromGerund(string word) => word switch
    {
        "discarding" => "discard",
        "exiling" => "exile",
        "paying" => "pay",
        "sacrificing" => "sacrifice",
        _ => null,
    };

    private static string ToGerund(string words)
    {
        var split = words.IndexOf(' ');
        var verb = words[..split];
        return (verb.EndsWith('e') ? verb[..^1] : verb) + "ing" + words[split..];
    }
}
