using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A mandatory discard with a draw conditional on that discard (CR 608.2c, 701.9a).</summary>
internal sealed class DiscardThenDrawRow : TriggerInstructionRow
{
    internal override string Id => "discard-then-draw";
    private const string NamesPlayer = "that player discards a card at random. If the player does, they draw ";

    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.DiscardThenDraw { DamagedPlayer: null };

    internal override TriggerOffer Needs(EffectDef effect) =>
        NamedPlayerWords.Needs(((EffectDef.DiscardThenDraw)effect).DamagedPlayer);
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.DiscardThenDraw),
        InstructionHost.TriggerMode, ["discard a card. If you do, draw "]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.DiscardThenDraw;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.DiscardThenDraw { DamagedPlayer.Wording: EventPlayerWording.ThatPlayer };

    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) => phrase.Text switch
    {
        "discard a card. If you do, draw a card" => new EffectDef.DiscardThenDraw(new EffectDef.Draw(QuantityDef.Of(1))),
        "discard a card. If you do, draw two cards" => new EffectDef.DiscardThenDraw(new EffectDef.Draw(QuantityDef.Of(2))),
        _ => null,
    };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith(NamesPlayer, StringComparison.Ordinal)
            && DrawnCards.Read(phrase.Text.AsSpan(NamesPlayer.Length)) is QuantityDef.Fixed { Value: 1 or 2 } count
            ? new EffectDef.DiscardThenDraw(new EffectDef.Draw(count)) { DamagedPlayer = new() } : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.DiscardThenDraw { DamagedPlayer: not null } redraw
            ? NamesPlayer + DrawnCards.Words(redraw.Then.Count)
            : DiscardThenDrawSpellFamily.PrintInstruction(effect)?.TrimEnd('.');
}
