using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PutIntoLibraryInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GriptidePutsAStolenCreatureAheadOfItsOwnersNextDraw(int seats)
    {
        const string name = "Griptide";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithCard(name);
        var owner = game.Players.Last();
        var creature = (Permanent)game.Place(owner, "Grizzly Bears");
        var next = game.Place(owner, "Forest", ZoneType.Library);
        creature.ChangeController(owner == game.Bob ? game.Alice : game.Bob);
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, name, "3U", creature);
        await game.ResolveAsync();

        Assert.Equal(new ICard[] { creature, next }, owner.Zones.Library.GetCards().Take(2));
        Assert.DoesNotContain(creature, game.Alice.Zones.Library.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoPlacementsFollowResolutionOrder(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithCard("Griptide");
        var owner = game.Players.Last();
        var first = game.Place(owner, "Grizzly Bears");
        var second = game.Place(owner, "Hill Giant");
        var next = game.Place(owner, "Forest", ZoneType.Library);
        var watch = LibraryMoveObserver.Read(PutIntoLibrarySpellGame.Example)!.Watch(game, [first, second]);
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Griptide", "3U", first);
        await ScenarioKit.Cast(game, game.Alice, "Griptide", "3U", second);
        await game.ResolveAsync();

        watch(2);
        Assert.Equal(new ICard[] { first, second, next }, owner.Zones.Library.GetCards());
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task TheOwnerCanSendACommanderToTheCommandZone(int seats, bool sendToCommand)
    {
        using var game = CommanderGame(seats);
        var owner = game.Players.Last();
        var creature = game.Enter(owner, Assert.Single(game.CommandersOf(owner)));
        var next = game.Place(owner, "Forest", ZoneType.Library);
        game.Script(owner).QueueYesNo(sendToCommand);
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Griptide", "3U", creature);
        await game.ResolveAsync();

        Assert.Equal(sendToCommand ? ZoneType.Command : ZoneType.Library, creature.Zone);
        Assert.Same(sendToCommand ? next : creature, owner.Zones.Library.GetCards().First());
        Assert.Equal(CommandZoneReturn.QuestionInsteadOf(creature.Name, ZoneType.Library),
            Assert.Single(game.Script(owner).YesNoAsked));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheTokenLeavesAndNeverAppearsInTheLibrary(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithCard("Griptide");
        var owner = game.Players.Last();
        var token = game.Place(owner, new Creature("Library test token", "", 2, 2) { IsToken = true });
        var next = game.Place(owner, "Forest", ZoneType.Library);
        var moves = game.Record<CardMovedEvent>();
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Griptide", "3U", token);
        await game.ResolveAsync();

        Assert.Contains(moves, move => move.Card == token && move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Library);
        Assert.Equal(new ICard[] { next }, owner.Zones.Library.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task JunktrollerPutsAnotherPlayersGraveyardCardAtTheBottom(int seats)
    {
        const string name = "Junktroller";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithCard(name);
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        var owner = game.Players.Last();
        var card = game.Place(owner, "Opt", ZoneType.Graveyard);
        var next = game.Place(owner, "Island", ZoneType.Library);
        game.SetTurn(game.Alice);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), card));
        await game.ResolveAsync();

        Assert.Equal(new ICard[] { next, card }, owner.Zones.Library.GetCards());
        Assert.Empty(owner.Zones.Graveyard.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UndyingBeastReturnsTheCardItBecameInItsOwnersGraveyard(int seats)
    {
        const string name = "Undying Beast";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithCard(name);
        var owner = game.Players.Last();
        var beast = (Permanent)game.Place(owner, name);
        var next = game.Place(owner, "Swamp", ZoneType.Library);
        beast.ChangeController(game.Alice);
        game.Leave(beast, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(new ICard[] { beast, next }, owner.Zones.Library.GetCards().Take(2));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily("line.simple-activation", Scenario.Replacement, Partition = "put-into-library")]
    public async Task ACommanderInAGraveyardCanGoToCommandInstead(int seats)
    {
        const string name = "Junktroller";
        using var game = CommanderGame(seats);
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        var owner = game.Players.Last();
        var commander = game.Enter(owner, Assert.Single(game.CommandersOf(owner)));
        game.Script(owner).QueueYesNo(false);
        game.Leave(commander, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, commander.Zone);
        var next = game.Place(owner, "Forest", ZoneType.Library);
        game.Script(owner).QueueYesNo(true);
        game.SetTurn(game.Alice);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), commander));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Command, commander.Zone);
        Assert.Equal(new ICard[] { next }, owner.Zones.Library.GetCards());
        Assert.Equal([CommandZoneReturn.QuestionFrom(commander.Name, ZoneType.Graveyard),
            CommandZoneReturn.QuestionInsteadOf(commander.Name, ZoneType.Library)], game.Script(owner).YesNoAsked);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ADeathTriggerShufflesEvenWhenItsGraveyardObjectIsGone(int seats, bool remove)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithCard("Alabaster Dragon");
        var owner = game.Players.Last();
        var card = game.Place(owner, "Alabaster Dragon");
        game.Place(owner, "Plains", ZoneType.Library);
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.Leave(card, ZoneType.Graveyard);
        if (remove) Move(game, card, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Same(owner, Assert.Single(shuffles).Player);
        Assert.Equal(remove ? ZoneType.Exile : ZoneType.Library, card.Zone);
    }

    [Theory]
    [InlineData(2, 0, 0)]
    [InlineData(2, 0, 1)]
    [InlineData(4, 5, 1)]
    [InlineData(4, 5, 100)]
    public async Task BeneathZeroIsTheTopAndAShortLibraryUsesTheBottom(int seats, int depth, int librarySize)
    {
        const string name = "Unexpectedly Absent";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithCard(name);
        var owner = game.Players.Last();
        var permanent = game.Place(owner, "Grizzly Bears");
        var expected = new List<ICard>(librarySize + 1);
        for (var i = 0; i < librarySize; i++) expected.Add(game.Place(owner, "Forest", ZoneType.Library));
        var moves = game.Record<CardMovedEvent>();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueX(depth);
        await ScenarioKit.Cast(game, game.Alice, name, depth == 0 ? "WW" : $"{depth}WW", permanent);
        await game.ResolveAsync();

        expected.Insert(Math.Min(depth, librarySize), permanent);
        Assert.Equal(expected, owner.Zones.Library.GetCards());
        Assert.Same(permanent, Assert.Single(moves, move => move.ToZone == ZoneType.Library).Card);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 2)]
    [InlineData(4, 9)]
    public async Task QuarryColossusCountsThePlainsAsItsAbilityResolves(int seats, int plains)
    {
        const string name = "Quarry Colossus";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithCard(name);
        var owner = game.Players.Last();
        var creature = game.Place(owner, "Grizzly Bears");
        game.Place(owner, "Plains");
        var leaving = game.Place(game.Alice, "Plains");
        var expected = Enumerable.Range(0, 4).Select(_ => (ICard)game.Place(owner, "Forest", ZoneType.Library)).ToList();
        game.Script(game.Alice).QueueTargets([creature]);
        game.Enter(game.Alice, name);
        Move(game, leaving, ZoneType.Graveyard);
        for (var i = 0; i < plains; i++) game.Place(game.Alice, "Plains");
        await game.ResolveAsync();

        expected.Insert(Math.Min(plains, expected.Count), creature);
        Assert.Equal(expected, owner.Zones.Library.GetCards());
    }

    [Theory]
    [InlineData(2, 0, false)]
    [InlineData(4, 1, true)]
    public async Task TheControllerOfADeathTriggerChoosesAnEndOfTheOwnersLibrary(int seats, int end, bool stolen)
    {
        const string name = "Arashin Sovereign";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithCard(name);
        var owner = game.Players.Last();
        var creature = (Permanent)game.Place(owner, name);
        var next = game.Place(owner, "Forest", ZoneType.Library);
        var controller = stolen ? game.Alice : owner;
        creature.ChangeController(controller);
        game.Script(controller).QueueYesNo(true);
        game.Script(controller).QueueMode(end);
        game.Leave(creature, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(end == 0 ? new ICard[] { creature, next } : [next, creature], owner.Zones.Library.GetCards());
        Assert.Single(game.Script(controller).YesNoAsked);
    }

    [Theory]
    [InlineData(2, true, false)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    public async Task NoxiousRevivalPaysLifeAndOnlyMovesTheOriginalGraveyardObject(int seats, bool own, bool leaves)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var caster = game.Alice;
        var owner = own ? caster : game.Players.Last();
        var card = game.Place(owner, "Opt", ZoneType.Graveyard);
        var next = game.Place(owner, "Island", ZoneType.Library);
        var revival = game.Place(caster, "Noxious Revival", ZoneType.Hand);
        game.SetTurn(caster);
        Assert.Equal("{G/P}", revival.ManaCost);
        Assert.Equal(1, CurrentCharacteristics.ManaValue(revival));
        Assert.True(await game.CastAsync(caster, revival, card));
        if (leaves)
        {
            Move(game, card, ZoneType.Exile);
            Move(game, card, ZoneType.Graveyard);
        }
        await game.ResolveAsync();

        Assert.Equal(18, caster.LifeTotal);
        Assert.Equal(leaves ? ZoneType.Graveyard : ZoneType.Library, card.Zone);
        Assert.Equal(leaves ? new ICard[] { next } : new ICard[] { card, next }, owner.Zones.Library.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnOwnerPrivatelyOrdersTwoPermanentsSentToTheSameDepth(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var owner = game.Players.Last();
        var first = game.Place(owner, "Grizzly Bears");
        var second = game.Place(owner, "Hill Giant");
        var top = game.Place(owner, "Forest", ZoneType.Library);
        var next = game.Place(owner, "Island", ZoneType.Library);
        var rest = game.Place(owner, "Mountain", ZoneType.Library);
        var spec = new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 2, 2, TargetRules.None)
            { Description = "two target creatures" };
        var destination = new LibraryPlace(LibraryPosition.Ordinal, new QuantityDef.Fixed(3));
        var fixture = CardDefinition.Instant("Library order fixture", "{U}").Spell(targets => targets.Target(spec),
            new EffectDef.PutIntoLibrary(new Affected.Target(0, Distributive: true), destination)).Build();
        var spell = game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice), ZoneType.Hand);
        var asks = 0;
        game.Script(owner).QueueChoice(cards =>
        {
            asks++;
            Assert.Equal(new object[] { first, second }, cards);
            return [first, second];
        });
        game.AddMana(game.Alice, "U");
        game.Script(game.Alice).QueueTargets([first, second]);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(1, asks);
        Assert.Equal(new ICard[] { top, next, first, second, rest }, owner.Zones.Library.GetCards());
    }

    [Fact]
    public async Task OwnersPrivatelyOrderTheirOwnArrivalsInApnapOrder()
    {
        using var seats = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var alice = game.Alice;
        var bob = game.Bob;
        Card[] alices = [game.Place(alice, "Grizzly Bears"), game.Place(alice, "Hill Giant")];
        Card[] bobs = [game.Place(bob, "Grizzly Bears"), game.Place(bob, "Hill Giant")];
        var spec = new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 4, 4, TargetRules.None)
            { Description = "four target creatures" };
        var fixture = CardDefinition.Instant("Two libraries fixture", "{U}").Spell(targets => targets.Target(spec),
            new EffectDef.PutIntoLibrary(new Affected.Target(0, Distributive: true), LibraryPlace.Top)).Build();
        var spell = game.Place(alice, DefinitionBuild.Build(fixture, alice), ZoneType.Hand);
        var asked = new List<Player>();
        game.Script(alice).QueueChoice(cards => Order(alice, alices, cards));
        game.Script(bob).QueueChoice(cards => Order(bob, bobs, cards));
        game.SetTurn(alice);
        game.AddMana(alice, "U");
        game.Script(alice).QueueTargets([.. bobs, .. alices]);
        Assert.True(await game.CastAsync(alice, spell));
        await game.ResolveAsync();

        Assert.Equal(new[] { alice, bob }, asked);
        Assert.Equal(alices.Reverse(), alice.Zones.Library.GetCards());
        Assert.Equal(bobs.Reverse(), bob.Zones.Library.GetCards());

        IReadOnlyList<object> Order(Player owner, Card[] expected, IReadOnlyList<object> cards)
        {
            asked.Add(owner);
            Assert.Equal(expected, cards);
            return [expected[1], expected[0]];
        }
    }

    [Fact]
    public async Task RootrunnerPutsTheLandOnTopAndReturnsASpiritThroughSoulshift()
    {
        const string name = "Rootrunner";
        using var game = WithCard(name);
        var source = (Permanent)game.Place(game.Alice, name);
        var land = game.Place(game.Bob, "Forest");
        var next = game.Place(game.Bob, "Island", ZoneType.Library);
        var spirit = SoulshiftLinesInAGameTests.Spirit(game, game.Alice, "A Spirit with mana value three", 3);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "GG");
        game.Script(game.Alice).QueueTargets([land]);
        game.Script(game.Alice).QueueTargets([spirit]);
        game.Script(game.Alice).QueueYesNo(true);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Hand, spirit.Zone);
        Assert.Equal(new ICard[] { land, next }, game.Bob.Zones.Library.GetCards());
    }

    private static void Move(TestGame game, Card card, ZoneType destination)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, card.Zone, destination, card.Owner!);
    }

    private static TestGame CommanderGame(int seats)
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        return new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander);
    }

    private static TestGame WithCard(string name)
    {
        var generated = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        return new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = generated.Card!.Definition });
    }
}
