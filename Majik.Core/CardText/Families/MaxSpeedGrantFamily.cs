using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>CR 702.178. Read the granted ability using the same host and readers as a standalone line.</summary>
public sealed class MaxSpeedGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public MaxSpeedGrantFamily() : base("max-speed", "CR 702.178a", "CR 702.178b") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360861733",
    };

    protected override IReadOnlyList<string> RequiredWords { get; } = [SpeedRules.MaxSpeedPrefix];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.IsGrouped || !printed.Text.StartsWith(SpeedRules.MaxSpeedPrefix, StringComparison.Ordinal)) return null;
        var body = printed.Text[SpeedRules.MaxSpeedPrefix.Length..];
        return ReadInner(card, body) is not null ? new(Name, Uri.EscapeDataString(body)) : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        var body = Uri.UnescapeDataString(reading.Parameters);
        return body.Length > 0 && Uri.EscapeDataString(body) == reading.Parameters
            ? SpeedRules.MaxSpeedPrefix + body : null;
    }

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (base.UnciteCore(citation, card) is not { } reading) return null;
        var body = Uri.UnescapeDataString(reading.Parameters);
        if (card is not null) return ReadInner(card, body) is null ? null : reading;
        string[] hosts = ["Creature", "Artifact", "Land", "Enchantment", "Artifact — Vehicle", "Planeswalker", "Battle"];
        return hosts.Any(type => ReadInner(new CardEntity { Name = reading.Self ?? "Fixture", TypeLine = type }, body) is not null)
            ? reading : null;
    }

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading)
    {
        if (TryRender(reading) is not { } line
            || ReadInner(card, line[SpeedRules.MaxSpeedPrefix.Length..]) is not { } children) return null;
        var paragraph = PrintedLines.Of(card).FirstOrDefault(printed => printed.Text == line);
        var frame = new MaxSpeedDef(children);
        if (paragraph is not null) frame = frame with { SourceParagraph = new(paragraph.Number, paragraph.Text) };
        return Seq.Of<AbilityDef>(frame);
    }

    private static Seq<AbilityDef>? ReadInner(CardEntity host, string body)
    {
        // Do not read a second grant or allow a clause to escape its own printed paragraph.
        if (body.Length == 0 || body.StartsWith(SpeedRules.MaxSpeedPrefix, StringComparison.Ordinal)) return null;
        var isolated = new CardEntity
        {
            Name = host.Name, TypeLine = host.TypeLine, Layout = host.Layout, ManaCost = host.ManaCost,
            Power = host.Power, Toughness = host.Toughness, OracleText = body,
        };
        if (QuotedAbility.ReadPermanentLine(isolated, body) is not { Abilities.Count: > 0 } inner) return null;
        return new Seq<AbilityDef>(inner.Abilities.Select(ability => ability is FrameDef frame
            ? frame with { SourceParagraph = null } : ability));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not MaxSpeedDef grant) return null;
        var children = grant.Abilities.Select((child, index) => AbilitySource.Write(cardName, index, child, AbilitySource.Writers)).ToArray();
        var calls = string.Concat(children.Select(child => "." + child.Call));
        var namespaces = children.Where(child => !child.Namespaces.IsDefaultOrEmpty).SelectMany(child => child.Namespaces)
            .Append("Majik.Core.Definitions").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return AbilitySourceCall.Needing($"WithMaxSpeed(static ability => ability{calls})", [.. namespaces]);
    }
}
