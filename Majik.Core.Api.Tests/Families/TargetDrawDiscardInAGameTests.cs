using FluentAssertions;
using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Events;
using StackSpell = Majik.Core.Spells.Spell;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class TargetDrawDiscardInAGameTests
{
    private const string WistfulThinking = "Wistful Thinking";
    private static readonly string[] Deck = ["Mountain", "Island", "Swamp", "Forest", "Plains", "Mountain", "Island"];

    // CR 121.2, 608.2c, 701.9a: only the chosen player draws, then discards from the resulting hand.
    [Theory]
    [InlineData(4)]
    [InlineData(2)]
    public async Task WistfulThinking_AffectsOnlyTheChosenPlayer(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.Place(game.Bob, "Hill Giant", ZoneType.Hand);
        foreach (var other in game.Players.Where(p => p != game.Bob))
        {
            game.Place(other, "Gray Ogre", ZoneType.Hand);
            game.Place(other, "Craw Wurm", ZoneType.Hand);
            game.Place(other, "Cancel", ZoneType.Hand);
            game.Place(other, "Shock", ZoneType.Hand);
        }

        game.Place(game.Alice, "Leyline of Sanctity");
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        await Cast(game, game.Alice, game.Bob);
        await game.ResolveAsync();

        drawn.Select(e => e.Player).Should().Equal(game.Bob, game.Bob);
        discarded.Select(e => e.Player).Should().Equal(Enumerable.Repeat(game.Bob, 4));
        In(game.Bob, ZoneType.Hand).Should().BeEmpty();
        In(game.Bob, ZoneType.Graveyard).Should().BeEquivalentTo("Grizzly Bears", "Hill Giant", "Mountain", "Island");
        game.Players.Where(p => p != game.Bob).Should().OnlyContain(p => p.Zones.Hand.Count == 4);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WistfulThinking_ADrawLimitLeavesOneCardToDiscardFromAnEmptyHand(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Spirit of the Labyrinth");
        var drew = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        await Cast(game, game.Alice, game.Bob);
        await game.ResolveAsync();

        drew.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Bob);
        discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(drew[0].Card);
        In(game.Bob, ZoneType.Hand).Should().BeEmpty();
        game.Bob.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WistfulThinking_OffersOnlyTheDrawersHandAfterDredge(int seats)
    {
        using var game = Table(seats);
        var otherCard = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var imp = game.Place(game.Bob, "Stinkweed Imp", ZoneType.Graveyard);
        foreach (var name in new[] { "Grizzly Bears", "Hill Giant", "Cancel" })
            game.Place(game.Bob, name, ZoneType.Hand);
        game.Script(game.Bob).QueueYesNo(true);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var revealed = game.Record<CardRevealedEvent>();
        var discarded = game.Record<DiscardedEvent>();
        game.Script(game.Bob).QueueFromHand(options =>
        {
            options.Select(card => card.Name).Should().BeEquivalentTo("Stinkweed Imp", "Grizzly Bears", "Hill Giant", "Cancel", "Mountain");
            return imp;
        });
        for (var i = 0; i < 3; i++) game.Script(game.Bob).QueueFromHand(options => options.First());

        await Cast(game, game.Alice, game.Bob);
        await game.ResolveAsync();

        var prompts = log.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>()
            .Where(decision => decision.Context.Reason == DecisionReason.FromHand).ToArray();
        prompts.Should().HaveCount(4).And.OnlyContain(decision => decision.For == game.Bob);
        discarded.Should().HaveCount(4).And.OnlyContain(e => e.Player == game.Bob);
        discarded.Select(e => e.Together).Distinct().Should().ContainSingle();
        revealed.Should().NotContain(e => e.From == ZoneType.Hand);
        otherCard.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WistfulThinking_AnIllegalSoleTargetPreventsBothSteps(bool leaves)
    {
        using var game = Table(4);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        await Cast(game, game.Alice, game.Bob);
        var drew = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        if (leaves) _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        else
        {
            var leyline = game.Place(game.Bob, "Leyline of Sanctity");
            await ScenarioKit.Cast(game, game.Alice, "Flicker of Fate", "1W", leyline);
        }

        await game.ResolveAsync();

        drew.Should().BeEmpty();
        discarded.Should().BeEmpty();
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task WistfulThinking_HexproofAllowsOnlyItsControllersChoice()
    {
        using var game = Table(4);
        game.Place(game.Bob, "Leyline of Sanctity");
        var spell = game.Place(game.Alice, WistfulThinking, ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        var targets = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, spell, game.Carol));
        targets.Should().Contain(game.Alice).And.Contain(game.Carol).And.NotContain(game.Bob);
        await game.ResolveAsync();

        game.SetTurn(game.Bob);
        var draws = game.Record<CardDrawnEvent>();
        await Cast(game, game.Bob, game.Bob);
        await game.ResolveAsync();
        draws.Select(e => e.Player).Should().Equal(game.Bob, game.Bob);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WistfulThinking_ARetargetedCopyUsesOnlyTheNewTarget(bool counterOriginal)
    {
        using var game = Table(4);
        var drew = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var log = new DecisionLog();
        log.Attach(game.Game);
        foreach (var player in new[] { game.Bob, game.Players[3] })
        {
            for (var i = 0; i < 3; i++) game.Place(player, "Grizzly Bears", ZoneType.Hand);
            for (var i = 0; i < 4; i++) game.Script(player).QueueFromHand(options => options.First());
        }
        await Cast(game, game.Alice, game.Bob);
        var original = game.Services.Stack.Top!;
        await ScenarioKit.Cast(game, game.Carol, "Twincast", "UU", original);
        var dave = game.Players[3];
        game.Script(game.Carol).QueueTargets([dave]);
        if (counterOriginal)
        {
            using (game.Game.EnterScope())
                await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
            await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        }

        await game.ResolveAsync();

        drew.Select(e => e.Player).Should().Equal(counterOriginal ? [dave, dave] : [dave, dave, game.Bob, game.Bob]);
        discarded.Select(e => e.Player).Should().Equal(counterOriginal
            ? Enumerable.Repeat(dave, 4) : Enumerable.Repeat(dave, 4).Concat(Enumerable.Repeat(game.Bob, 4)));
        discarded.Select(e => e.Together).Distinct().Should().HaveCount(counterOriginal ? 1 : 2);
        log.Entries.Select(entry => entry.Decision).OfType<ChooseTargets>()
            .Count(choice => choice.For == game.Carol).Should().Be(2, "one target for Twincast and one for its copy");
    }

    // CR 121.4, 704.3, 704.5b: the draw an empty library could not give loses the game only after the whole instruction.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WistfulThinking_AnEmptyLibraryLosesOnlyAfterTheDiscard(int seats)
    {
        using var game = Table(seats);
        foreach (var extra in game.Bob.Zones.Library.GetCards().Skip(1).ToArray())
            game.Services.Zones.MoveCard(extra, ZoneType.Library, ZoneType.Exile, game.Bob);
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        var drawn = game.Record<CardDrawnEvent>();
        var lostAtDiscard = new List<bool>();
        game.Services.EventBus.Subscribe<DiscardedEvent>(e => lostAtDiscard.Add(e.Player.HasLost));

        await Cast(game, game.Alice, game.Bob);
        await game.ResolveAsync();

        drawn.Should().ContainSingle();
        lostAtDiscard.Should().Equal(false, false, false, false);
        game.Bob.HasLost.Should().BeTrue();
        game.Players.Where(p => p != game.Bob).Should().OnlyContain(p => !p.HasLost);
    }

    // CR 603.2c, 603.3, 702.35a: the draw's and each discard's triggers wait for the spell to finish, the madness card's too.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task WistfulThinking_DrawAndDiscardTriggersSeeEveryCardOnceItIsDone(int seats, bool atYourself)
    {
        using var game = Table(seats);
        var (caster, target) = (atYourself ? game.Bob : game.Alice, game.Bob);
        game.SetTurn(caster);
        game.Place(game.Alice, "Underworld Dreams");
        var tourach = (Permanent)game.Place(game.Alice, "Tourach, Dread Cantor");
        var temper = game.Place(target, "Fiery Temper", ZoneType.Hand);
        game.Place(target, "Hill Giant", ZoneType.Hand);
        game.Script(target).QueueYesNo(false);
        var discarded = game.Record<DiscardedEvent>();
        var early = new List<(int Life, int Counters)>();
        game.Services.EventBus.Subscribe<DiscardedEvent>(__ =>
            early.Add((target.LifeTotal, Grown())));

        await Cast(game, caster, target);
        await game.ResolveAsync();

        discarded.Should().HaveCount(4).And.OnlyContain(e => e.Player == target);
        discarded.Select(e => e.Card).Should().Contain(temper);
        early.Should().HaveCount(4).And.OnlyContain(seen => seen.Life == 20 && seen.Counters == 0, "no trigger resolves inside the spell");
        target.LifeTotal.Should().Be(18, "two draws under Underworld Dreams");
        Grown().Should().Be(4, "one for each card discarded");
        temper.Zone.Should().Be(ZoneType.Graveyard, "its madness cast was declined");

        int Grown() => tourach.Counters.Count(CounterType.PlusOnePlusOne);
    }

    [Theory]
    [InlineData(4, 7, 0)]
    [InlineData(4, 1, 1)]
    [InlineData(1, 1, 1)]
    public async Task WistfulThinking_BotKeepsItsLibraryAndCanDeckItsOpponent(int ownCards, int foeCards, int expected)
    {
        using var game = Table(2);
        KeepInLibrary(game.Alice, ownCards);
        KeepInLibrary(game.Bob, foeCards);
        var card = game.Place(game.Alice, WistfulThinking, ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, BotSeat.ConfigFor("Default", seed: 3, "heuristic")));

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        ((StackSpell)game.Services.Stack.Top!).ChosenTargets.Should().Equal(game.Players[expected]);
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeFalse();
        game.Bob.HasLost.Should().Be(expected == 1);

        void KeepInLibrary(Player player, int count)
        {
            foreach (var extra in player.Zones.Library.GetCards().Skip(count).ToArray())
                game.Services.Zones.MoveCard(extra, ZoneType.Library, ZoneType.Exile, player);
        }
    }

    private static TestGame Table(int seats, string[]? library = null)
    {
        var deck = library ?? Deck;
        var game = new TestGame(alice: new(Deck: deck), bob: new(Deck: deck),
            carol: seats > 2 ? new(Deck: deck) : null, dave: seats > 3 ? new(Deck: deck) : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static Task Cast(TestGame game, Player caster, Player target) =>
        ScenarioKit.Cast(game, caster, WistfulThinking, "2U", target);

    private static string[] In(Player player, ZoneType zone) =>
        [.. player.Zones.GetZone(zone).GetCards().Select(c => c.Name)];
}
