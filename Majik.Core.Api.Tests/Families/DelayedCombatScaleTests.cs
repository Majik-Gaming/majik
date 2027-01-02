using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class DelayedCombatScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task EachRegistrationFiresOnceAndVisitsOnlyItsNamedObject(int count)
    {
        var first = await Play();
        var second = await Play();
        Assert.Equal(first.Fingerprint, second.Fingerprint);
        output.WriteLine($"{count} registrations, {count} firings, {count} named moves. Two runs allocated {first.Bytes:N0} and {second.Bytes:N0} bytes.");

        async Task<(string Fingerprint, long Bytes)> Play()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(487));
            using var game = new TestGame(seed: 487);
            var source = game.Place(game.Alice, "Forest");
            var named = Enumerable.Range(0, count).Select(_ => (Card)game.Place(game.Bob, "Grizzly Bears")).ToArray();
            var bystander = game.Place(game.Bob, "Grizzly Bears");
            var moves = game.Record<CardMovedEvent>();
            var firings = game.Record<TriggeredAbilityTriggeredEvent>();
            var resolution = ResolutionContext.For(game.Alice, null, game.Context(), chosenTargets: null, sourceCard: source);
            if (count == 0)
                AllocationMeasurement.MeasureBytes(() =>
                {
                    for (var i = 0; i < 100; i++)
                        DelayedCombatValue.Departures(game.Alice, [], BlockPlan.None);
                }).AtMost(0);

            var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(async () =>
            {
                using var scope = game.Game.EnterScope();
                foreach (var card in named)
                    DelayedActions.Schedule(resolution, source, game.Alice, About.Objects(card), TokenFateAction.ReturnToHand,
                        TokenFateTiming.EndOfCombat, "Return the named creature at end of combat");
                await game.BeginStepAsync(StepStateType.EndOfCombat);
            });
            Assert.Equal(count, firings.Count(firing => firing.Ability is DelayedTriggeredAbility));
            Assert.Equal(named, moves.Where(move => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Hand)
                .Select(move => (Card)move.Card).OrderBy(card => Array.IndexOf(named, card)));
            Assert.True(bystander.IsPresentOnBattlefield);
            Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
            return (StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount), bytes);
        }
    }
}
