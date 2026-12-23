using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Draw X cards.": the spell's controller draws as many as the X announced for it (CR 107.3a, 121.1, 121.2). The
/// printed numbers one to five are <see cref="DrawCardsFamily"/>'s lines.</summary>
internal sealed class DrawSpellRow : SpellInstructionRow
{
    private const string Words = "draw X cards";

    internal override string Id => "draw";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Draw X ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text == Words ? new EffectDef.Draw(QuantityDef.AnnouncedX) : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.Draw draw } && draw.Count == QuantityDef.AnnouncedX;

    internal override string Render(SpellDef spell) => Words;
}
