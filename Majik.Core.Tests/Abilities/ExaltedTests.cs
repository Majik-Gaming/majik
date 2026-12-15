using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Abilities;

public sealed class ExaltedTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(10, false)]
    [InlineData(100, false)]
    [InlineData(1, true)]
    [InlineData(10, true)]
    [InlineData(100, true)]
    public async Task DefinitionAndGrantedKeyword_TriggerOncePerSourceForALoneAttacker(int sources, bool twoAttackers)
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), bob: new(Life: 200));
        var you = game.Alice;
        var defender = game.Bob;
        var attacker = (Creature)game.Place(you, "Memnite");
        var bearer = (Permanent)game.Place(you, "Ornithopter");
        game.Services.Effects.Register(AbilityEffects.Gains(bearer, GrantedAbility.Keyword("Exalted"), untilEndOfTurn: false));
        var definition = CardDefinition.Creature("Exalted bearer", "W", 0, 1).WithKeyword("Exalted");
        for (var i = 1; i < sources; i++)
            game.Place(you, DefinitionBuild.Build(definition, you));
        game.Script(you).QueueAttackers(new CombatPlan(twoAttackers
            ? [new(attacker, defender), new(bearer, defender)] : [new(attacker, defender)]));
        var resolved = game.Record<StackObjectResolvedEvent>();

        await game.RunTurnAsync(you);

        var exalted = resolved.Select(e => e.StackObject).OfType<TriggeredAbility>()
            .Where(t => t.KeywordName == "Exalted").ToArray();
        Assert.Equal(twoAttackers ? 0 : sources, exalted.Length);
        Assert.Equal(twoAttackers ? 199 : 199 - sources, defender.LifeTotal);
        Assert.Equal((1, 1), (attacker.Power, attacker.Toughness));
    }
}
