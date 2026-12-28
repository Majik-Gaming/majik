using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Each player draws a card", "each player draws two cards", "each opponent draws a card": everybody named draws
/// in turn order and nobody is targeted (CR 115.1, 121.2c).</summary>
internal sealed class PlayersDrawRow : TriggerInstructionRow
{
    private const string EachPlayer = "each player draws ";
    private const string EachOpponent = "each opponent draws a card";

    internal override string Id => "players-draw";

    internal override bool Records(EffectDef effect) => effect is EffectDef.PlayersDraw { Who: not Drawers.TriggeringPlayer };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.PlayersDraw
    {
        Who: Drawers.Each each, Count: QuantityDef.Fixed { Value: var cards }, CountedByDrawer: false, Additional: false,
    } && (each.Group == DamagedPlayers.Each ? cards is 1 or 2 : cards == 1);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (text == EachOpponent)
            return new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Opponents), QuantityDef.Of(1));
        return text.StartsWith(EachPlayer, StringComparison.Ordinal)
            && DrawnCards.Read(text.AsSpan(EachPlayer.Length)) is QuantityDef.Fixed count
            ? new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), count) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var draw = (EffectDef.PlayersDraw)effect;
        return draw.Who is Drawers.Each { Group: DamagedPlayers.Opponents }
            ? EachOpponent : EachPlayer + DrawnCards.Words(draw.Count);
    }
}
