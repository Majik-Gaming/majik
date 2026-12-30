using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[OwnCardRows("who draws after a change of controller, copies and replaced draws while draw triggers are pending")]
public sealed class DrawTriggersInAGameTests
{
    private const string Mastermind = "Faerie Mastermind";
    private const string Sheoldred = "Sheoldred, the Apocalypse";
    private const string Mystic = "Mischievous Mystic";

    private static TestGame ThreeSeats(bool playersGame = false) => new(
        alice: new(Deck: Enumerable.Repeat("Island", 12).ToArray()),
        bob: new(Deck: Enumerable.Repeat("Island", 12).ToArray()),
        carol: new(Deck: Enumerable.Repeat("Island", 12).ToArray()), playersGame: playersGame);

    [Fact]
    [Validates(Mastermind, 1)]
    [Validates(Mastermind, 2)]
    [Validates(Mastermind, 3)]
    public async Task MastermindCanEnterAfterTheFirstDrawAndStillSeeTheSecond()
    {
        using var game = ThreeSeats(playersGame: true);
        var card = game.Place(game.Alice, Mastermind, ZoneType.Hand);
        game.SetTurn(game.Bob);
        await DrawAsync(game, game.Bob, 1);

        game.AddMana(game.Alice, "1U");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue("flash lets Alice cast on Bob's turn");
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
        var creature = card.Should().BeOfType<Creature>().Subject;
        (creature.Power, creature.Toughness).Should().Be((2, 1));
        creature.HasEffectiveKeyword("Flying").Should().BeTrue();

        await DrawAsync(game, game.Bob, 2);
        game.Alice.Zones.Hand.Count.Should().Be(1, "only Bob's second draw triggers Mastermind (CR 121.2, 603.2)");
        await DrawAsync(game, game.Carol, 2);
        game.Alice.Zones.Hand.Count.Should().Be(2, "each opponent has a separate draw history");
        await DrawAsync(game, game.Alice, 1);
        game.Alice.Zones.Hand.Count.Should().Be(3);

        await game.RunTurnAsync(game.Carol, 2);
        await DrawAsync(game, game.Carol, 1);
        game.Alice.Zones.Hand.Count.Should().Be(4, "the same opponent can trigger Mastermind on the next turn");
        await DrawAsync(game, game.Bob, 2);
        game.Alice.Zones.Hand.Count.Should().Be(5, "Bob's history also starts over on Carol's turn");
    }

    [Fact]
    [Validates(Mastermind, 3)]
    public async Task MastermindUsesActualDrawsAfterBlinkAndReadsItsLiveController()
    {
        using var game = ThreeSeats();
        var card = game.Enter(game.Alice, Mastermind);
        await DrawAsync(game, game.Carol, 1);
        game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile, game.Alice);
        game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        var control = ControlEffects.Gain((Permanent)card, game.Carol);
        game.Services.Effects.Register(control);
        card.Controller.Should().BeSameAs(game.Carol);
        await DrawAsync(game, game.Carol, 1);
        game.Carol.Zones.Hand.Count.Should().Be(2, "her own second draw cannot trigger a stolen Mastermind");

