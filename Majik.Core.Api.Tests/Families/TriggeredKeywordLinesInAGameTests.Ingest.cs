using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TriggeredKeywordLinesInAGameTests
{
    [Theory]
    [InlineData(false, false, 2)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public async Task IngestRequiresCombatDamageToAPlayerAndFiresForEachStrike(bool prevent, bool attackWalker, int expected)
    {
        using var game = Table(4);
        var you = game.Alice;
        var foe = game.Bob;
        var definition = CardDefinition.Creature("Fixture ingest attacker", "{2}", 2, 2)
            .WithKeyword("Ingest").WithKeyword("Double strike");
        var bearer = game.Place(you, (Creature)DefinitionBuild.Build(definition, you));
        var walker = attackWalker ? game.Place(foe, new Planeswalker("Defending walker", "", 10)) : null;
        if (prevent) game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(4));
        var top = foe.Zones.Library.GetCards().Take(2).ToArray();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(you).QueueAttackers(new CombatPlan([new(bearer, (object?)walker ?? foe)]));

        await game.RunTurnAsync(you);

        Assert.Equal(expected, Count(firings, bearer, "Ingest"));
        Assert.Equal(top.Take(expected), foe.Zones.Exile.GetCards());
        Assert.All(foe.Zones.Exile.GetCards(), card => Assert.False(Assert.IsAssignableFrom<Card>(card).IsExiledFaceDown));
    }

    [Fact]
    public async Task IngestOnAnEmptyLibraryDoesNotMakeTheDamagedPlayerLose()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]));
        var you = game.Alice;
        var foe = game.Bob;
        var bearer = (Permanent)game.Place(you, "Culling Drone");
        Assert.Empty(foe.Zones.Library.GetCards());
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(you).QueueAttackers(new CombatPlan([new(bearer, foe)]));

        await game.RunTurnAsync(you);

        Assert.Equal(1, Count(firings, bearer, "Ingest"));
        Assert.Empty(foe.Zones.Exile.GetCards());
        Assert.False(foe.HasLost);
    }
}
