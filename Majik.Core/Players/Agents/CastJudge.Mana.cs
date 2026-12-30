using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    /// <summary>
    /// CR 106.4, 117.1a, 601.2. Hold a spell that only makes temporary mana unless it enables a worthwhile
    /// cast this step. Use the ordinary cast stages so targets, alternative costs, convoke, delve and
    /// restricted mana count in the forecast just as they do in the offer.
    /// </summary>
    internal static bool AddsManaForNothing(GameContext game, ICard card, SpellDefinition definition, bool free = false,
        IAlternativeCost? alternative = null) =>
        definition.Effect?.ManaForThisStep(game.Self, card, game.AllPlayers) is { } mana
        && !EnablesCast(game, card, mana, free, alternative);

    private static bool EnablesCast(GameContext game, ICard card, IReadOnlyList<ManaCost> mana, bool free,
        IAlternativeCost? alternative)
    {
        var self = game.Self;
        var payment = PaymentContext.For(self);
        var pool = self.ManaPool;
        List<Abilities.IManaAbility>? spent = null;
        if (!free)
        {
            var cost = TotalCost.ForCast(card, self, game.AllPlayers, alternative, activePlayer: game.ActivePlayer);
            if (Payment.PoolAfterPayment(cost, payment, out spent) is not { } remaining) return false;
            pool = remaining;
        }

        // CR 601.2g-h. The activations and the mana they leave are a forecast only.
        bool Available(Abilities.IManaAbility ability)
        {
            if (spent is not null)
                foreach (var used in spent)
                    if (ReferenceEquals(used.Source, ability.Source)) return false;
            return true;
        }

        var now = new OfferDryRun(game, payment.Layers);
        var ways = CastOptions.Candidates(self, game).Where(way => !ReferenceEquals(way.Card, card)
            && way.Kind != CastOptions.SuspendKind && !way.ManaCost.IsZero).ToArray();
        foreach (var amount in mana)
        {
            var future = pool.Add(ManaUnit.Of(amount, ManaUnit.SourceOf(card), ManaDuration.Step));
            HashSet<ICard>? used = null;
            while (true)
            {
                var after = new OfferDryRun(game, payment.Layers,
                    mana: new ManaAvailability.Forecast(payment, future, Available));
                (ICard Card, ManaPool Pool)? next = null;
                foreach (var way in ways)
                {
                    if (used?.Contains(way.Card) == true || after.Inspect(way) is not { Total: { } total } cast
                        || OnlyPreparesACast(cast.Definition.Effect)) continue;
                    if (cast.Definition.Effect?.ManaForThisStep(self, way.Card, game.AllPlayers) is { } more)
                    {
                        // A chain must end in a useful cast. Follow one increasing budget, each card at most once,
                        // and never assume a sacrifice or another activation to pay for the next mana spell.
                        if (next is null && way.Alternative is null && total.Additional.IsEmpty && more is [var output]
                            && Payment.PoolAfterPayment(future, total) is { } left
                            && left.Total + output.CheapestTotal > future.Total)
                            next = (way.Card, left.Add(ManaUnit.Of(output, ManaUnit.SourceOf(way.Card), ManaDuration.Step)));
                        continue;
                    }
                    if (!way.ManaCost.HasX && now.Inspect(way) is not null) continue;
                    if (As(game, way.Card, way.Alternative, way.BackFace == true, way.Additional,
                        view => WorthMaking(view, way.Card, way.Alternative, free: false)))
                        return true;
                }
                if (next is not { } following) break;
                (used ??= []).Add(following.Card);
                future = following.Pool;
            }
        }
        return false;
    }
}
