using FluentAssertions;
using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class LookAndDistributeEdgeTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public async Task ShortLibrariesFillTheSlotsInOrderWithoutDrawing(int length, int questions)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library.Take(length).ToArray()), carol: new());
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.ToArray();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        var drawn = game.Record<CardDrawnEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>((draw, _) => draw.Player == player,
            (_, _) => throw new InvalidOperationException("Choosing a card for hand cannot attempt a draw.")));

        await ScenarioKit.Cast(game, player, "Moment of Truth", "1U");
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().Equal(cards.Take(1));
        player.Zones.Graveyard.CardsView.Where(card => cards.Contains(card)).Should().Equal(cards.Skip(1));
        player.Zones.Library.CardsView.Should().BeEmpty();
        player.HasLost.Should().BeFalse();
        drawn.Should().BeEmpty();
        decisions.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>()
            .Count(pick => pick.Context.Reason == DecisionReason.LookedAt).Should().Be(questions);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task SleightOfHandUsesTheDefaultFirstCardUnlessItHasNoCards(int length)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library.Take(length).ToArray()));
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.ToArray();

        await ScenarioKit.Cast(game, player, "Sleight of Hand", "U");
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().Equal(cards.Take(1));
        player.Zones.Library.CardsView.Should().Equal(cards.Skip(1));
        player.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task TheGraveyardReplacementSettlesBeforeAnyOfThePlacementsCommit()
    {
        using var game = new TestGame(new(Deck: ["Island", "Swamp", "Forest", "Mountain"]), carol: new(), dave: new());
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.ToArray();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Graveyard,
            (_, _) => throw new InvalidOperationException("The replacement must be awaited."),
            async (move, _, resolution) =>
            {
                attempts++;
                waiting.SetResult();
                await proceed.Task.WaitAsync(HangGuard.Bound, resolution.Ct);
                return move with { ToZone = ZoneType.Exile };
            }, oneShot: true));

        await ScenarioKit.Cast(game, player, "Moment of Truth", "1U");
        var resolving = game.ResolveAsync();
        try
        {
            await waiting.Task.WaitAsync(HangGuard.Bound);
            player.Zones.Library.CardsView.Should().Equal(cards);
            player.Zones.Hand.CardsView.Should().BeEmpty();
        }
        finally
        {
            proceed.TrySetResult();
        }
        await resolving.WaitAsync(HangGuard.Bound);
        player.Zones.Hand.CardsView.Should().Equal(cards[0]);
        player.Zones.Exile.CardsView.Should().Equal(cards[1]);
        player.Zones.Library.CardsView.Should().Equal(cards[3], cards[2]);

        await ScenarioKit.Cast(game, player, "Moment of Truth", "1U");
        await game.ResolveAsync();
        attempts.Should().Be(1);
        cards[2].Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnOpponentsLeylineExilesOnlyTheCardForTheGraveyard(int seats)
    {
        using var game = new TestGame(new(Deck: ["Island", "Swamp", "Forest", "Mountain"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var cards = you.Zones.Library.CardsView.ToArray();
        await ScenarioKit.PutReplacement(game, game.Players[^1], "Leyline of the Void");
        game.Script(you).QueueLibraryPick(_ => cards[2]);
        game.Script(you).QueueLibraryPick(_ => cards[1]);

        await ScenarioKit.Cast(game, you, "Moment of Truth", "1U");
        await game.ResolveAsync();

        you.Zones.Hand.CardsView.Should().Equal(cards[2]);
        cards[1].Zone.Should().Be(ZoneType.Exile);
        you.Zones.Library.CardsView.Should().Equal(cards[3], cards[0]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGraveyardArrivalTriggersCreepingChill(int seats)
    {
        using var game = new TestGame(new(Deck: ["Island", "Creeping Chill", "Forest", "Mountain"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var chill = you.Zones.Library.CardsView[1];
        var oldLife = you.LifeTotal;
        var lives = game.Players.Skip(1).Select(player => player.LifeTotal).ToArray();
        game.Script(you).QueueYesNo(true);

        await ScenarioKit.Cast(game, you, "Moment of Truth", "1U");
        await game.ResolveAsync();

        chill.Zone.Should().Be(ZoneType.Exile);
        you.LifeTotal.Should().Be(oldLife + 3);
        game.Players.Skip(1).Select(player => player.LifeTotal).Should().Equal(lives.Select(life => life - 3));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardThatChangesIncarnationDuringTheQuestionIsNeverTaken(bool shuffle)
    {
        using var game = new TestGame(new(Deck: ["Island", "Swamp", "Forest", "Mountain"]), carol: new());
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.Cast<Card>().ToArray();
        var first = cards[0];
        var original = first.Ref;
        game.Script(player).QueueLibraryPick(offered =>
        {
            if (shuffle)
                LibraryShuffle.ShuffleLibrary(player, "test");
            else
            {
                game.Services.Zones.MoveCard(first, ZoneType.Library, ZoneType.Exile, player);
                game.Services.Zones.MoveCard(first, ZoneType.Exile, ZoneType.Library, player);
            }
            first.Ref.Should().NotBe(original);
            return offered[0];
        });

        await ScenarioKit.Cast(game, player, "Telling Time", "1U");
        await game.ResolveAsync();

        first.Zone.Should().Be(ZoneType.Library);
        player.Zones.Hand.CardsView.Should().Equal(shuffle ? [] : new ICard[] { cards[1] });
    }

    [Fact]
    public async Task AShuffleInResponseChangesWhatTheSpellLooksAt()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var player = game.Alice;
        var first = player.Zones.Library.CardsView[0];
        await ScenarioKit.Cast(game, player, "Telling Time", "1U");

        using (game.Game.EnterScope())
            LibraryShuffle.ShuffleLibrary(player, "response");
        var after = player.Zones.Library.CardsView.ToArray();
        after[0].Should().NotBeSameAs(first);
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().Equal(after[0]);
        player.Zones.Library.CardsView.Should().Equal(after.Take(2).Skip(1).Concat(after.Skip(3)).Append(after[2]));
    }

    [Fact]
    public async Task ASpellPlayedInResponseCanChangeTheCardsLookedAt()
    {
        using var game = new TestGame(new(Deck: ["Island", "Swamp", "Forest", "Mountain", "Plains"]));
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.ToArray();
        game.Script(player).QueueScryDecision(new ScryAction.ScryDecision([cards[0]], []));
        game.Script(player).QueueLibraryPick(offered =>
        {
            offered.Should().Equal(cards[2], cards[3], cards[4]);
            return offered[0];
        });

        await ScenarioKit.Cast(game, player, "Telling Time", "1U");
        await ScenarioKit.Cast(game, player, "Opt", "U");
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().Equal(cards[1], cards[2]);
        player.Zones.Library.CardsView.Should().Equal(cards[3], cards[0], cards[4]);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 5)]
    [InlineData(true, 0)]
    [InlineData(true, 5)]
    public async Task BothBotsKeepTheNeededLandOrTheBestCard(bool search, int lands)
    {
        using var game = new TestGame(new(Deck: ["Shock", "Forest", "Baneslayer Angel", "Island"]));
        var you = game.Alice;
        // Two are tapped, as they are for the spell itself: Shock can be paid for now and the Angel only next turn.
        for (var i = 0; i < lands; i++)
        {
            var land = game.Place(you, i == 0 ? "Mountain" : "Plains", ZoneType.Battlefield).Should().BeAssignableTo<Permanent>().Subject;
            if (i is 1 or 2) land.Tap();
        }
        await ScenarioKit.Cast(game, you, "Moment of Truth", "1U");
        var moved = game.Record<CardMovedEvent>();
        var strategy = search ? "mcts" : BotSeat.DefaultStrategy;
        game.SetAgent(you, BotSeat.Create(you, BotSeat.ConfigFor("Default", seed: 19, strategy) with { PrioritySearchEnabled = false }));

        await game.ResolveAsync();

        moved.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand)
            .Should().ContainSingle().Which.ArrivedCard.Name.Should().Be(lands > 0 ? "Baneslayer Angel" : "Forest");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsChooseTheNeededLandAndACastableSpell(bool search)
    {
        using var game = new TestGame(new(Deck: ["Baneslayer Angel", "Griselbrand", "Island", "Opt"]));
        var you = game.Alice;
        game.Place(you, "Island");
        await ScenarioKit.Cast(game, you, "Scattered Thoughts", "3U");
        var moves = game.Record<CardMovedEvent>();
        var strategy = search ? "mcts" : BotSeat.DefaultStrategy;
        game.SetAgent(you, BotSeat.Create(you, BotSeat.ConfigFor("Default", seed: 19, strategy) with { PrioritySearchEnabled = false }));

        await game.ResolveAsync();

        moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand)
            .Select(move => move.ArrivedCard.Name).Should().BeEquivalentTo("Island", "Opt");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(30)]
    [InlineData(300)]
    public async Task LargeLooksStillAskOnlyOneQuestionPerChoice(int count)
    {
        using var game = new TestGame(new(Deck: Enumerable.Repeat("Island", count + 1).ToArray()), carol: new());
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.ToArray();
        var asks = new DecisionLog();
        asks.Attach(game.Game);
        var definition = CardDefinition.Sorcery("Distribution Fixture", "{U}").Spell(static _ => { },
            new EffectDef.LookAndDistribute(count, Seq.Of(EffectDef.LookDestination.Hand,
                EffectDef.LookDestination.Graveyard, EffectDef.LookDestination.Bottom))).Build();
        var spell = game.Place(player, DefinitionBuild.Build(definition, player), ZoneType.Hand);
        game.AddMana(player, "U");
        (await game.CastAsync(player, spell)).Should().BeTrue();

        await game.ResolveAsync();

        var sizes = asks.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>()
            .Where(pick => pick.Context.Reason == DecisionReason.LookedAt).Select(pick => pick.Options.Count);
        sizes.Should().Equal(count == 3 ? new[] { count, count - 1 } : [count, count - 1, count - 2]);
        player.Zones.Library.CardsView.Should().Equal(cards.Skip(3).Append(cards[2]));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(30)]
    [InlineData(300)]
    public async Task AChosenTailUsesOnePrivateOrderAtEveryScale(int count)
    {
        using var game = new TestGame(new(Deck: Enumerable.Repeat("Island", count + 1).ToArray()), carol: new());
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.ToArray();
        var asks = new DecisionLog();
        asks.Attach(game.Game);
        game.Script(player).QueueChoice(options => options.Reverse().ToArray());
        var definition = CardDefinition.Sorcery("Distribution Fixture", "{U}").Spell(static _ => { },
            new EffectDef.LookAndDistribute(count, Seq.Of(EffectDef.LookDestination.Hand))
            {
                Remainder = EffectDef.LookRemainder.ChosenBottom,
            }).Build();
        var spell = game.Place(player, DefinitionBuild.Build(definition, player), ZoneType.Hand);
        game.AddMana(player, "U");

        (await game.CastAsync(player, spell)).Should().BeTrue();
        await game.ResolveAsync();

        asks.Entries.Select(entry => entry.Decision).OfType<ChooseOrder<ICard>>()
            .Should().ContainSingle().Which.Items.Should().Equal(cards.Skip(1).Take(count - 1));
        player.Zones.Hand.CardsView.Should().Equal(cards[0]);
        player.Zones.Library.CardsView.Should().Equal(cards.Skip(count).Concat(cards.Skip(1).Take(count - 1).Reverse()));
    }
}
