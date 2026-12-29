using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.TestSupport;
using Xunit;
using Majik.Core.Players.Agents;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays rampage during combat.")]
public sealed class RampageCombatInAGameTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task EachInstanceUsesTheNumberOfBlockersBeyondTheFirst(int blockerCount)
    {
using var game = new TestGame(alice: new(Deck: ["Wastes"]), bob: new(Deck: ["Wastes"]));
        var attacker = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Rampage bearer", "{0}", 0, 30)
                .WithKeyword("Rampage", 2).WithKeyword("Rampage", 3), game.Alice));
var blockers = Enumerable.Range(0, blockerCount)
            .Select(_ => (Permanent)game.Place(game.Bob, "Ornithopter")).ToArray();
        var bonuses = new List<int>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Rampage" })
                bonuses.Add(attacker.GetEffectivePower());
        });
attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([.. blockers.Select(b => new BlockerDeclaration(b, attacker))]));

        await game.RunTurnAsync(game.Alice);

        if (blockerCount == 0)
            bonuses.Should().BeEmpty();
        else
        {
            bonuses.Should().HaveCount(2);
            bonuses[^1].Should().Be(5 * (blockerCount - 1));
        }
attacker.GetEffectivePower().Should().Be(0);
        attacker.GetEffectiveToughness().Should().Be(30);
    }
}
