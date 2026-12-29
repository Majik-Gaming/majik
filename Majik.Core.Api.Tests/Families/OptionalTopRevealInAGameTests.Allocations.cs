using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalTopRevealInAGameTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task ALongerLibraryAddsNoCardsToTheLookOrQuestions(int count)
    {
        using var game = NewGame(2, Enumerable.Repeat("Island", count).ToArray());
        var source = Prepare(game, game.Alice);
        var looked = game.Alice.Zones.Library.CardsView.Take(2).ToArray();
        game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([], looked));
        game.Script(game.Alice).QueueYesNo(false);
        var decisions = Watch(game);
        var visible = game.Record<CardRevealedEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Ability(source)));
        await game.ResolveAsync();

        Assert.Equal(looked, visible.Select(e => e.Card));
        Assert.All(visible, e => Assert.Same(game.Alice, Assert.Single(e.Viewers!)));
        Assert.Equal(count == 0 ? 0 : 2, decisions.Entries.Count(e => e.Decision.Context.Reason is DecisionReason.Surveil or DecisionReason.May));
        Assert.Equal(count, game.Alice.Zones.Library.CardsView.Count);
        Assert.Equal(2, Counters(source));
    }

    [Fact]
    public void ADrawWithoutAReceiptAllocatesNoMoreThanTheDirectDrawAtEqualState()
    {
        const int seed = 74398;
        const int count = 24;
        var deck = Enumerable.Repeat("Forest", count).ToArray();
        using var baseline = Make();
        using var candidate = Make();
        var resolution = ResolutionContext.For(candidate.Alice, null, candidate.Context(candidate.Alice), null);
        var baselineDeck = baseline.Alice.Zones.Library.CardsView.ToArray();
        var candidateDeck = candidate.Alice.Zones.Library.CardsView.ToArray();

        Assert.Equal(Print(baseline), Print(candidate));
        var (before, after) = AllocationMeasurement.MeasurePairedBytes(
            () => Fx.DrawCardsForTests(baseline.Alice, count),
            () => Fx.DrawCardsAsync(candidate.Alice, count, resolution).GetAwaiter().GetResult(),
            beforeEachPass: () =>
            {
                Restore(baseline, baselineDeck);
                Restore(candidate, candidateDeck);
            });

        after.AtMost(before.ForGrowthBaseline());
        Assert.Equal(count, candidate.Alice.Zones.Hand.CardsView.Count);
        Assert.Equal(Print(baseline), Print(candidate));

        TestGame Make()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return NewGame(2, deck);
        }

        static void Restore(TestGame game, IReadOnlyList<ICard> cards)
        {
            foreach (var card in cards)
                if (card.Zone == ZoneType.Hand) game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Library);
        }

        static string Print(TestGame game) =>
            StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }
}
