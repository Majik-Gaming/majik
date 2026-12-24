using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.EmblemGames;

namespace Majik.Core.Api.Tests;

/// <summary>CR 702.81, 601.2, 613.1f — what the emblems of Wrenn and Six and Koth of the Hammer give, beside
/// other ways to cast, other costs, other faces and other layer effects.</summary>
public class EmblemCombinationsInAGameTests
{
    private static async Task<TestGame> WithRetrace()
    {
        var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, "Wrenn and Six", -7);
        return game;
    }

    private static List<string> Ids(TestGame game, ICard card) =>
        Ways(game, game.Alice, card).Select(o => o.Id).ToList();

    private static CastOption Option(TestGame game, ICard card, string id)
    {
        using var scope = game.Game.EnterScope();
        return CastOptions.Candidates(game.Alice, game.Context(game.Alice)).Single(o => o.Card == card && o.Id == id);
    }

    private static Task<bool> Cast(TestGame game, CastOption option) =>
        game.ActAsync(game.Alice, new PriorityAction.CastSpell(option.Card, [],
            AlternativeCost: option.Alternative, AdditionalCosts: option.Additional));

    [Fact]
    public async Task ACardWithFlashback_IsCastEitherWay()
    {
        using var game = await WithRetrace();
        var looting = game.Place(game.Alice, "Faithless Looting", ZoneType.Graveyard);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.AddMana(game.Alice, "RRRR");
        Ids(game, looting).Should().ContainSingle("only the flashback without a land card").Which.Should().Contain("flashback");
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        Ids(game, looting).Should().HaveCount(2).And.Contain("graveyard-cost");

        (await Cast(game, Option(game, looting, "graveyard-cost"))).Should().BeTrue();
        await game.ResolveAsync();
        looting.Zone.Should().Be(ZoneType.Graveyard);
        (await Cast(game, Option(game, looting, Ids(game, looting).Single(i => i.Contains("flashback"))))).Should().BeTrue();
        await game.ResolveAsync();
        looting.Zone.Should().Be(ZoneType.Exile, "CR 702.34a");
    }

    [Fact]
    public async Task ASpellsOwnDiscard_NeedsAnotherCard()
    {
        using var game = await WithRetrace();
        var voice = game.Place(game.Alice, "Tormenting Voice", ZoneType.Graveyard);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.AddMana(game.Alice, "RR");
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        Ids(game, voice).Should().BeEmpty("one card can't pay both discards (CR 601.2h)");
        var other = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        Ids(game, voice).Should().ContainSingle();
        (await Cast(game, Option(game, voice, "graveyard-cost"))).Should().BeTrue();
        land.Zone.Should().Be(ZoneType.Graveyard);
        other.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task TheManaCostIsPaid_WithXAndIncreasesAndReductions()
    {
        using var game = await WithRetrace();
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        var thalia = game.Place(game.Bob, "Thalia, Guardian of Thraben");
        game.AddMana(game.Alice, "R");
        Ids(game, bolt).Should().BeEmpty("it costs {1} more");
        var electromancer = game.Place(game.Alice, "Goblin Electromancer");
        Ids(game, bolt).Should().ContainSingle("the increase is reduced away");
        game.Leave(thalia, ZoneType.Exile);
        game.Leave(electromancer, ZoneType.Exile);

        var blaze = game.Place(game.Alice, "Blaze", ZoneType.Graveyard);
        game.AddMana(game.Alice, "RRR");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueX(3);
        (await Cast(game, Option(game, blaze, "graveyard-cost"))).Should().BeTrue();
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(17);
        blaze.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task Faces_AreReadAsTheCardInTheGraveyard()
    {
        using var game = await WithRetrace();
        game.AddMana(game.Alice, "RRRRRRUUUUUUUGGGGWWWWBBBB");
        var fire = game.Place(game.Alice, "Fire // Ice", ZoneType.Graveyard);
        var smashing = game.Place(game.Alice, "Shatterskull Smashing", ZoneType.Graveyard);
        var sculptor = game.Place(game.Alice, "Torrent Sculptor", ZoneType.Graveyard);
        game.Place(game.Alice, "Shatterskull Smashing", ZoneType.Hand);
        Ids(game, fire).Should().BeEmpty("a card with a land back is no land card in the hand (CR 712.8a)");
        game.Place(game.Alice, "Forest", ZoneType.Hand);

        game.Place(game.Bob, "Grizzly Bears");
        Ids(game, fire).Should().HaveCount(2, "each half, not both fused: {0}", string.Join(",", Ids(game, fire)));
        Ids(game, smashing).Should().Equal("graveyard-cost");
        Ids(game, sculptor).Should().BeEmpty("a creature card (CR 712.8a): {0}", string.Join(",", Ids(game, sculptor)));
    }

    [Fact]
    public async Task AKickedSpell_PaysBoth_AndAForgedPriceIsRefused()
    {
        using var game = await WithRetrace();
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var chant = game.Place(game.Alice, "Orim's Chant", ZoneType.Graveyard);
        game.AddMana(game.Alice, "WW");
        Ids(game, chant).Should().BeEquivalentTo(["graveyard-cost", "graveyard-cost-kicked"]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(chant, [game.Bob],
            AlternativeCost: new GraveyardCastAlternativeCost("without the land", chant.ManaCostValue)))).Should().BeFalse();
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(chant, [game.Bob]))).Should().BeFalse();
        chant.Zone.Should().Be(ZoneType.Graveyard);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        (await Cast(game, Option(game, chant, "graveyard-cost-kicked"))).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("the mana cost and the kicker are paid");
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty("the land is discarded");
        await game.ResolveAsync();
        chant.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task AnotherPermission_LeavesTheChoice()
    {
        using var game = await WithRetrace();
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        game.AddMana(game.Alice, "R");
        bolt.GrantRuntimeGraveyardCast();
        Ids(game, bolt).Should().BeEquivalentTo(["graveyard", "graveyard-cost"],
            "the player says which permission they cast under, and may want the land discarded (CR 601.2b)");
    }

    [Fact]
    public async Task ACopyOfTheGame_HasItsOwnRetrace()
    {
        using var game = await WithRetrace();
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        var copy = GameStateCloner.Clone(game.Players);
        var alice = copy.PlayerMap[game.Alice];
        alice.Emblems.Single().Should().NotBeSameAs(game.Alice.Emblems.Single());
        alice.Emblems.Single().Controller.Should().BeSameAs(alice);
        using (alice.Game!.EnterScope())
        {
            Rules.PlayPermissions.Casts(alice, alice.Game.Players, alice, 1).Should().ContainSingle(w =>
                w.Card.InstanceId == bolt.InstanceId && w.Id == "graveyard-cost");
            alice.Game.Leave(alice, Game.LeaveReason.Conceded);
            Rules.PlayPermissions.Casts(alice, alice.Game.Players, alice, 1).Should().BeEmpty();
        }
        Ids(game, bolt).Should().ContainSingle("the live game keeps its emblem");
    }

    // ── Koth ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task AnAnimatedMountain_IsSummoningSick_AndAPlainOneIsNot()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, turn: 3);
        await Ultimate(game, game.Alice, "Koth of the Hammer", -5);
        var plain = await game.EnterAsync(game.Alice, "Mountain");
        var animated = (Permanent)await game.EnterAsync(game.Alice, "Mountain");
        game.Services.Effects.Register(TypeEffects.Animation(animated, [Cards.Types.CardSubtype.Elemental]));
        (await game.ActivateAsync(game.Alice, Pings(animated).Single(), game.Bob)).Should().BeFalse("CR 302.6");
        (await game.ActivateAsync(game.Alice, Pings(plain).Single(), game.Bob)).Should().BeTrue();
        game.Bob.LifeTotal.Should().Be(20, "it uses the stack: it is no mana ability (CR 605.1a)");
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task TheLandIsTheSource_NotAnythingRed()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, "Koth of the Hammer", -5);
        var mountain = game.Place(game.Alice, "Mountain");
        var knight = (Creature)game.Place(game.Bob, "Silver Knight");
        (await game.ActivateAsync(game.Alice, Pings(mountain).Single(), knight)).Should().BeTrue("a Mountain is colourless");
        game.Leave(mountain, ZoneType.Graveyard);
        await game.ResolveAsync();
        knight.Damage.Should().Be(1, "the ability is independent of its source (CR 113.7a)");
    }

    [Fact]
    public async Task ALandThatLosesItsAbilities_FollowsTimestamps()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var before = (Permanent)game.Place(game.Alice, "Mountain");
        game.Services.Effects.Register(AbilityEffects.LoseAll(before));
        await Ultimate(game, game.Alice, "Koth of the Hammer", -5);
        var after = (Permanent)game.Place(game.Alice, "Mountain");
        game.Services.Effects.Register(AbilityEffects.LoseAll(after));
        Pings(before).Should().ContainSingle("the emblem is the later effect (CR 613.7)");
        Pings(after).Should().BeEmpty();
    }

    [Fact]
    public async Task AStolenMountain_PingsForItsNewController()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, "Koth of the Hammer", -5);
        var theirs = (Permanent)game.Place(game.Bob, "Mountain");
        game.Services.Effects.Register(ControlEffects.Gain(theirs, game.Alice));
        Pings(theirs).Single().Controller.Should().BeSameAs(game.Alice);
        (await game.ActivateAsync(game.Bob, Pings(theirs).Single(), game.Alice)).Should().BeFalse();
        (await game.ActivateAsync(game.Alice, Pings(theirs).Single(), game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task TheSearchingBotCastsWithRetraceInTheLiveGame()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, "Wrenn and Six", -7);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        var lands = new[] { game.Place(game.Alice, "Forest", ZoneType.Hand), game.Place(game.Alice, "Forest", ZoneType.Hand) };
        var bears = game.Place(game.Bob, "Grizzly Bears");
        foreach (var player in game.Players)
            for (var i = 0; i < 5; i++) game.Place(player, "Forest", ZoneType.Library);
        game.SetAgent(game.Alice, new Bot.BotPlayerAgent(game.Alice, new Bot.BotConfig("BorosLandDestruction", RandomSeed: 1)));
        await game.RunTurnAsync(game.Alice);
        (game.Bob.LifeTotal < 20 || bears.Zone == ZoneType.Graveyard).Should().BeTrue("the bot cast Lightning Bolt");
        lands.Should().Contain(l => l.Zone == ZoneType.Graveyard, "a land card was the cost");
    }
}
