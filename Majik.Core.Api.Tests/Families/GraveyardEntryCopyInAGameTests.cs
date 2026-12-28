using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GraveyardEntryCopyInAGameTests
{
    private const string Ezri = "Ezri Dax, Newly Joined";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FlashCopyReadsCurrentArrivalsOnAnOpponentsTurn(int seats)
    {
        using var game = NewGame(seats);
        var foe = game.Players[^1];
        var eligible = ScenarioKit.Steal(game, game.Alice, foe, "Hill Giant");
        var twice = game.Place(game.Alice, "Grizzly Bears");
        await Move(game, twice, ZoneType.Graveyard);
        await Move(game, twice, ZoneType.Battlefield);
        var stale = game.Place(game.Alice, "Llanowar Elves");
        await Move(game, stale, ZoneType.Graveyard);
        await Move(game, stale, ZoneType.Hand);
        await Move(game, stale, ZoneType.Graveyard);
        var otherOwners = ScenarioKit.Steal(game, foe, game.Alice, "Goblin Piker");
        await Move(game, otherOwners, ZoneType.Graveyard);
        var land = game.Place(game.Alice, "Plains");
        await Move(game, land, ZoneType.Graveyard);

        game.SetTurn(foe);
        await ScenarioKit.Cast(game, foe, "Murder", "1BB", eligible);
        await game.ResolveAsync();
        await Move(game, twice, ZoneType.Graveyard);
        var alreadyGone = game.Place(game.Alice, "Giant Spider");
        await Move(game, alreadyGone, ZoneType.Graveyard);
        var picked = false;
        game.Script(game.Alice).QueueFromPile(choices =>
        {
            Assert.Equal(2, choices.Count);
            Assert.Contains(eligible, choices);
            Assert.Contains(twice, choices);
            picked = true;
            return eligible;
        });
        var targets = game.Record<TargetsChosenEvent>();
        var ezri = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, Ezri, "1W"));
        Assert.False(picked);
        await Move(game, alreadyGone, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.True(picked);
        Assert.Empty(targets);
        var actual = game.Services.Effects.Compute(ezri);
        Assert.Equal(Ezri, actual.Name);
        Assert.Equal((3, 3), (ezri.GetEffectivePower(), ezri.GetEffectiveToughness()));
        Assert.Contains(CardSupertype.Legendary, actual.Supertypes);
        Assert.Contains(CardSubtype.Trill, actual.Subtypes);
        Assert.Contains(CardSubtype.Giant, actual.Subtypes);
        Assert.False(ezri.HasEffectiveKeyword("Flash"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopiedEntryUsesChoicesCountersAndTriggerWithXZero(int seats)
    {
        using var game = NewGame(seats);
        var printed = CardDefinition.Creature("Entry fixture", "{X}{G}", 3, 3)
            .WithAbility(new AsEntersChoiceDef(Seq.Of(CardType.Artifact, CardType.Creature), "Choose a card type."))
            .WithAbility(TriggerProductGame.Frame("When this creature enters", "you gain 2 life"))
            .Build();
        var choice = game.Place(game.Alice, DefinitionBuild.Build(printed, game.Alice));
        var walker = game.Place(game.Alice, "Hangarback Walker");
        var triskelion = game.Place(game.Alice, "Triskelion");
        await Move(game, choice, ZoneType.Graveyard);
        await Move(game, walker, ZoneType.Graveyard);
        await Move(game, triskelion, ZoneType.Graveyard);
        var life = game.Alice.LifeTotal;
        game.Script(game.Alice).QueueFromPile(_ => choice);
        game.Script(game.Alice).QueueChoice(_ => [CardType.Artifact]);
        var ezri = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, Ezri, "1W"));
        await game.ResolveAsync();
        Assert.Equal(CardType.Artifact, ezri.ChoicesMade?.CardType);
        Assert.Equal(life + 2, game.Alice.LifeTotal);

        await Move(game, ezri, ZoneType.Exile);
        game.Place(game.Alice, "Glorious Anthem");
        game.Script(game.Alice).QueueFromPile(_ => walker);
        var zero = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, Ezri, "1W"));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, zero.Zone);
        Assert.Equal(0, zero.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, zero.GetEffectiveManaValue());

        await Move(game, zero, ZoneType.Exile);
        game.Script(game.Alice).QueueFromPile(_ => triskelion);
        var withCounters = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, Ezri, "1W"));
        await game.ResolveAsync();
        Assert.Equal(3, withCounters.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NameAndTypesAreCopiableAndTheLegendRuleUsesThem(int seats)
    {
        using var game = NewGame(seats);
        var dead = game.Place(game.Alice, "Hill Giant");
        await Move(game, dead, ZoneType.Graveyard);
        game.Script(game.Alice).QueueFromPile(_ => dead);
        var ezri = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, Ezri, "1W"));
        await game.ResolveAsync();

        var foe = game.Players[^1];
        game.SetTurn(foe);
        game.Script(foe).QueueFromPile(_ => ezri);
        var clone = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, foe, "Clone", "3U"));
        await game.ResolveAsync();
        var values = game.Services.Effects.Compute(clone);
        Assert.Equal(Ezri, values.Name);
        Assert.Contains(CardSupertype.Legendary, values.Supertypes);
        Assert.Contains(CardSubtype.Trill, values.Subtypes);

        game.Script(game.Alice).QueueFromPile(_ => dead);
        game.Script(game.Alice).QueueChoice(_ => [ezri]);
        var second = await ScenarioKit.Cast(game, game.Alice, Ezri, "1W");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, ezri.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(ZoneType.Battlefield, clone.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DecliningLeavesThePrintedBody(int seats)
    {
        using var game = NewGame(seats);
        var dead = game.Place(game.Alice, "Hill Giant");
        await Move(game, dead, ZoneType.Graveyard);
        game.Script(game.Alice).QueueFromPile(_ => null);
        var ezri = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, Ezri, "1W"));
        await game.ResolveAsync();
        Assert.Equal((2, 2), (ezri.GetEffectivePower(), ezri.GetEffectiveToughness()));
        Assert.Contains(CardSubtype.Advisor, game.Services.Effects.Compute(ezri).Subtypes);
        Assert.True(ezri.HasEffectiveKeyword("Flash"));
    }

    private static TestGame NewGame(int seats)
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private static ValueTask Move(TestGame game, ICard card, ZoneType to) =>
        game.Services.Zones.MoveCardToAsync(card, to, ResolutionContext.For(card.Owner!, null, game.Context(), chosenTargets: null));
}
