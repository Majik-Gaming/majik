using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RingTemptationGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntryTemptsItsControllerAndRequiresChoosingTheirCreature(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var other = game.Place(you, "Grizzly Bears");
        var chosen = game.Place(you, "Slippery Bogle");
        var opponent = game.Place(game.Bob, "Grizzly Bears");
        var builder = CardDefinition.Creature("Fixture Enraged Huorn", "", 4, 5);
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(
            "When this creature enters, the Ring tempts you.", EmbeddedCardRepository.Shared.GetByName("Enraged Huorn"), out _);
        if (frame is not null) builder.WithAbility(frame);
        var entrant = (Permanent)DefinitionBuild.Build(builder.Build(), you);
        game.Script(you).QueueFromBattlefield(options =>
        {
            Assert.Equal(3, options.Count);
            Assert.Contains(entrant, options);
            Assert.Contains(other, options);
            Assert.Contains(chosen, options);
            Assert.DoesNotContain(opponent, options);
            Assert.Equal(1, you.Ring?.TemptCount);
            return chosen;
        });

        // CR 701.54a–d and the set ruling: the emblem advances before the mandatory,
        // non-targeted choice. Hexproof does not exclude the chosen creature.
        await game.EnterAsync(you, entrant);
        await game.ResolveAsync();

        Assert.Equal(1, you.Ring?.TemptCount);
        Assert.Same(chosen, you.Ring?.RingBearer);
        Assert.Null(game.Bob.Ring);
    }
}
