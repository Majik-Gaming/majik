using System.Text.Json;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Project 348967017, slice C1: "each player draws a card" and "that player loses N life" as rows of the triggered
/// product, on the cards they finish (CR 121.2c, 603.2, 119.3).</summary>
[Trait("NotAGuard", "plays named cards")]
public sealed class EachPlayerDrawsTriggersInAGameTests
{
    private const string Crawler = "Scrawling Crawler";

    private static TestGame New(int seats) => seats == 2
        ? new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library))
        : new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
            carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));

    private static Permanent Put(TestGame game, Player owner, string name = Crawler) => (Permanent)game.Place(owner, name);

    private static int Held(Player player) => player.Zones.Hand.GetCards().Count();

    private static int[] Lives(TestGame game) => [.. game.Players.Select(p => p.LifeTotal)];

    private static void Draw(TestGame game, Player player, int count)
    {
        using var scope = game.Game.EnterScope();
        Fx.DrawCardsForTests(player, count);
    }

    private static async Task Upkeep(TestGame game, Player of)
    {
        game.SetTurn(of);
        await game.BeginStepAsync(StepStateType.Upkeep);
    }

    private static void PutOnStack(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Crawler, 1)]
    [Validates(Crawler, 2)]
    public async Task Crawler_EachDrawsFromYouInTurnOrder_AndEachOpponentLosesOne(int seats)
    {
        using var game = New(seats);
        Put(game, game.Alice);
        var drawn = game.Record<CardDrawnEvent>();

        await Upkeep(game, game.Alice);

        drawn.Select(e => e.Player.Name).Should().Equal(game.Players.Select(p => p.Name));
        Lives(game).Should().Equal([20, .. Enumerable.Repeat(19, seats - 1)]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Crawler_AnOpponentsUpkeep_DoesNothing(int seats)
    {
        using var game = New(seats);
        Put(game, game.Alice);

        await Upkeep(game, game.Bob);

        game.Players.Select(Held).Should().OnlyContain(held => held == 0);
    }

    // CR 121.2, 603.2c: three cards drawn are three draws.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Crawler_AnOpponentDrawsThree_AndLosesThree(int seats)
    {
        using var game = New(seats);
        Put(game, game.Alice);
        game.SetTurn(game.Alice);

        Draw(game, game.Bob, 3);
        await game.ResolveAsync();

        Lives(game).Should().Equal([20, 17, .. Enumerable.Repeat(20, seats - 2)]);
    }

    // CR 109.5: each Crawler counts its own controller's opponents.
    [Fact]
    public async Task TwoCrawlers_EachSeesItsOwnOpponents()
    {
        using var game = New(4);
        Put(game, game.Alice);
        Put(game, game.Bob);

        await Upkeep(game, game.Alice);

        Lives(game).Should().Equal(19, 19, 18, 18);
    }

    // CR 603.3a: the ability keeps the player and the controller it triggered with.
    [Fact]
    public async Task Crawler_ChangesControlWithTheLossWaiting_ThatPlayerStillLoses()
    {
        using var game = New(4);
        var crawler = Put(game, game.Alice);
        game.SetTurn(game.Alice);
        Draw(game, game.Bob, 1);
        PutOnStack(game);
        game.Services.Effects.Register(ControlEffects.Gain(crawler, game.Bob));

        await game.ResolveAsync();

        Lives(game).Should().Equal(20, 19, 20, 20);
    }

    // CR 800.4a.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Crawler_ThatPlayerLeavesWithTheLossWaiting_NothingHappens(int seats)
    {
        using var game = New(seats);
        Put(game, game.Alice);
        game.SetTurn(game.Alice);
        Draw(game, game.Bob, 1);
        PutOnStack(game);
        _ = game.Game.ConcedeWhenNextChecked(game.Bob);

        await game.ResolveAsync();

        Lives(game).Should().Equal(Enumerable.Repeat(20, seats));
    }

    // CR 113.7a: either ability happens with its source gone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Crawler_LeavesWithAnAbilityWaiting_ItStillHappens(bool upkeep)
    {
        using var game = New(4);
        var crawler = Put(game, game.Alice);
        game.SetTurn(game.Alice);
        if (upkeep)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                game.Leave(crawler, ZoneType.Exile);
                return PriorityAction.Pass;
            });
            await game.BeginStepAsync(StepStateType.Upkeep);
            game.Players.Select(Held).Should().Equal(1, 1, 1, 1);
            // The source is gone before the draws, so nobody watches them.
            Lives(game).Should().Equal(20, 20, 20, 20);
        }
        else
        {
            Draw(game, game.Bob, 1);
            PutOnStack(game);
            game.Leave(crawler, ZoneType.Exile);
            await game.ResolveAsync();
            Lives(game).Should().Equal(20, 19, 20, 20);
        }
    }

    // CR 704.3, 704.5b: every draw is tried before anyone loses, and the two lose together.
    [Fact]
    public async Task Crawler_TwoEmptyLibraries_AllDrawsAreTried()
    {
        using var game = New(4);
        Put(game, game.Alice);
        var losses = new List<(bool Bob, bool Carol, int LastHand)>();
        game.Services.EventBus.Subscribe<PlayerLostEvent>(_ =>
            losses.Add((game.Bob.HasLost, game.Carol.HasLost, Held(game.Players[3]))));
        using (game.Game.EnterScope())
            foreach (var player in new[] { game.Bob, game.Carol })
                foreach (var card in player.Zones.Library.GetCards().ToArray())
                    game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Exile);

        await Upkeep(game, game.Alice);

        losses.Should().Equal((true, true, 1), (true, true, 1));
        (Held(game.Alice), Held(game.Players[3])).Should().Be((1, 1));
    }

    // CR 603.2: a draw replaced by nothing is no draw.
    [Fact]
    public async Task Crawler_AnOpponentsDrawReplaced_NoLoss()
    {
        using var game = New(4);
        Put(game, game.Alice);
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == game.Bob, (_, _) => null));

        await Upkeep(game, game.Alice);

        Lives(game).Should().Equal(20, 20, 19, 19);
    }

    // CR 119.3, 120.3: losing life is not damage.
    [Fact]
    public async Task Crawler_PreventedDamageIsNotTheLifeLost()
    {
        using var game = New(2);
        Put(game, game.Alice);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>((_, _) => true, (_, _) => null));

        await Upkeep(game, game.Alice);

        game.Bob.LifeTotal.Should().Be(19);
    }

    // CR 121.2c, 603.2c: finish a seat's draws before moving on. Each actual draw has its own firing.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TwoCardsEach_StartsWithTheActiveSeat(int seats)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
            carol: new(Deck: ScenarioKit.Library), dave: seats == 4 ? new(Deck: ScenarioKit.Library) : null);
        game.SetTurn(game.Bob);
        Put(game, game.Alice);
        var frame = TriggerProductGame.Frame("When this creature dies", "each player draws two cards");
        var source = game.Place(game.Carol, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture", "", 2, 2).WithAbility(frame).Build(), game.Carol));
        var draws = game.Record<CardDrawnEvent>();

        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        draws.Select(e => e.Player).Should().Equal(game.Players.Skip(1).Append(game.Alice).SelectMany(p => new[] { p, p }));
        Lives(game).Should().Equal([20, .. Enumerable.Repeat(18, seats - 1)]);
    }

    // CR 109.5, 603.3a, 800.4a: the ability's controller stays fixed, but its opponents are read at resolution.
    [Fact]
    public async Task MasterChangesControlAndAnOpponentLeavesWithUpkeepOnTheStack()
    {
        using var game = New(4);
        var master = Put(game, game.Alice, "Master of the Feast");
        var draws = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(master, game.Bob));
            game.Game.ConcedeWhenNextChecked(game.Carol);
            return PriorityAction.Pass;
        });

        await Upkeep(game, game.Alice);

        master.Controller.Should().BeSameAs(game.Bob);
        game.Carol.HasLost.Should().BeTrue();
        draws.Select(e => e.Player).Should().Equal(game.Bob, game.Players[3]);
    }

    [Theory]
    [InlineData("They lose 1 life.")]
    [InlineData("That player loses 1 life.")]
    public void TheEventsPlayerIsNotASpellOrActivationSubject(string sentence)
    {
        var joined = sentence + " You gain 2 life.";
        var spell = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", OracleText = sentence };
        new InstructionSpellFamily().Read(spell, sentence).Should().BeNull();
        new OrderedStepsSpellFamily().Read(new() { Name = "Fixture", TypeLine = "Sorcery", OracleText = joined }, joined)
            .Should().BeNull();
        var activation = "{T}: " + sentence;
        new SimpleActivationFamily().Read(new() { Name = "Fixture", TypeLine = "Artifact", OracleText = activation }, activation)
            .Should().BeNull();
    }

    // CR 603.3a: each waiting trigger remembers its own drawer, including across a saved game.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavedCrawlerLossesReplayWithTheirDrawers(int seats)
    {
        LiveTable Position()
        {
            var first = new Seat(Battlefield: [Crawler]);
            var table = seats == 2 ? LiveTable.Create(first, new Seat())
                : LiveTable.Create(first, new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        static int[] DrawersOnStack(GameFacade game) => [.. game.LiveStack.GetAll().OfType<TriggeredAbility>()
            .Select(trigger => game.Seats.ToList().IndexOf(trigger.TriggeringPlayer!))];

        var table = Position();
        using var live = table.Facade;
        GameSnapshot? saved = null;
        int[] drawers = [];
        await table.RunAsync(_ =>
        {
            if (saved is null && live.LiveStack.Top is TriggeredAbility { TriggeringPlayer: not null })
            {
                drawers = DrawersOnStack(live);
                saved = live.SaveSnapshot();
            }
            return null;
        });

        table.Problems.Should().BeEmpty();
        drawers.Should().BeEquivalentTo(Enumerable.Range(1, seats - 1));
        live.Seats.Select(p => p.LifeTotal).Should().Equal([20, .. Enumerable.Repeat(19, seats - 1)]);
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!, () => Position().Facade)
            .WaitAsync(HangGuard.Bound);
        DrawersOnStack(replay).Should().Equal(drawers);
        replay.Seats.Should().OnlyContain(p => p.LifeTotal == 20);
    }

    // Unnumbered draws can feed themselves or an opposing copy (CR 121.2, 603.2).
    [Theory]
    [InlineData("Whenever a player draws a card", "each player draws a card", false)]
    [InlineData("Whenever you draw a card", "each player draws a card", false)]
    [InlineData("Whenever an opponent draws a card", "each player draws a card", false)]
    [InlineData("Whenever an opponent draws a card", "each opponent draws a card", false)]
    [InlineData("Whenever a player draws a card", "each opponent draws a card", false)]
    [InlineData("Whenever you draw a card", "each opponent draws a card", false)]
    [InlineData("Whenever you draw a card", "you gain 2 life. If you control two or more lands, each opponent draws a card instead", false)]
    [InlineData("Whenever you draw your second card each turn", "each opponent draws a card", true)]
    [InlineData("Whenever a player draws their third card each turn", "each player draws two cards", true)]
    [InlineData("Whenever you draw your second card each turn", "each player draws a card", true)]
    [InlineData("Whenever an opponent draws a card", "that player loses 1 life and you gain 1 life", true)]
    [InlineData("Whenever you draw a card", "that player loses 1 life", false)]
    public void ADrawThatRepeatsIsRefused(string head, string words, bool allowed) =>
        TriggerProductGame.Allowed(head, words).Should().Be(allowed);

    // "That player" after a target of the sentence is the target, not the event's player: refused.
    [Theory]
    [InlineData("target opponent discards a card, then that player loses 1 life")]
    [InlineData("destroy target creature and they lose 2 life")]
    [InlineData("destroy target artifact, then that player loses 1 life")]
    [InlineData("that player loses X life")]
    [InlineData("each player draws four cards")]
    [InlineData("each opponent draws two cards")]
    public void AWordingWithNoGame_IsRefused(string words) =>
        TriggerProductGame.Allowed("Whenever an opponent draws a card", words).Should().BeFalse();

    [Theory]
    [InlineData("Friendly Teddy", 2)]
    [InlineData("Friendly Teddy", 4)]
    [InlineData("Runed Servitor", 2)]
    [InlineData("Runed Servitor", 4)]
    [Validates("Friendly Teddy", 1)]
    [Validates("Runed Servitor", 1)]
    public async Task ADeathDrawsForEverybody(string name, int seats)
    {
        using var game = New(seats);
        var card = Put(game, game.Alice, name);

        game.Leave(card, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Players.Select(Held).Should().OnlyContain(held => held == 1);
    }

    // CR 603.10a: the player who controlled it as it died is "you", and everybody draws once.
    [Theory]
    [InlineData("Friendly Teddy")]
    [InlineData("Runed Servitor")]
    public async Task AStolenOneDying_StillDrawsOnceForEverybody(string name)
    {
        using var game = New(4);
        var card = Put(game, game.Alice, name);
        game.Services.Effects.Register(ControlEffects.Gain(card, game.Bob));
        game.SetTurn(game.Alice);
        var drawn = game.Record<CardDrawnEvent>();

        game.Leave(card, ZoneType.Graveyard);
        await game.ResolveAsync();

        drawn.Select(e => e.Player.Name).Should().Equal(game.Players.Select(p => p.Name));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Soaring Show-Off", 1)]
    [Validates("Soaring Show-Off", 2)]
    public async Task SoaringShowOff_Flies_AndEachPlayerDrawsAsItEnters(int seats)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);

        var card = (Permanent)await game.EnterAsync(game.Alice, "Soaring Show-Off");
        await game.ResolveAsync();

        card.HasEffectiveKeyword("Flying").Should().BeTrue();
        game.Players.Select(Held).Should().OnlyContain(held => held == 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Master of the Feast", 1)]
    [Validates("Master of the Feast", 2)]
    public async Task MasterOfTheFeast_Flies_AndEachOpponentDrawsInYourUpkeep(int seats)
    {
        using var game = New(seats);
        var master = Put(game, game.Alice, "Master of the Feast");

        await Upkeep(game, game.Alice);

        master.HasEffectiveKeyword("Flying").Should().BeTrue();
        game.Players.Select(Held).Should().Equal([0, .. Enumerable.Repeat(1, seats - 1)]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Sheoldred, the Apocalypse", 2)]
    [Validates("Sheoldred, the Apocalypse", 3)]
    public async Task Sheoldred_GainsOnYourDraw_AndAnOpponentLosesOnTheirs(int seats)
    {
        using var game = New(seats);
        var sheoldred = Put(game, game.Alice, "Sheoldred, the Apocalypse");
        CombatAbilities.HasDeathtouch((Creature)sheoldred).Should().BeTrue();
        game.SetTurn(game.Alice);

        Draw(game, game.Alice, 2);
        Draw(game, game.Bob, 1);
        await game.ResolveAsync();

        Lives(game).Should().Equal([24, 18, .. Enumerable.Repeat(20, seats - 2)]);
    }

    // CR 707.2, 603.2: a token copy of the source triggers for itself.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenCopyOfCrawler_TriggersToo(int seats)
    {
        using var game = New(seats);
        var crawler = Put(game, game.Alice);
        using (game.Game.EnterScope()) TokenFactory.CreateCopies(crawler, game.Alice, 1, game.Services.Zones);
        game.SetTurn(game.Alice);

        Draw(game, game.Bob, 1);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
    }

    // The search's copy of the game carries the waiting ability with its player.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheGame_CarriesThatPlayer(bool stacked)
    {
        using var game = New(4);
        Put(game, game.Alice);
        game.SetTurn(game.Alice);
        Draw(game, game.Carol, 1);
        if (stacked) PutOnStack(game);

        var fork = Majik.Core.Simulation.SandboxGame.From(game.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, liveStack: game.Services.Stack,
            liveTurnState: game.Services.TurnState, cardRepo: Majik.Core.CardData.EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);

        fork.State.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 19, 20);
        game.Carol.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BotSeats_PlayTheCardsToTheEnd(int seats)
    {
        using var game = New(seats);
        Put(game, game.Alice);
        Put(game, game.Alice, "Sheoldred, the Apocalypse");
        Put(game, game.Bob, "Master of the Feast");
        Put(game, game.Bob, "Friendly Teddy");
        foreach (var player in game.Players)
            game.SetAgent(player, BotSeat.Create(player, "boros-energy", seed: 1));
        var drawn = game.Record<CardDrawnEvent>();

        var result = await game.PlayOnAsync(game.Alice, 1, 8).WaitAsync(HangGuard.Bound);

        result.Should().NotBeNull();
        drawn.Should().NotBeEmpty();
        game.Players.Should().Contain(p => p.LifeTotal < 20);
    }
}
