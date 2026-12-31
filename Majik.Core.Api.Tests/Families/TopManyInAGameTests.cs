using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TopManyInAGameTests
{
    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    public async Task ACreatureLandCanFillEitherRole(int seats, int partner)
    {
        using var game = new TestGame(new(Deck: ["Dryad Arbor", "Forest", "Grizzly Bears", "Shock"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var top = player.Zones.Library.CardsView.ToArray();
        var spell = PlaceGenerated(game, "Gift of the Gargantuan");
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(player).QueueChoice(options =>
        {
            options.Should().Equal(top.Take(3));
            return [top[0], top[partner]];
        });
        game.AddMana(player, "{2}{G}");

        (await game.CastAsync(player, spell)).Should().BeTrue();
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().BeEquivalentTo(new[] { top[0], top[partner] });
        player.Zones.Library.CardsView.Should().BeEquivalentTo(new[] { top[3 - partner], top[3] });
        reveals.Where(reveal => reveal.Viewers is null).Should().HaveCount(2);
        reveals.Where(reveal => reveal.Viewers is not null).Select(reveal => reveal.Card).Should().Equal(top);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AllMatchingLandsMoveWithTheRemainderWithoutAsking(int seats)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Shock", "Dryad Arbor", "Opt", "Island"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var top = player.Zones.Library.CardsView.ToArray();
        var spell = PlaceGenerated(game, "Mulch");
        var moves = game.Record<CardMovedEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, top[1]) && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        game.AddMana(player, "{1}{G}");

        (await game.CastAsync(player, spell)).Should().BeTrue();
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().BeEquivalentTo(new[] { top[0], top[2] });
        player.Zones.Exile.CardsView.Should().Equal(top[1]);
        player.Zones.Graveyard.CardsView.Should().BeEquivalentTo(new[] { top[3], spell });
        player.Zones.Library.CardsView.Should().Equal(top[4]);
        drawn.Should().BeEmpty();
        revealed.Select(reveal => reveal.Card).Should().Equal(top.Take(4));
        decisions.Entries.Should().NotContain(entry => entry.Decision.Context.Reason == DecisionReason.FromRevealed);
        var batch = moves.Where(move => move.FromZone == ZoneType.Library).ToArray();
        batch.Should().HaveCount(4);
        batch[0].Simultaneous.Should().NotBeNull();
        batch.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, batch[0].Simultaneous));
    }

    [Fact]
    public async Task LairDelveTakesEitherKindFromTheTwoCardPrefix()
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Forest", "Dryad Arbor"]));
        var player = game.Alice;
        var top = player.Zones.Library.CardsView.ToArray();
        var spell = PlaceGenerated(game, "Lair Delve");
        game.AddMana(player, "{2}{G}");

        (await game.CastAsync(player, spell)).Should().BeTrue();
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().BeEquivalentTo(top.Take(2));
        player.Zones.Library.CardsView.Should().Equal(top[2]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task AnnouncedXBoundsTheReveal(int x)
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Opt", "Grizzly Bears", "Hill Giant"]));
        var player = game.Alice;
        var top = player.Zones.Library.CardsView.ToArray();
        var revealed = game.Record<CardRevealedEvent>();
        var spell = PlaceGenerated(game, "Enshrined Memories");
        await ScenarioKit.CastForX(game, player, spell, x, $"{{{x}}}{{G}}");
        await game.ResolveAsync();

        revealed.Select(reveal => reveal.Card).Should().Equal(top.Take(x));
        player.Zones.Hand.CardsView.Should().BeEquivalentTo(top.Take(x).Where(card => card is Creature));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LeadTheStampedeCanDeclineEveryCreatureInAShortLibrary(int seats)
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Shock", "Dryad Arbor"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var top = player.Zones.Library.CardsView.ToArray();
        var spell = PlaceGenerated(game, "Lead the Stampede");
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(player).QueueChoice(offered =>
        {
            offered.Should().Equal(top[0], top[2]);
            return [];
        });
        game.AddMana(player, "{2}{G}");

        (await game.CastAsync(player, spell)).Should().BeTrue();
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().BeEmpty();
        player.Zones.Library.CardsView.Should().BeEquivalentTo(top);
        reveals.Should().OnlyContain(reveal => reveal.Viewers != null);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OffspringMakesItsOwnLookAtTheNextFourCards(int seats)
    {
        using var game = new TestGame(new(Deck: ["Opt", "Forest", "Grizzly Bears", "Shock", "Divination"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var trainer = (Permanent)PlaceGenerated(game, "Thundertrap Trainer");
        var top = player.Zones.Library.CardsView.ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(player).QueueLibraryPick(eligible => eligible.Single(card => card == top[0]));
        game.Script(player).QueueLibraryPick(eligible => eligible.Single(card => card == top[4]));
        game.AddMana(player, "{5}{U}");

        await PrintedOffspringInAGameTests.Cast(game, player, trainer, pay: true);
        await game.ResolveAsync();

        Assert.Single(PrintedOffspringInAGameTests.Children(player, trainer.Name));
        player.Zones.Hand.CardsView.Should().BeEquivalentTo(new[] { top[0], top[4] });
        reveals.Where(reveal => reveal.Viewers is null).Select(reveal => reveal.Card).Should().Equal(top[0], top[4]);
    }

    [Theory]
    [InlineData(false, "Gift of the Gargantuan", "{2}{G}")]
    [InlineData(true, "Gift of the Gargantuan", "{2}{G}")]
    [InlineData(false, "Mulch", "{1}{G}")]
    [InlineData(true, "Mulch", "{1}{G}")]
    public async Task BothBotsTakeTheNeededLandInASeededFourSeatGame(bool client, string name, string mana)
    {
        const int seed = 67;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 24).ToArray());
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Shock", "Forest", "Opt", .. deck.Deck!]),
            deck, deck, seed, dave: deck, playersGame: true);
        var you = game.Alice;
        var top = you.Zones.Library.CardsView.Take(4).ToArray();
        var spell = game.Place(you, name, ZoneType.Hand);
        IPlayerAgent caster = client
            ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
            : new HeuristicBotAgent();
        foreach (var seat in game.Players)
            game.SetAgent(seat, seat == you ? caster : new HeuristicBotAgent());
        game.SetTurn(you, StepStateType.PreCombatMain);
        game.Place(you, "Forest");
        game.Place(you, "Grizzly Bears");
        game.Place(game.Players.Last(), "Grizzly Bears");
        game.AddMana(you, mana);
        var moves = game.Record<CardMovedEvent>();

        var action = Assert.IsType<PriorityAction.CastSpell>(await caster.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.PlayOnAsync(you, turn: 1, lastTurn: 5).WaitAsync(HangGuard.Bound);

        moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand
            && move.Simultaneous is not null && top.Contains(move.Card)).Select(move => move.Card).Should()
            .BeEquivalentTo(name == "Mulch" ? [top[2]] : new[] { top[0], top[2] });
    }

    // CR 208.2a, 604.3. Grist is a 1/1 creature card in a library. Four card types in Bob's graveyard make
    // Tarmogoyf too big, one creature card leaves Lhurgoyf small enough.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePowerLimitAsksWhatTheCardIsInTheLibrary(int seats)
    {
        using var game = new TestGame(new(Deck: ["Grist, the Hunger Tide", "Tarmogoyf", "Lhurgoyf", "Hill Giant", "Forest"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var top = player.Zones.Library.CardsView.ToArray();
        foreach (var name in new[] { "Shock", "Forest", "Divination", "Grizzly Bears" }) game.Place(game.Bob, name, ZoneType.Graveyard);
        game.Script(player).QueueLibraryPick(offered =>
        {
            offered.Should().Equal(top[0], top[2]);
            return top[0];
        });

        await ScenarioKit.Cast(game, player, "Militia Bugler", "{2}{W}");
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().Equal(top[0]);
    }

    // CR 202.3e. Exactly the printed mana value still counts, and X is zero.
    [Fact]
    public async Task TheManaValueLimitIncludesItsNumber()
    {
        using var game = new TestGame(new(Deck: ["Marang River Prowler", "Serra Angel", "Walking Ballista", "Opt", "Forest"]));
        var player = game.Alice;
        var top = player.Zones.Library.CardsView.ToArray();
        var officer = game.Place(player, "Recruitment Officer");
        game.Script(player).QueueLibraryPick(offered =>
        {
            offered.Should().Equal(top[0], top[2]);
            return top[0];
        });
        game.AddMana(player, "{3}{W}");

        (await game.ActivateAsync(player, officer.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        player.Zones.Hand.CardsView.Should().Equal(top[0]);
        player.Zones.Library.CardsView.Take(1).Should().Equal(top[4]);
    }

    // CR 401.4. The order comes from the game's random source, not from the order the cards were looked at in.
    [Fact]
    public async Task ARandomBottomDoesNotKeepTheOrderOfTheLook()
    {
        var orders = new HashSet<string>();
        for (var seed = 1; seed <= 6; seed++)
        {
            using var game = new TestGame(new(Deck: ["Forest", "Shock", "Opt", "Island", "Swamp", "Plains"]), seed: seed);
            await ScenarioKit.Cast(game, game.Alice, "Forging the Anchor", "{2}{U}");
            await game.ResolveAsync();
            var library = game.Alice.Zones.Library.CardsView.Select(card => card.Name).ToArray();
            library.Should().HaveCount(6).And.StartWith("Plains");
            orders.Add(string.Join(", ", library));
        }

        orders.Count.Should().BeGreaterThan(2);
    }

    private static Card PlaceGenerated(TestGame game, string name)
    {
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
        generated.Card.Should().NotBeNull();
        return (Card)game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice), ZoneType.Hand);
    }
}
