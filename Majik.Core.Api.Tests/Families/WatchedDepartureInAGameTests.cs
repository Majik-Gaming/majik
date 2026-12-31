using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Is put into a graveyard from the battlefield", "leaves the battlefield", "one or more ... die" and "enchanted
/// creature dies" (CR 603.2c, 603.6c, 603.10a, 700.4), each read from its printed words and played on a card of the
/// test's own.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class WatchedDepartureInAGameTests
{
    private const string Bear = "Grizzly Bears";

    private static TestGame Seats(int seats = 2)
    {
        var game = new TestGame(bob: new(), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        foreach (var player in game.Players)
            for (var i = 0; i < 20; i++) game.Place(player, "Forest", ZoneType.Library);
        return game;
    }

    private static Permanent Put(TestGame game, Player owner, string name = Bear) => (Permanent)game.Place(owner, name);

    private static TriggeredAbilityDef Frame(string line, string typeLine = "Creature")
    {
        var card = new CardEntity { Name = "Fixture Watcher", TypeLine = typeLine, OracleText = line };
        return Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, card, out _)
            ?? throw new InvalidOperationException($"Unread: {line}");
    }

    private static Permanent Watcher(TestGame game, Player owner, string line)
    {
        var equipment = line.Contains("equipped creature", StringComparison.Ordinal)
            || line.Contains("enchanted creature", StringComparison.Ordinal);
        var definition = equipment
            ? CardDefinition.Artifact("Fixture Watcher", "").WithSubtypes(CardSubtype.Equipment)
            : CardDefinition.Enchantment("Fixture Watcher", "");
        var frame = Frame(line, equipment ? "Artifact — Equipment" : "Enchantment");
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition.WithAbility(frame).Build(), owner));
    }

    private static void Move(TestGame game, ZoneType to, params Permanent[] cards)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. cards.Select(card => new ZoneMove(card, to))]);
    }

    private static int Waiting(TestGame game) => game.Services.Triggers.PendingCount;

    private static int Hand(Player player) => player.Zones.Hand.GetCards().Count();

    private static Permanent Token(TestGame game, Permanent original, Player by)
    {
        using var scope = game.Game.EnterScope();
        return TokenFactory.CreateCopies(original, by, 1, game.Services.Zones).Single();
    }

    private static void Steal(TestGame game, Permanent card, Player by) =>
        game.Services.Effects.Register(ControlEffects.Gain(card, by));

    [Theory]
    [InlineData("Whenever an enchantment is put into a graveyard from the battlefield, draw a card.")]
    [InlineData("Whenever another permanent leaves the battlefield, put a +1/+1 counter on ~.")]
    [InlineData("Whenever a token you control leaves the battlefield, put a +1/+1 counter on ~.")]
    [InlineData("Whenever a creature token leaves the battlefield, put a +1/+1 counter on ~.")]
    [InlineData("Whenever a land is put into a graveyard from the battlefield, ~ gets +1/+0 until end of turn.")]
    [InlineData("Whenever a Goblin you control is put into a graveyard from the battlefield, draw a card.")]
    [InlineData("Whenever one or more other creatures you control die, put a +1/+1 counter on ~.")]
    [InlineData("Whenever one or more creatures die, draw a card.")]
    [InlineData("Whenever one or more creatures you control leave the battlefield, you gain 1 life.")]
    [InlineData("Whenever one or more artifacts are put into a graveyard from the battlefield, draw a card.")]
    [InlineData("When enchanted creature dies, draw a card.")]
    [InlineData("Whenever equipped creature dies, draw two cards.")]
    [InlineData("Whenever enchanted creature leaves the battlefield, you gain 3 life.")]
    [InlineData("Whenever a creature is put into your graveyard from the battlefield, draw a card.")]
    [InlineData("Whenever a creature is put into an opponent's graveyard from the battlefield, draw a card.")]
    [InlineData("Whenever a creature you control leaves the battlefield without dying, draw a card.")]
    [InlineData("Whenever one or more attacking creatures you control die, draw a card.")]
    [InlineData("Whenever a modified creature you control leaves the battlefield, draw a card.")]
    public void TheLineIsReadAndPrintedBack(string line)
    {
        var card = new CardEntity { Name = "Fixture Watcher", TypeLine = "Creature", OracleText = line };
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, card, out _);
        frame.Should().NotBeNull(line);
        frame!.When.Should().BeOfType<TriggerDef.ObjectLeaves>();
    }

    // CR 603.2: a word the records do not carry refuses the whole line.
    [Theory]
    [InlineData("Whenever an artifact enters or is put into a graveyard from the battlefield, draw a card.")]
    [InlineData("Whenever a creature is put into a graveyard, draw a card.")]
    [InlineData("Whenever a creature you control enters or leaves the battlefield, draw a card.")]
    [InlineData("Whenever one or more creatures die during your turn, draw a card.")]
    [InlineData("Whenever one or more creatures your opponents control die, draw a card.")]
    [InlineData("When a creature you control dies, draw a card.")]
    [InlineData("When one or more enchanted creatures die, draw a card.")]
    [InlineData("When enchanted land dies, draw a card.")]
    [InlineData("When enchanted creature dies, return that card to its owner's hand.")]
    [InlineData("When enchanted creature dies, return ~ to its owner's hand.")]
    [InlineData("Whenever equipped creature dies, put a +1/+1 counter on it.")]
    [InlineData("Whenever enchanted creature or another creature you control dies, draw a card.")]
    public void ALineWithAWordTheTriggerDoesNotCarryIsRefusedWhole(string line)
    {
        var card = new CardEntity { Name = "Fixture Watcher", TypeLine = "Creature", OracleText = line };
        Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, card, out _).Should().BeNull(line);
    }

    // CR 614.6, 700.4: exiled instead, it left the battlefield and did not die.
    [Fact]
    public async Task AGraveyardReplacedByExileIsALeavingAndNoDeath()
    {
        using var game = Seats();
        Watcher(game, game.Alice, "Whenever a creature leaves the battlefield, you gain 1 life.");
        Watcher(game, game.Alice, "Whenever a creature is put into a graveyard from the battlefield, draw a card.");
        Watcher(game, game.Alice, "Whenever one or more creatures die, draw a card.");
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var hand = Hand(game.Alice);
        Move(game, ZoneType.Graveyard, Put(game, game.Alice));
        Waiting(game).Should().Be(1);
        await game.ResolveAsync();
        (game.Alice.LifeTotal, Hand(game.Alice)).Should().Be((21, hand));
    }

    [Fact]
    public async Task ARegeneratedCreatureNeitherLeavesNorDies()
    {
        using var game = Seats();
        Watcher(game, game.Alice, "Whenever a creature leaves the battlefield, you gain 1 life.");
        Watcher(game, game.Alice, "Whenever a creature dies, draw a card.");
        var creature = Put(game, game.Bob);
        creature.AddRegenerationShield();
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1BB");
        (await game.CastAsync(game.Alice, murder, creature)).Should().BeTrue();
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Battlefield, "CR 701.19a");
        creature.IsTapped.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(20);
        Hand(game.Alice).Should().Be(0);
    }

    // CR 111.7, 603.10a: a token leaves and is asked what it was, whatever zone it goes to.
    [Theory]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Library)]
    public async Task ATokenLeavingToAnyZoneIsSeen(ZoneType to)
    {
        using var game = Seats();
        var drover = Watcher(game, game.Alice, "Whenever a creature token leaves the battlefield, you gain 1 life.");
        var original = Put(game, game.Bob);
        Move(game, to, Token(game, original, game.Bob), original);
        Waiting(game).Should().Be(1, "the token and not the card");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(21);
    }

    // CR 109.5, 603.10a: the controller as it last existed, not the owner whose zone takes the card.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ControlIsAsItLastExisted(int seats)
    {
        using var game = Seats(seats);
        Watcher(game, game.Alice, "Whenever a creature you control leaves the battlefield, you gain 1 life.");
        var theirs = Put(game, game.Bob);
        var mine = Put(game, game.Alice);
        Steal(game, theirs, game.Alice);
        Steal(game, mine, game.Players[seats - 1]);
        Move(game, ZoneType.Hand, mine);
        Waiting(game).Should().Be(0);
        Move(game, ZoneType.Hand, theirs);
        Waiting(game).Should().Be(1);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(21);
    }

    [Fact]
    public async Task AStolenCreatureDiesUnderYourControlButGoesToItsOwnersGraveyard()
    {
        using var game = Seats(4);
        Watcher(game, game.Alice, "Whenever a creature you control dies, you gain 1 life.");
        Watcher(game, game.Alice, "Whenever a creature is put into your graveyard from the battlefield, you gain 2 life.");
        Watcher(game, game.Alice, "Whenever a creature is put into an opponent's graveyard from the battlefield, you gain 4 life.");
        var stolen = Put(game, game.Bob);
        Steal(game, stolen, game.Alice);
        Move(game, ZoneType.Graveyard, stolen);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(25);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(stolen);
    }

    // CR 603.10a: characteristics as last existed. An animated land dies as a creature; a land that was never one does not.
    [Fact]
    public void TypesAreThoseItLastHad()
    {
        using var game = Seats();
        Watcher(game, game.Alice, "Whenever one or more creatures die, draw a card.");
        Watcher(game, game.Alice, "Whenever a land is put into a graveyard from the battlefield, you gain 1 life.");
        Move(game, ZoneType.Graveyard, Put(game, game.Bob, "Sol Ring"));
        Waiting(game).Should().Be(0);
        Move(game, ZoneType.Graveyard, Put(game, game.Bob, "Dryad Arbor"));
        Waiting(game).Should().Be(2);
    }

    // CR 603.2c, 603.6c: several leaving at once are one event to "one or more" and one each to "a".
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeveralLeavingAtOnceTriggerOnceForOneOrMoreAndOnceEachOtherwise(int seats)
    {
        using var game = Seats(seats);
        Watcher(game, game.Alice, "Whenever one or more creatures die, you gain 1 life.");
        Watcher(game, game.Alice, "Whenever a creature dies, you gain 10 life.");
        Move(game, ZoneType.Graveyard, [.. Enumerable.Range(0, 10).Select(i => Put(game, game.Players[i % seats]))]);
        Waiting(game).Should().Be(11);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(121);
        Move(game, ZoneType.Graveyard, Put(game, game.Bob));
        Waiting(game).Should().Be(2);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(132);
    }

    // CR 603.2c: two events are two occurrences, also when no player has had priority between them.
    [Fact]
    public async Task TwoEventsBeforeAnyPriorityAreTwoTriggers()
    {
        using var game = Seats();
        var watcher = Put(game, game.Alice, "Vengeful Townsfolk");
        var (first, second) = (Put(game, game.Alice), Put(game, game.Alice));
        Move(game, ZoneType.Graveyard, first);
        Move(game, ZoneType.Graveyard, second);
        Waiting(game).Should().Be(2);
        await game.ResolveAsync();
        watcher.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    // CR 603.10a, 613.1d: a permanent that was an enchantment only by an effect left as one.
    [Fact]
    public void ATypeGivenByAnEffectIsOneItLastHad()
    {
        using var game = Seats();
        Put(game, game.Alice, "Femeref Enchantress");
        var (plain, enchanted) = (Put(game, game.Bob), Put(game, game.Bob));
        game.Services.Effects.Register(TypeEffects.AddType(enchanted, CardType.Enchantment));
        Move(game, ZoneType.Graveyard, plain);
        Waiting(game).Should().Be(0);
        Move(game, ZoneType.Graveyard, enchanted);
        Waiting(game).Should().Be(1);
    }

    // CR 704.5m, 109.5: the host dies, its Aura follows, and that departure is the Aura controller's.
    [Fact]
    public async Task AnAuraThatFollowsItsHostIsItsControllersEnchantment()
    {
        using var game = Seats();
        var (mine, theirs) = (Put(game, game.Alice, "Starfield Mystic"), Put(game, game.Bob, "Starfield Mystic"));
        var host = Put(game, game.Bob);
        var aura = Put(game, game.Alice, "Pacifism");
        aura.AttachTo(host);
        Move(game, ZoneType.Graveyard, host);
        Waiting(game).Should().Be(0);
        await game.ResolveAsync();
        aura.Zone.Should().Be(ZoneType.Graveyard);
        (mine.Counters.Count(CounterType.PlusOnePlusOne), theirs.Counters.Count(CounterType.PlusOnePlusOne)).Should().Be((1, 0));
    }

    [Fact]
    public async Task OneOrMoreOtherSeesTheOthersWhenItLeavesWithThem()
    {
        using var game = Seats();
        var line = "Whenever one or more other creatures you control leave the battlefield, you gain 1 life.";
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Watcher", "", 2, 2).WithAbility(Frame(line)).Build(), game.Alice));
        Move(game, ZoneType.Exile, source);
        Waiting(game).Should().Be(0, "it alone is no other creature");
        Move(game, ZoneType.Exile, Put(game, game.Alice), Put(game, game.Alice));
        Waiting(game).Should().Be(0, "it is gone");
        var back = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Watcher", "", 2, 2).WithAbility(Frame(line)).Build(), game.Alice));
        Move(game, ZoneType.Hand, back, Put(game, game.Alice), Put(game, game.Alice), Put(game, game.Bob));
        Waiting(game).Should().Be(1);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(21);
    }

    // CR 603.10a, 303.4, 301.5: the host and what is attached to it leave together and the ability sees both as they were.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHostAndItsAttachmentLeavingTogetherTriggerOnce(bool together)
    {
        using var game = Seats();
        var clamp = Watcher(game, game.Alice, "Whenever equipped creature dies, draw two cards.");
        var host = Put(game, game.Bob);
        var other = Put(game, game.Bob);
        clamp.AttachTo(host);
        Move(game, ZoneType.Graveyard, other);
        Waiting(game).Should().Be(0);
        var hand = Hand(game.Alice);
        Move(game, ZoneType.Graveyard, together ? [host, clamp] : [host]);
        Waiting(game).Should().Be(1);
        await game.ResolveAsync();
        Hand(game.Alice).Should().Be(hand + 2);
    }

    [Fact]
    public void AnAttachmentThatMovedOrIsAloneSeesNothing()
    {
        using var game = Seats();
        var clamp = Watcher(game, game.Alice, "Whenever equipped creature dies, draw two cards.");
        var first = Put(game, game.Alice);
        var second = Put(game, game.Alice);
        clamp.AttachTo(first);
        clamp.AttachTo(second);
        Move(game, ZoneType.Graveyard, first);
        Waiting(game).Should().Be(0);
        Move(game, ZoneType.Graveyard, clamp);
        Move(game, ZoneType.Graveyard, second);
        Waiting(game).Should().Be(0);
    }

    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    public void AHostThatLeavesWithoutDyingIsALeavingOnly(ZoneType to)
    {
        using var game = Seats();
        var dies = Watcher(game, game.Alice, "Whenever equipped creature dies, draw a card.");
        var leaves = Watcher(game, game.Alice, "Whenever enchanted creature leaves the battlefield, draw a card.");
        var host = Put(game, game.Alice);
        dies.AttachTo(host);
        leaves.AttachTo(host);
        Move(game, to, host);
        Waiting(game).Should().Be(1);
    }

    // CR 603.10a, 903.9a: a commander that dies and then moves to the command zone died.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeathAndALeavingAreSeenBeforeTheCardGoesOn(bool dies)
    {
        using var game = Seats();
        Watcher(game, game.Alice, "Whenever a creature is put into a graveyard from the battlefield, you gain 1 life.");
        Watcher(game, game.Alice, "Whenever a creature leaves the battlefield, you gain 1 life.");
        var creature = Put(game, game.Bob);
        Move(game, dies ? ZoneType.Graveyard : ZoneType.Exile, creature);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(creature, creature.Zone, ZoneType.Command);
        Waiting(game).Should().Be(dies ? 2 : 1);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(dies ? 22 : 21);
    }

    // CR 603.6c, 800.4a: what a leaving player owns leaves the game, which is leaving the battlefield and no death.
    [Fact]
    public async Task APlayerWhoLeavesTakesTheirCreaturesOffTheBattlefieldWithNoDeath()
    {
        using var game = Seats(3);
        Watcher(game, game.Alice, "Whenever a creature leaves the battlefield, you gain 1 life.");
        Watcher(game, game.Alice, "Whenever a creature dies, you gain 10 life.");
        Put(game, game.Bob);
        game.Game.Leave(game.Bob, LeaveReason.Conceded);
        Waiting(game).Should().Be(1);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(21);
    }

    // CR 603.3a, 603.10a: a firing that waits or is on the stack is in a fork, and in a fork of the fork.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheGameCarriesTheFirings(bool stacked)
    {
        using var game = Seats(3);
        Watcher(game, game.Alice, "Whenever one or more creatures you control leave the battlefield, you gain 1 life.");
        var clamp = Watcher(game, game.Carol, "Whenever equipped creature dies, you gain 3 life.");
        var host = Put(game, game.Alice);
        clamp.AttachTo(host);
        Move(game, ZoneType.Graveyard, host, Put(game, game.Alice));
        if (stacked)
            using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Stack.Stack stack, TurnState? turn) =>
            SandboxGame.From(players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: stack, liveTurnState: turn, cardRepo: EmbeddedCardRepository.Shared);

        var fork = Fork(game.Players, game.Services.Stack, game.Services.TurnState);
        var again = Fork(fork.State.Players, fork.Game.Services.Stack, fork.State.TurnState);
        foreach (var copy in new[] { fork, again })
        {
            copy.State.StackCopyIssues.Should().BeEmpty();
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            copy.State.Players.Select(p => p.LifeTotal).Should().Equal(21, 20, 23);
        }

        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 20);
        await game.ResolveAsync();
        game.Players.Select(p => p.LifeTotal).Should().Equal(21, 20, 23);
    }
}
