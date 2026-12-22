using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The corners of a group's granted tap mana: who has a creature type, a source that loses its abilities, and
/// payments that mix the granted creatures with other sources (CR 605.1a, 605.3a, 611.3a, 613.1f, 702.51a, 702.73a).</summary>
public sealed class GroupTapManaCornersInAGameTests(ITestOutputHelper output)
{
    private const string Badger = "Brightcap Badger // Fungus Frolic";

    [Fact]
    public void AChangelingHasIt_AndTheGrantStopsWhileItsSourceHasLostItsAbilities()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var badger = (Permanent)game.Place(you, Badger);
        var changeling = (Permanent)game.Place(you, "Game-Trail Changeling");
        Green(game, changeling).Should().Be(1, "CR 702.73a: it is a Fungus and a Saproling");

        var loses = AbilityEffects.LoseAll(badger);
        game.Services.Effects.Register(loses);
        Green(game, changeling).Should().Be(0, "CR 613.1f: the source has no ability to grant it");
        game.Services.Effects.Unregister(loses);
        Green(game, changeling).Should().Be(1);
    }

    [Fact]
    public void ABearerThatLosesItsAbilitiesAfterTheGrantHasNone_AndOneGrantedLaterHasIt()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Badger);
        var saproling = BrightcapBadgerInAGameTests.Saproling(game, you);
        game.Services.Effects.Register(AbilityEffects.LoseAll(saproling));
        Green(game, saproling).Should().Be(0, "CR 613.7: the later effect takes the granted ability");

        game.Place(you, Badger);
        Green(game, saproling).Should().Be(1, "CR 613.7: the second grant is newer than the loss");
    }

    [Fact]
    public async Task CitanulHierophantsGivesItToItself_AndToItsControllersCreaturesOnly()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var hierophants = (Permanent)game.Place(you, "Citanul Hierophants");
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        hierophants.ClearSummoningSickness();
        bear.ClearSummoningSickness();
        Green(game, theirs).Should().Be(0);

        (await game.CastAsync(you, Spell(game, "{G}{G}"))).Should().BeTrue();

        hierophants.IsTapped.Should().BeTrue();
        bear.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 605.3a. The searches stay bounded with every other kind of source beside the granted creatures.</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(60)]
    public async Task AMixedBoardKeepsTheSearchesBounded(int saprolings)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Badger);
        game.Place(you, Badger);
        game.Place(you, "Citanul Hierophants");
        foreach (var name in new[] { "Forest", "Island", "Plains", "Llanowar Elves", "Birds of Paradise", "Sol Ring" })
            ((Permanent)game.Place(you, name)).ClearSummoningSickness();
        for (var i = 0; i < 4; i++) TokenFactory.CreateTreasure(you, game.Services.Zones);
        var tokens = Enumerable.Range(0, saprolings).Select(_ => BrightcapBadgerInAGameTests.Saproling(game, you)).ToList();
        for (var i = 0; i < saprolings; i++)
        {
            if (i % 5 == 0) tokens[i].Tap();
            if (i % 5 != 1) tokens[i].ClearSummoningSickness();
        }
        var ready = tokens.Count(token => !token.IsTapped && !token.HasSummoningSickness);
        // Three lands, two creatures, Sol Ring's two, four Treasures, and the three granters, which are creatures.
        var most = ready + 3 + 2 + 2 + 4 + 3;
        var all = Spell(game, $"{{{most - 3}}}{{W}}{{U}}{{B}}");
        // The automatic payment never sacrifices a Treasure: the player names it.
        var taps = Spell(game, $"{{{most - 4 - 3}}}{{W}}{{U}}{{B}}");
        var over = Spell(game, $"{{{most + 1}}}");
        var colours = Spell(game, "{W}{W}{U}{U}{B}{B}{R}{R}");
        var wurm = game.Place(you, "Siege Wurm", ZoneType.Hand);

        ManaPaymentResolver.ResetSearchStates();
        var legal = PriorityLegalActions.Build(game.Context(you), game.Services.Effects).CastableCardIds;
        Measure("offer");
        legal.Should().Contain([all.InstanceId, taps.InstanceId, wurm.InstanceId]).And.NotContain([over.InstanceId, colours.InstanceId]);

        ManaPaymentResolver.ResetSearchStates();
        (await game.CastAsync(you, taps)).Should().BeTrue();
        Measure("cast with every source that taps");
        tokens.Where(token => !token.HasSummoningSickness).Should().OnlyContain(token => token.IsTapped);
        tokens.Where(token => token.HasSummoningSickness && tokens.IndexOf(token) % 5 == 1).Should()
            .OnlyContain(token => !token.IsTapped, "CR 302.6");

        void Measure(string what)
        {
            output.WriteLine($"{saprolings} Saprolings, {what}: {ManaPaymentResolver.SearchStatesTotal} states");
            ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(40_000, what);
        }
    }

    private static int Green(TestGame game, Permanent source) => Payment.AbilitiesOf(source, game.Services.Effects)
        .Count(ability => ability.ManaGenerated == ManaCost.Parse("{G}"));

    private static Card Spell(TestGame game, string cost)
    {
        var spell = new Artifact("Grant payment", cost);
        spell.SetController(game.Alice);
        return game.Place(game.Alice, (Card)spell, ZoneType.Hand);
    }
}
