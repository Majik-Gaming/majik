using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Offering;

namespace Majik.Core.Players.Agents;

/// <summary>CR 601.2f-h: a bot's bid for a shared payment uses the same dry
/// cast as a player's offer. The payment prompts still choose the resources.</summary>
internal static class SharedManaPayment
{
    internal static bool CanBid(GameContext game, ICard card, IAlternativeCost? alternative = null) =>
        (TotalCostPayments.KindsOn(card, game.Self).Count > 0 || Assist.Has(card))
        && new OfferDryRun(game, game.Self.Game?.Services.Effects).WhyNotCast(card, alternative, additional: null) is null;
}
