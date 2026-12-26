using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>CR 101.4, 118.12, 121.2c — the whole hand is optional, and the number of cards drawn is fixed.</summary>
internal sealed class OptionalHandRedrawSpellRow : SpellInstructionRow
{
    private const string PrintedStart = "Each player may discard their hand";
    private const string Start = "each player may discard their hand";
    private const string Joined = " and draw ";
    private const string Conditional = ". If they do, they draw ";

    internal override string Id => "optional-hand-redraw";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith(PrintedStart, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text.AsSpan();
        if (!text.StartsWith(Start, StringComparison.Ordinal)) return null;
        var tail = text[Start.Length..];
        if (tail.StartsWith(Joined, StringComparison.Ordinal) && CardCount.Read(tail[Joined.Length..]) is { } drawn)
            return new EffectDef.OptionalHandRedraw(drawn);
        return tail.StartsWith(Conditional, StringComparison.Ordinal)
            && CardCount.Read(tail[Conditional.Length..]) is { } count
            ? new EffectDef.OptionalHandRedraw(count, DiscardIsCost: true) : null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.OptionalHandRedraw redraw }
        && CardCount.Words(redraw.Count) is not null;

    internal override string Render(SpellDef spell)
    {
        var redraw = (EffectDef.OptionalHandRedraw)spell.Effect;
        return Start + (redraw.DiscardIsCost ? Conditional : Joined) + CardCount.Words(redraw.Count);
    }
}
