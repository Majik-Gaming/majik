using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>
/// CR 702.34a / 118.9 — the bot's candidates for a flashback an effect gave a
/// card (Snapcaster Mage): the offer's own list
/// (<see cref="CastOptions.Granted"/>), so one for each spell of the card at
/// that spell's cost, less the back face of a double-faced card, which no
/// alternative cost alone names.
/// </summary>
public sealed class RuntimeFlashbackAltCostProbe : IAlternativeCostProbe
{
    public IEnumerable<IAlternativeCost> CandidatesFor(ICard card, Player caster, GameContext ctx) =>
        card is Card concrete
            ? GrantedCandidates.Of(concrete, caster, ctx, CastOptions.FlashbackKind)
            : [];
}

internal static class GrantedCandidates
{
    public static IEnumerable<IAlternativeCost> Of(Card card, Player caster, GameContext ctx, string kind) =>
        CastOptions.Granted(card, caster, ctx)
            .Where(o => o.Kind == kind && o.BackFace != true && o.Additional is null)
            .Select(o => o.Alternative!);
}
