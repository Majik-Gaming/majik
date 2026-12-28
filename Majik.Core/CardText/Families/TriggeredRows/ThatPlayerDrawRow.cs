using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"That player draws" names the event's player. Additional cards are separate draws by that player
/// (CR 121.2, 504.1, 603.2), each through the ordinary draw replacement path.</summary>
internal sealed class ThatPlayerDrawRow : TriggerInstructionRow
{
    private const string Draws = "that player draws ";

    internal override string Id => "that-player-draw";

    internal override bool Records(EffectDef effect) => effect is EffectDef.PlayersDraw { Who: Drawers.TriggeringPlayer };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.PlayersDraw
        { Who: Drawers.TriggeringPlayer, Count: QuantityDef.Fixed count, CountedByDrawer: false }
        && CardCount.Words(count.Value) is not null;
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Player;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Draws, StringComparison.Ordinal)) return null;
        var words = phrase.Text.AsSpan(Draws.Length);
        var additional = words.Contains(" additional ", StringComparison.Ordinal);
        return CardCount.Read(words, additional: additional) is { } count
            ? new EffectDef.PlayersDraw(new Drawers.TriggeringPlayer(), QuantityDef.Of(count), Additional: additional)
            : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.PlayersDraw { Count: QuantityDef.Fixed count, Additional: var additional }
        && CardCount.Words(count.Value, additional: additional) is { } cards ? Draws + cards : null;
}
