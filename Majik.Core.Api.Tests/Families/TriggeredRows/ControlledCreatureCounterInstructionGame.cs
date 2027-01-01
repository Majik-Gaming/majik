using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ControlledCreatureCounterInstructionGame : TriggerInstructionGame
{
    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) =>
        at is SelfCastEventGame ? base.ExcludedByEvent(at, head, words) : null;

    private const string OtherThanThatCreature = " other than that creature";

    internal override string Id => "controlled-creature-counter";

    internal override IReadOnlyList<string> Words => [GoadedDeclarationInAGameTests.Words,
        "put a +1/+1 counter on target creature or enchantment you control"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var target = TriggerEventGame.Creature(game, you);
        var other = TriggerEventGame.Creature(game, Opponents(game, you)[0]);
        var enchantment = game.Place(you, (Card)DefinitionBuild.Build(
            CardDefinition.Enchantment("Fixture Enchantment", "").Build(), you));
        var allowsEnchantment = words.Contains("or enchantment", StringComparison.Ordinal);
        var notTheNamed = words.EndsWith(OtherThanThatCreature, StringComparison.Ordinal);
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
            Assert.Contains(target, request.LegalCandidates);
            Assert.DoesNotContain(other, request.LegalCandidates);
            if (notTheNamed)
                Assert.DoesNotContain(request.LegalCandidates,
                    candidate => candidate is Permanent { Name: SelfBecomesTargetEventGame.Witness });
            Assert.Equal(allowsEnchantment, request.LegalCandidates.Contains(enchantment));
            return [allowsEnchantment ? enchantment : target];
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var counters = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView)
            .OfType<Permanent>().ToDictionary(creature => creature, Count);
        return firings =>
        {
            var changed = Assert.Single(counters, before => Count(before.Key) != before.Value);
            Assert.Same(you, changed.Key.Controller);
            if (words.EndsWith(OtherThanThatCreature, StringComparison.Ordinal))
                Assert.NotEqual(SelfBecomesTargetEventGame.Witness, changed.Key.Name);
            var count = words.StartsWith("put two ", StringComparison.Ordinal) ? 2 : 1;
            Assert.Equal(changed.Value + count * firings * TokenAndCounterMultiplier(you), Count(changed.Key));
        };
    }

    private static int Count(Permanent creature) => creature.Counters.Count(CounterType.PlusOnePlusOne);
}
