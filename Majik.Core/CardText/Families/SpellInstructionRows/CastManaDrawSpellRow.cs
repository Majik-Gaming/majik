using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Draw for the number of colors paid, followed by life loss for that same amount or by a fixed discard
/// (CR 106.1, 121.2, 601.2h, 608.2c, 707.10).</summary>
internal sealed class CastManaDrawSpellRow : SpellInstructionRow
{
    private const string Label = "converge — ";
    private const string Colors = ", where X is the number of colors of mana spent to cast this spell";
    private const string Life = "You draw X cards and lose X life";
    private const string Discard = "Draw X cards" + Colors + ". Then discard ";
    private static readonly QuantityDef.CastManaSpent.Colors Count = new();

    internal override string Id => "cast-mana-draw";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Converge — ", StringComparison.Ordinal)
        && paragraph.Contains(Colors, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        if (text == Label + Life + Colors)
            return With(new EffectDef.LoseLife(LifeLosers.You, Count));
        return text.StartsWith(Label + Discard, StringComparison.Ordinal)
            && CardCount.Read(text.AsSpan((Label + Discard).Length)) is { } count
            ? With(new EffectDef.Discard(count)) : null;
    }

    private static EffectDef With(EffectDef next) =>
        new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(Count), next));

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell)
    {
        if (spell is not
            {
                Targets.Count: 0,
                Effect: EffectDef.Sequence { Steps: [EffectDef.Draw { Count: QuantityDef.CastManaSpent.Colors }, var next] },
            } || spell.Effect.GetType() != typeof(EffectDef.Sequence)) return null;
        if (next is EffectDef.LoseLife { Who: LifeLosers.You, Amount: QuantityDef.CastManaSpent.Colors })
            return Label + Life + Colors;
        return next is EffectDef.Discard { UnlessKind: null } discard && CardCount.Words(discard.Count) is { } cards
            ? Label + Discard + cards : null;
    }
}
