using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EntrantComparisonInAGameTests
{
    // CR 608.2h, 603.10a: the 3/3 card in the graveyard says nothing about the 1/1 that left.
    [Theory]
    [InlineData(-2, 0)]
    [InlineData(0, 1)]
    public async Task AnEntrantThatDiedCountsWithThePowerItDiedWith(int change, int expected)
    {
        using var game = new TestGame();
        var source = PutEvolveCreature(game);
        var entrant = (Permanent)game.Enter(game.Alice, "Hill Giant");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        if (change != 0) game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(entrant, change, change));
        game.Leave(entrant, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(expected, Counters(source));
    }

    // CR 608.2h: the second instruction asks the source as it died, a 2/2 or a pumped 5/5.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 0)]
    public async Task ARookieThatDiedInvestigatesOnlyIfItDiedSmaller(int change, int clues)
    {
        using var game = new TestGame();
        var rookie = (Permanent)game.Place(game.Alice, "Sharp-Eyed Rookie");
        game.Enter(game.Alice, "Hill Giant");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        if (change != 0) game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(rookie, change, change));
        game.Leave(rookie, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(clues, game.Alice.Zones.Battlefield.CardsView.Count(card => CurrentCharacteristics.HasSubtype(card, CardSubtype.Clue)));
    }

    // CR 603.4, 613.4c: a 3/3 with the anthem, a 2/2 without it.
    [Fact]
    public async Task AnAnthemThatLeavesInResponseStopsTheGrowth()
    {
        using var game = new TestGame(new(), new(), new(), dave: new());
        var anthem = game.Place(game.Alice, "Honor of the Pure");
        var source = PutEvolveCreature(game);
        game.Enter(game.Alice, "Silvercoat Lion");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        game.Leave(anthem, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(0, Counters(source));
    }

    // CR 708.2, 708.8: it enters as a 2/2 and is the same object as the 5/5 it is turned up into.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task AFaceDownEntrantIsComparedAsItIsWhenTheAbilityResolves(bool turnedUp, int expected)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Shivan Dragon", "Forest", "Forest"]));
        var definition = CardDefinition.Creature("Fixture Source", "", 1, 1).WithKeyword("Evolve").Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        var memnite = game.Place(game.Alice, "Memnite");
        var shift = game.Place(game.Alice, "Reality Shift", ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        Assert.True(await game.CastAsync(game.Alice, shift, memnite));
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 2, 2));
        if (turnedUp)
            Assert.NotNull(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(p => p.IsFaceDown).TryTurnFaceUp());
        await game.ResolveAsync();
        Assert.Equal(expected, Counters(source));
    }

    // CR 702.100d, 613.1f. A creature that prints evolve and is given it has two abilities, and each makes it evolve;
    // what triggered resolves without the one that gave it (CR 113.7a).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGivenEvolveIsASecondAbilityAndOutlivesItsGiver(bool giverLeaves)
    {
        using var game = new TestGame(new(), new(), new(), dave: new());
        var prime = game.Place(game.Alice, "Tyranid Prime");
        var krasis = (Permanent)game.Place(game.Alice, "Renegade Krasis");
        var evolved = game.Record<CreatureEvolvedEvent>();
        game.Enter(game.Alice, "Colossal Dreadmaw");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Equal(3, game.Services.Stack.Count);
        if (giverLeaves) game.Leave(prime, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(2, Counters(krasis));
        Assert.Equal(2, evolved.Count(e => e.Creature == krasis));
    }

    // CR 603.6a: what enters together sees each other, with the abilities the board gives them then. Both are greater
    // than the 2/2: the giver by its toughness of 4, also after the first counter.
    [Fact]
    public async Task ACreatureIsGivenEvolveInTimeForWhatEntersWithItsGiver()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var prime = (Permanent)game.Place(game.Alice, "Tyranid Prime", ZoneType.Hand);
        var dreadmaw = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw", ZoneType.Hand);
        game.Services.Zones.MoveCardsTo([new ZoneMove(prime, ZoneType.Battlefield, game.Alice),
            new ZoneMove(dreadmaw, ZoneType.Battlefield, game.Alice)]);
        await game.ResolveAsync();
        Assert.Equal((2, 1, 0), (Counters(bears), Counters(prime), Counters(dreadmaw)));
    }

    // CR 603.2d, 707.2: the copy has the ability, and an additional firing asks for itself.
    [Fact]
    public async Task ATokenCopyGrowsAndAnAdditionalFiringIsAskedByItself()
    {
        using var game = new TestGame();
        var raptor = (Permanent)game.Place(game.Alice, "Cloudfin Raptor");
        var copy = TokenFactory.CreateCopies(raptor, game.Alice, 1, game.Services.Zones).Single();
        game.Place(game.Alice, "Panharmonicon");
        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal((2, 2), (Counters(raptor), Counters(copy)));
        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal((2, 2), (Counters(raptor), Counters(copy)));
    }

    // CR 603.10a, 111.7: a token that is gone, and one that died under another player's control.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task PeltCollectorReadsATokenThatDiedAsItWas(bool taken, int expected)
    {
        using var game = new TestGame();
        var pelt = (Permanent)game.Place(game.Alice, "Pelt Collector");
        var elves = game.Place(game.Alice, "Llanowar Elves");
        var token = TokenFactory.CreateCopies((Permanent)elves, game.Alice, 1, game.Services.Zones).Single();
        await game.ResolveAsync();
        Assert.Equal(0, Counters(pelt));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(token, 1, 1));
        if (taken) using (game.Game.EnterScope()) token.ChangeController(game.Bob);
        game.Leave(token, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(expected, Counters(pelt));
    }
}
