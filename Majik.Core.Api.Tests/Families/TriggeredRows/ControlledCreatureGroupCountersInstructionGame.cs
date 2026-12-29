using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ControlledCreatureGroupCountersInstructionGame : TriggerInstructionGame
{
    internal const string Placement = "put a +1/+1 counter on each creature you control";
    private const string OtherCreatures = "put two +1/+1 counters on each other creature you control";
    private const string OptionalSource = "you may put two +1/+1 counters on this creature";
    private const string Target = "put a +1/+1 counter on target creature";
    private const string Recipient = "Fixture Counter Recipient";

    internal override string Id => "controlled-creature-group-counters";

    internal override IReadOnlyList<string> Words => [Placement, OtherCreatures, OptionalSource, Target];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfCastEventGame && words == OtherCreatures ? "CR 400.7, 601.2i: the cast supplies no original permanent to exclude."
        : words != OptionalSource ? null : at.CannotChangeSource
            ?? (at is SelfCastEventGame ? "CR 110.1: the source of a cast trigger is still a spell." : null);

    // Whichever permanent the event names, the fixed placement does not read it.
    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) => null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words != Target) return;
        var fixture = CardDefinition.Creature(Recipient, "", 2, 4).Build();
        var recipient = game.Place(you, DefinitionBuild.Build(fixture, you));
        var opponent = TriggerEventGame.Creature(game, Opponents(game, you)[0]);
        game.Script(you).OtherTargets = request =>
        {
            if (request.Effect is not EffectDef.PutCounters)
                return request.LegalCandidates.Take(request.MinTargets).ToArray();
            Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
            Assert.Contains(recipient, request.LegalCandidates);
            Assert.Contains(opponent, request.LegalCandidates);
            return [recipient];
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (words == OptionalSource)
            return firings => Assert.Equal(2 * firings, Count(source));

        var yours = words == Target
            ? you.Zones.Battlefield.CardsView.OfType<Permanent>().Single(permanent => permanent.Name == Recipient)
            : TriggerEventGame.Creature(game, you);
        var opponents = Opponents(game, you).Select(player => TriggerEventGame.Creature(game, player)).ToArray();
        return firings =>
        {
            Assert.Equal(Number(words) * firings, Count(yours));
            Assert.All(opponents, creature => Assert.Equal(0, Count(creature)));
            if (words is OtherCreatures or Target) Assert.Equal(0, Count(source));
        };
    }

    private static int Count(Permanent creature) => creature.Counters.Count(CounterType.PlusOnePlusOne);
}
