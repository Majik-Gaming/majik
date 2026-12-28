using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CombatDamageToOtherOpponentsThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Hydra Omnivore", 1, OpponentWordings.AnOpponent, 0, 8)]
    [ThreeSeatCase("U.S.S. Prometheus, Prototype", 3, OpponentWordings.AnOpponent, 8, 6)]
    public async Task EitherOpponentCanTakeTheCombatHit(string name, int charges, int amount)
    {
        foreach (var hitLastSeat in new[] { false, true })
        {
            using var game = new TestGame(new(Deck: ["Wastes", "Wastes"]), carol: new());
            var hit = hitLastSeat ? game.Carol : game.Bob;
            var other = hitLastSeat ? game.Bob : game.Carol;
            var source = (Permanent)game.Place(game.Alice, name);
            if (charges > 0) source.Counters.Add(CounterType.Charge, charges);
            source.ClearSummoningSickness();
            var combat = game.Record<CombatDamageDealtEvent>();
            var damage = game.Record<DamageDealtEvent>();
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, hit)]));

            await game.RunTurnAsync(game.Alice);

            Assert.Same(hit, Assert.Single(combat, dealt => dealt.Source == source).TargetPlayer);
            Assert.Same(other, Assert.Single(damage, dealt => dealt.SourceCard == source).TargetPlayer);
            Assert.Equal(20 - amount, hit.LifeTotal);
            Assert.Equal(20 - amount, other.LifeTotal);
            Assert.Equal(20, game.Alice.LifeTotal);
        }
    }
}