        await DrawAsync(game, game.Bob, 1);
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => ReferenceEquals(intent.Player, game.Bob), (_, _) => null, oneShot: true));
        await DrawAsync(game, game.Bob, 1);
        game.Bob.CardsDrawnThisTurn.Should().Be(1, "a replaced draw never happened (CR 614.6)");
        game.Carol.Zones.Hand.Count.Should().Be(2);

        await DrawAsync(game, game.Bob, 1);
        game.Carol.Zones.Hand.Count.Should().Be(3, "the actual second draw benefits the live controller");
        game.Alice.Zones.Hand.Count.Should().Be(0);

        game.Services.Effects.Unregister(control);
        game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile, game.Alice);
        await DrawAsync(game, game.Alice, 1);
        game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        var bobControl = ControlEffects.Gain((Permanent)card, game.Bob);
        game.Services.Effects.Register(bobControl);
        await DrawAsync(game, game.Alice, 1);
        game.Bob.Zones.Hand.Count.Should().Be(3, "entering a new object never resets a player's draw history (CR 400.7)");
    }

    [Fact]
    public async Task ACopyOfMastermindFiresForItsOwnControllerInTheForkOnly()
    {
        using var game = ThreeSeats();
        var original = (Permanent)game.Enter(game.Alice, Mastermind);
        game.PushSpell(game.Carol, new Sorcery("Copy probe", "{0}"),
            new Effect("Copy Mastermind", async ctx => await TokenFactory.CreateCopiesAsync(original, ctx.Controller, ctx)));
        await game.ResolveAsync();
        var copy = game.Carol.Zones.Battlefield.GetCards().OfType<Permanent>().Single();
        copy.Name.Should().Be(Mastermind);
        game.Services.Zones.MoveCard(original, ZoneType.Battlefield, ZoneType.Exile, game.Alice);

        game.SetTurn(game.Bob);
        await DrawAsync(game, game.Bob, 1);
        var divination = game.Place(game.Bob, "Divination", ZoneType.Hand);
        game.AddMana(game.Bob, "2U");
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        using (fork.Driver.Open())
        {
            var bob = fork.State.PlayerFor(game.Bob);
            var carol = fork.State.PlayerFor(game.Carol);
            fork.Driver.SetPosition(bob, 1, StepStateType.PreCombatMain);
            var spell = fork.State.CardMap[divination.InstanceId];
            (await fork.Driver.ActAsync(bob, new PriorityAction.CastSpell(spell, []))).Should().BeTrue();
            await fork.Driver.PriorityRoundAsync();
            bob.CardsDrawnThisTurn.Should().Be(3);
            carol.Zones.Hand.Count.Should().Be(1, "the copy tracks its own source (CR 707.2)");
        }

        game.Bob.CardsDrawnThisTurn.Should().Be(1);
        game.Carol.Zones.Hand.Count.Should().Be(0, "the fork drew for its own seats");
    }

    [Fact]
    [Validates(Mastermind, 4)]
    public async Task MastermindActivationDrawsForAllSeatsInTurnOrder()
    {
        using var game = ThreeSeats();
        var card = game.Enter(game.Alice, Mastermind);
        var order = new List<Player>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => order.Add(e.Player));
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "3U");

        (await game.ActivateAsync(game.Alice, card.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        order.Should().Equal(game.Bob, game.Carol, game.Alice);
        game.Players.Should().OnlyContain(player => player.Zones.Hand.Count == 1);
    }

    [Fact]
    [Validates(Sheoldred, 1)]
    [Validates(Sheoldred, 2)]
    public async Task SheoldredGainsOnItsControllersDrawAndDrainsOnlyTheOpponentWhoDrew()
    {
        using var game = ThreeSeats(playersGame: true);
        var card = game.Place(game.Alice, Sheoldred, ZoneType.Hand);
        game.AddMana(game.Alice, "2BB");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
        CombatAbilities.HasDeathtouch((Creature)card).Should().BeTrue();

        await game.RunTurnAsync(game.Bob, 2);
        Life(game).Should().Be((20, 18, 20));
        await game.RunTurnAsync(game.Carol, 3);
        Life(game).Should().Be((20, 18, 18));
        await game.RunTurnAsync(game.Alice, 4);
        Life(game).Should().Be((22, 18, 18));

        var control = ControlEffects.Gain((Permanent)card, game.Bob);
        game.Services.Effects.Register(control);
        await DrawAsync(game, game.Bob, 2);
        Life(game).Should().Be((22, 22, 18), "each draw of the new controller generates its own gain trigger");
        await DrawAsync(game, game.Alice, 1);
        Life(game).Should().Be((20, 22, 18), "the owner is now an opponent");
    }

    [Fact]
    [Validates(Sheoldred, 3)]
    public async Task SheoldredDrainsAnOpponentWhoDraws()
    {
        using var game = ThreeSeats(playersGame: true);
        game.Place(game.Alice, Sheoldred);
        await DrawAsync(game, game.Bob, 1);
        game.Bob.LifeTotal.Should().Be(18);
        game.Carol.LifeTotal.Should().Be(20, "only the player who drew loses life");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SheoldredRemembersEachDrawerAfterTheSourceLeaves(bool bobConcedes)
    {
        using var game = ThreeSeats();
        var card = game.Enter(game.Alice, Sheoldred);
        Task? departure = null;
        Probe(game, () =>
        {
            Fx.DrawCardsForTests(game.Bob, 1);
            Fx.DrawCardsForTests(game.Carol, 1);
            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile, game.Alice);
            if (bobConcedes) departure = game.Game.ConcedeWhenNextChecked(game.Bob);
        });
        await game.ResolveAsync();
        if (departure is not null) await departure;

        Life(game).Should().Be((20, bobConcedes ? 20 : 18, 18),
            "the triggers survive the source (CR 113.7a) and cannot drain a departed player's life (CR 800.4a)");
    }

    [Fact]
    [Validates(Mystic, 1)]
    [Validates(Mystic, 2)]
    public async Task MysticReadsItsControllersActualSecondDrawEvenAfterControlChanges()
    {
        using var game = ThreeSeats(playersGame: true);
        var card = game.Place(game.Alice, Mystic, ZoneType.Hand);
        await DrawAsync(game, game.Alice, 1);
        game.AddMana(game.Alice, "1U");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
        ((Creature)card).HasEffectiveKeyword("Flying").Should().BeTrue();

        await DrawAsync(game, game.Alice, 2);
        AssertFaeries(game.Alice, 1);
        await game.RunTurnAsync(game.Carol, 2);
        await DrawAsync(game, game.Bob, 1);
        game.Services.Effects.Register(ControlEffects.Gain((Permanent)card, game.Bob));
        await DrawAsync(game, game.Bob, 2);
        AssertFaeries(game.Bob, 1);
        AssertFaeries(game.Alice, 1);

        static void AssertFaeries(Player player, int number)
        {
            var tokens = player.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c.Name == "Faerie Token").ToArray();
            tokens.Should().HaveCount(number);
            foreach (var token in tokens)
            {
                (token.Power, token.Toughness).Should().Be((1, 1));
                token.HasSubtype(CardSubtype.Faerie).Should().BeTrue();
                token.GetEffectiveColors().Should().Equal(ManaColor.Blue);
                token.HasEffectiveKeyword("Flying").Should().BeTrue();
            }
        }
    }

    [Theory]
    [InlineData(Mastermind)]
    [InlineData(Mystic)]
    [InlineData(Sheoldred)]
    public async Task ANewDrawUsesTheNewControllerWhileAnEarlierTriggerIsPending(string name)
    {
        using var game = ThreeSeats();
        var card = (Permanent)game.Enter(game.Alice, name);
        Probe(game, () =>
        {
            // CR 603.3a: keep Alice's firing, but check the next event for Bob.
            Fx.DrawCardsForTests(name == Mastermind ? game.Bob : game.Alice, 2);
            game.Services.Effects.Register(ControlEffects.Gain(card, game.Bob));
            card.Controller.Should().BeSameAs(game.Bob);
            Fx.DrawCardsForTests(name == Mastermind ? game.Alice : game.Bob, 2);
        });
        await game.ResolveAsync();

        if (name == Mastermind)
            (game.Alice.CardsDrawnThisTurn, game.Bob.CardsDrawnThisTurn).Should().Be((3, 3));
        else if (name == Mystic)
        {
            foreach (var player in new[] { game.Alice, game.Bob })
                player.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Faerie Token");
        }
        else
            Life(game).Should().Be((24, 24, 20));
    }

    [Fact]
    public async Task SheoldredDoesNotDrainItsNewControllerWhileAnOpponentTriggerIsPending()
    {
        using var game = ThreeSeats();
        var card = (Permanent)game.Enter(game.Alice, Sheoldred);
        Probe(game, () =>
        {
            Fx.DrawCardsForTests(game.Carol, 1);
            game.Services.Effects.Register(ControlEffects.Gain(card, game.Bob));
            Fx.DrawCardsForTests(game.Bob, 1);
        });
        await game.ResolveAsync();

        Life(game).Should().Be((20, 22, 18));
    }

    [Fact]
    public async Task ReplacedDrawsDoNotTriggerAnyOfTheThreePermanents()
    {
        using var game = ThreeSeats();
        game.Enter(game.Alice, Mastermind);
        game.Enter(game.Alice, Sheoldred);
        game.Enter(game.Bob, Mystic);
        await DrawAsync(game, game.Bob, 1);
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => ReferenceEquals(intent.Player, game.Bob), (_, _) => null, oneShot: true));

        await DrawAsync(game, game.Bob, 1);
        Life(game).Should().Be((20, 18, 20));
        game.Alice.CardsDrawnThisTurn.Should().Be(0);
        game.Bob.Zones.Battlefield.GetCards().Should().NotContain(c => c.Name == "Faerie Token");

        // CR 121.6, 614.11: only the next actual draw is Bob's second.
        await DrawAsync(game, game.Bob, 1);
        Life(game).Should().Be((22, 16, 20));
        game.Alice.CardsDrawnThisTurn.Should().Be(1);
        game.Bob.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Faerie Token");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void DrawTriggersRegisterOnlyWhileTheirSourcesArePresent(int count)
    {
        using var game = ThreeSeats();
        var bus = (EventBus)game.Services.EventBus;
        var handlers = bus.HandlerCount;
        var triggers = game.Services.Triggers.RegisteredCount;
        var cards = Enumerable.Range(0, count).Select(i =>
            game.Enter(game.Alice, (i % 3) switch { 0 => Mastermind, 1 => Mystic, _ => Sheoldred })).ToArray();

        game.Services.Triggers.RegisteredCount.Should().Be(triggers + count + count / 3);
        bus.HandlerCount.Should().Be(handlers);
        foreach (var card in cards) game.Leave(card, ZoneType.Exile);
        game.Services.Triggers.RegisteredCount.Should().Be(triggers);
        bus.HandlerCount.Should().Be(handlers);
    }

    private static (int, int, int) Life(TestGame game) =>
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal);

    private static async Task DrawAsync(TestGame game, Player player, int count)
    {
        Probe(game, () => Fx.DrawCardsForTests(player, count));
        await game.ResolveAsync();
    }

    private static void Probe(TestGame game, Action effect) =>
        game.PushSpell(game.Alice, new Sorcery("Draw probe", "{0}"), new Effect("Draw probe", effect));
}
