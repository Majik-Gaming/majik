using FluentAssertions;
using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class LookAndDistributePlayTests
{
    [Theory]
    [InlineData(2, "Island")]
    [InlineData(4, "Island")]
    [InlineData(2, "Shock")]
    [InlineData(4, "Shock")]
    public async Task TheAssignedCardCanBePlayedAtItsNormalCost(int seats, string exiled)
    {
        using var game = Table(seats, ["Forest", exiled, "Swamp", "Plains"]);
        var player = game.Alice;
        var found = player.Zones.Library.CardsView.ToArray();
        var definition = DefinitionGenerator.GenerateReplacing(
            EmbeddedCardRepository.Shared.GetByName("Expressive Iteration")!, typeof(LookAndDistributePlayTests));
        definition.Card.Should().NotBeNull();
        var spell = game.Place(player, DefinitionBuild.Build(definition.Card!.Definition, player), ZoneType.Hand);
        game.Script(player).QueueLibraryPick(options => options[2]);
        game.Script(player).QueueLibraryPick(options => options[0]);
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(player, "UR");

        (await game.CastAsync(player, spell)).Should().BeTrue();
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().Equal(found[2]);
        player.Zones.Library.CardsView.Should().Equal(found[3], found[0]);
        player.Zones.Exile.CardsView.Should().Equal(found[1]);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        var libraryMoves = moves.Where(move => move.FromZone == ZoneType.Library).ToArray();
        libraryMoves[0].Simultaneous.Should().NotBeNull().And.BeSameAs(libraryMoves[1].Simultaneous);
        foreach (var viewer in game.Players.Skip(1))
        {
            EventPayloadBuilder.Build(libraryMoves[0], viewer, null).GetProperty("hidden").GetBoolean().Should().BeTrue();
            EventPayloadBuilder.Build(libraryMoves[1], viewer, null).GetProperty("cardName").GetString().Should().Be(exiled);
        }

        var card = (Card)found[1];
        if (card is Land)
        {
            game.SetTurn(player, StepStateType.DeclareAttackers);
            (await game.ActAsync(player, new PriorityAction.PlayLand(card))).Should().BeFalse();
            game.SetTurn(player);
            (await game.ActAsync(player, new PriorityAction.PlayLand(card))).Should().BeTrue();
            (await game.ActAsync(player, new PriorityAction.PlayLand(found[2]))).Should().BeFalse();
            card.Zone.Should().Be(ZoneType.Battlefield);
        }
        else
        {
            var cast = new PriorityAction.CastSpell(card, [],
                AlternativeCost: new ExileCastAlternativeCost("from exile", card.RuntimeExileCastCost!));
            PriorityLegalActions.Build(game.Context()).CastableCardIds.Should().NotContain(card.InstanceId);
            game.AddMana(player, "R");
            game.Script(player).QueueTargets([game.Bob]);
            (await game.ActAsync(player, cast)).Should().BeTrue();
            await game.ResolveAsync();
            game.Bob.LifeTotal.Should().Be(18);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AShortLibraryDoesNotGrantExilePlay(int count)
    {
        using var game = Table(4, ScenarioKit.Library.Take(count).ToArray());
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.ToArray();
        var drawn = game.Record<CardDrawnEvent>();

        await ScenarioKit.Cast(game, player, "Expressive Iteration", "UR");
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().Equal(cards.Take(1));
        player.Zones.Library.CardsView.Should().Equal(cards.Skip(1));
        player.Zones.Exile.CardsView.Should().BeEmpty();
        player.HasLost.Should().BeFalse();
        drawn.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public async Task AnticipateOnlyOrdersWhenAtLeastTwoCardsRemain(int count, int asks)
    {
        using var game = Table(2, ScenarioKit.Library.Take(count).ToArray());
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.ToArray();
        var orderQuestions = 0;
        game.Script(player).QueueLibraryPick(options => options[^1]);
        game.Script(player).QueueChoice(options =>
        {
            orderQuestions++;
            return options.Reverse().ToArray();
        });

        await ScenarioKit.Cast(game, player, "Anticipate", "1U");
        await game.ResolveAsync();

        orderQuestions.Should().Be(asks);
        player.Zones.Hand.CardsView.Should().Equal(cards.TakeLast(1));
        player.Zones.Library.CardsView.Should().Equal(cards.SkipLast(1).Reverse());
        player.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task AnAwaitedExileRedirectAndTheHandRedirectGrantNoPermission()
    {
        using var game = Table(4, ["Island", "Mountain", "Forest", "Plains"]);
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.Cast<Card>().ToArray();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == cards[0] && move.ToZone == ZoneType.Hand,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == cards[2] && move.ToZone == ZoneType.Exile, (_, _) => throw new InvalidOperationException(),
            async (move, _, context) =>
            {
                waiting.SetResult();
                await proceed.Task.WaitAsync(HangGuard.Bound, context.Ct);
                return move with { ToZone = ZoneType.Graveyard };
            }, oneShot: true));

        await ScenarioKit.Cast(game, player, "Expressive Iteration", "UR");
        var resolving = game.ResolveAsync();
        try
        {
            await waiting.Task.WaitAsync(HangGuard.Bound);
            player.Zones.Library.CardsView.Should().Equal(cards);
            player.Zones.Exile.CardsView.Should().BeEmpty();
        }
        finally { proceed.TrySetResult(); }
        await resolving.WaitAsync(HangGuard.Bound);

        player.Zones.Exile.CardsView.Should().Equal(cards[0]);
        player.Zones.Library.CardsView.Should().Equal(cards[3], cards[1]);
        cards[2].Zone.Should().Be(ZoneType.Graveyard);
        cards.Should().OnlyContain(card => card.RuntimeExileCastAllowedCaster == null);
    }

    [Theory]
    [InlineData("Island")]
    [InlineData("Counterspell")]
    public async Task ThePermissionSuppliesNeitherAnExtraLandPlayNorAMissingTarget(string name)
    {
        using var game = Table(2, ["Swamp", "Forest", name, "Plains"]);
        var player = game.Alice;
        var land = game.Place(player, "Mountain", ZoneType.Hand);
        (await game.ActAsync(player, new PriorityAction.PlayLand(land))).Should().BeTrue();
        var exiled = (Card)player.Zones.Library.CardsView[2];
        await ScenarioKit.Cast(game, player, "Expressive Iteration", "UR");
        await game.ResolveAsync();
        game.AddMana(player, "UU");

        exiled.RuntimeExileCastAllowedCaster.Should().BeSameAs(player);
        var offered = PriorityLegalActions.Build(game.Context());
        offered.PlayableLandIds.Should().NotContain(exiled.InstanceId);
        offered.CastableCardIds.Should().NotContain(exiled.InstanceId);

        await game.BeginStepAsync(StepStateType.Cleanup);
        exiled.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Fact]
    public async Task AnExileThatLeavesAndReturnsDuringTheAnnouncementGetsNoPermission()
    {
        using var game = Table(4, ["Swamp", "Island", "Mountain", "Plains"]);
        var player = game.Alice;
        var exiled = (Card)player.Zones.Library.CardsView[2];
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ArrivedCard != exiled || move.FromZone != ZoneType.Library || move.ToZone != ZoneType.Exile) return;
            game.Services.Zones.MoveCard(exiled, ZoneType.Exile, ZoneType.Hand, player);
            game.Services.Zones.MoveCard(exiled, ZoneType.Hand, ZoneType.Exile, player);
        });

        await ScenarioKit.Cast(game, player, "Expressive Iteration", "UR");
        await game.ResolveAsync();

        exiled.Zone.Should().Be(ZoneType.Exile);
        exiled.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        exiled.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Theory]
    [InlineData(2, false, "Forest")]
    [InlineData(2, false, "Shock")]
    [InlineData(2, true, "Forest")]
    [InlineData(2, true, "Shock")]
    [InlineData(4, false, "Forest")]
    [InlineData(4, false, "Shock")]
    [InlineData(4, true, "Forest")]
    [InlineData(4, true, "Shock")]
    public async Task TheBotKeepsTheBestOtherCardAndSavesThePlayableExile(int seats, bool search, string playable)
    {
        using var game = Table(seats, ["Baneslayer Angel", "Cloud Sprite", playable, "Plains"]);
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.ToArray();
        for (var i = 0; i < 4; i++) ((Land)game.Place(player, "Plains", ZoneType.Battlefield)).Tap();
        if (playable == "Shock") game.Place(player, "Mountain", ZoneType.Battlefield);
        await ScenarioKit.Cast(game, player, "Expressive Iteration", "UR");
        var strategy = search ? "mcts" : BotSeat.DefaultStrategy;
        game.SetAgent(player, BotSeat.Create(player, BotSeat.ConfigFor("Default", seed: 19, strategy) with { PrioritySearchEnabled = false }));
        var moved = game.Record<CardMovedEvent>();

        await game.ResolveAsync();

        moved.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand)
            .Should().ContainSingle().Which.ArrivedCard.Should().BeSameAs(cards[0]);
        moved.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile)
            .Should().ContainSingle().Which.ArrivedCard.Should().BeSameAs(cards[2]);
        player.Zones.Library.CardsView.Should().Equal(cards[3], cards[1]);
    }

    [Fact]
    public async Task LookingAtACardWithNoRulesReportsNoCastOfIt()
    {
        const string unknown = "Consult the Star Charts";
        using var faults = Majik.Core.Game.EngineDiagnostics.Collect();
        using var game = new TestGame(new(Deck: [unknown, "Swamp", "Plains", "Forest"]), playersGame: true);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");

        await ScenarioKit.Cast(game, game.Alice, "Expressive Iteration", "UR");
        await game.ResolveAsync();

        game.Alice.Zones.Hand.CardsView.Should().ContainSingle().Which.Name.Should().Be(unknown);
        faults.Faults.Should().BeEmpty("a private look (CR 701.20e) is no attempt to cast the card");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RandomBottomUsesTheGamesSeedInIndependentNestedForks(int seats)
    {
        const int seed = 19;
        using var game = new TestGame(new(Deck: ScenarioKit.Library.Take(6).ToArray()),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, seed: seed);
        await ScenarioKit.Cast(game, game.Alice, "Shimmer of Possibility", "1U");
        var original = Names(game.Alice);
        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);

        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();
        Names(game.Alice).Should().Equal(original);
        Names(fork.Game.Players[0]).Should().Equal(original);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        await game.ResolveAsync();

        var expected = original.Skip(1).Take(3).ToList();
        new GameRandom(seed).Shuffle(expected);
        var library = Names(game.Alice);
        library.Should().Equal(original.Skip(4).Concat(expected));
        Names(fork.Game.Players[0]).Should().Equal(library);
        Names(nested.Game.Players[0]).Should().Equal(library);

        static string[] Names(Majik.Core.Players.Player seat) => seat.Zones.Library.CardsView.Select(card => card.Name).ToArray();
        static SandboxGame Fork(Majik.Core.Game.Game source) => SandboxGame.From(source.Players, new GameRandom(seed),
            static _ => new ScriptedAgent { PlainAnswers = true }, source.Services.Stack, source.Services.TurnState, source.Services.Cards);
    }

    private static TestGame Table(int seats, string[] deck) =>
        new(new(Deck: deck), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
}
