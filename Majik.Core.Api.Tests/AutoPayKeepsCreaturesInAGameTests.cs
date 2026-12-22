using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 601.2g, 508.1a, 509.1a — automatic payment leaves creatures untapped when other sources pay, and among
/// creatures taps first those that could not attack or block anyway.
/// </summary>
public sealed class AutoPayKeepsCreaturesInAGameTests
{
    private const string Brightcap = "Brightcap Badger // Fungus Frolic";

    private static TestGame Table(int seats) =>
        seats switch { 2 => new TestGame(), 3 => new TestGame(carol: new()), _ => new TestGame(carol: new(), dave: new()) };

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static async Task Cast(TestGame game, Player player, string name)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        (await game.CastAsync(player, card)).Should().BeTrue();
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public async Task ALandPaysBeforeAManaCreature_WhicheverEnteredFirst(int seats, bool elvesFirst)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Permanent elves = null!, forest = null!;
        if (elvesFirst) elves = Ready(game, you, "Llanowar Elves");
        forest = (Permanent)game.Place(you, "Forest");
        elves ??= Ready(game, you, "Llanowar Elves");
        game.SetTurn(you);

        await Cast(game, you, "Llanowar Elves");

        forest.IsTapped.Should().BeTrue();
        elves.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task BrightcapFungiPlacedBeforeTheForests_StayUntapped()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Brightcap);
        var fungi = new[] { Ready(game, you, "Spore Crawler"), Ready(game, you, "Spore Crawler") };
        var forests = new[] { (Permanent)game.Place(you, "Forest"), (Permanent)game.Place(you, "Forest") };
        game.SetTurn(you);

        await Cast(game, you, "Grizzly Bears");

        fungi.Should().OnlyContain(fungus => !fungus.IsTapped);
        forests.Should().OnlyContain(forest => forest.IsTapped);
    }

    [Fact]
    public async Task ACostTheLandsCannotPayAloneStillTapsTheCreature()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var elves = Ready(game, you, "Llanowar Elves");
        var forest = (Permanent)game.Place(you, "Forest");
        game.SetTurn(you);

        await Cast(game, you, "Grizzly Bears");

        elves.IsTapped.Should().BeTrue();
        forest.IsTapped.Should().BeTrue();
    }

    // Today the Myr's colorless pays the generic symbol when it entered first, and the Forest keeps {G}.
    [Fact]
    public async Task AColorlessCreaturePaysGenericRatherThanTheOnlyGreenSource()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var myr = Ready(game, you, "Palladium Myr");
        var forest = (Permanent)game.Place(you, "Forest");
        game.SetTurn(you);

        await Cast(game, you, "Sol Ring");

        myr.IsTapped.Should().BeTrue();
        forest.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADefenderIsTappedBeforeACreatureThatCanAttack(bool defenderFirst)
    {
        using var game = new TestGame();
        var you = game.Alice;
        Permanent wall = null!, elves;
        if (defenderFirst) wall = Ready(game, you, "Overgrown Battlement");
        elves = Ready(game, you, "Llanowar Elves");
        wall ??= Ready(game, you, "Overgrown Battlement");
        game.SetTurn(you);

        await Cast(game, you, "Llanowar Elves");

        wall.IsTapped.Should().BeTrue();
        elves.IsTapped.Should().BeFalse();
    }

    // Fewest sources would tap the one creature that makes two; two lands pay instead.
    [Fact]
    public async Task TwoLandsPayRatherThanACreatureThatMakesTwo()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var myr = Ready(game, you, "Palladium Myr");
        var wastes = new[] { (Permanent)game.Place(you, "Wastes"), (Permanent)game.Place(you, "Wastes") };
        game.SetTurn(you);

        await Cast(game, you, "Mind Stone");

        myr.IsTapped.Should().BeFalse();
        wastes.Should().OnlyContain(land => land.IsTapped);
    }

    // What stays untapped makes as much mana: {1} from a Sol Ring would leave one mana where the Elves leave two.
    [Fact]
    public async Task ASourceThatMakesMoreManaIsNotTappedToKeepACreature()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var elves = Ready(game, you, "Llanowar Elves");
        var ring = (Permanent)game.Place(you, "Sol Ring");
        game.SetTurn(you);

        await Cast(game, you, "Relic of Progenitus");

        elves.IsTapped.Should().BeTrue();
        ring.IsTapped.Should().BeFalse();
        await game.ResolveAsync();
        await Cast(game, you, "Mind Stone");
        ring.IsTapped.Should().BeTrue();
    }

    // The Forest replaces the Elves although two better sources entered before it.
    [Fact]
    public async Task TheLandThatGivesUpNothingPays_WhicheverEnteredFirst()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var elves = Ready(game, you, "Llanowar Elves");
        var others = new[] { (Permanent)game.Place(you, "Sol Ring"), (Permanent)game.Place(you, "Taiga"), (Permanent)game.Place(you, "Mountain") };
        var forest = (Permanent)game.Place(you, "Forest");
        game.SetTurn(you);

        await Cast(game, you, "Pithing Needle");

        forest.IsTapped.Should().BeTrue();
        elves.IsTapped.Should().BeFalse();
        others.Should().OnlyContain(source => !source.IsTapped);
    }

    // CR 106.6 — mana only a creature spell may use is worth keeping too: the Elves make {G} alone.
    [Fact]
    public async Task ALandWithRestrictedColorsIsNotTappedToKeepACreature()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var elves = Ready(game, you, "Llanowar Elves");
        var ziggurat = (Permanent)game.Place(you, "Ancient Ziggurat");
        game.SetTurn(you);

        await Cast(game, you, "Llanowar Elves");

        elves.IsTapped.Should().BeTrue();
        ziggurat.IsTapped.Should().BeFalse();
    }

    // CR 107.4c, 107.4h — a source of {C} or {S} is kept while a card in hand needs it, and else pays like any land.
    [Theory]
    [InlineData("Wastes", "Thought-Knot Seer", true)]
    [InlineData("Wastes", "Grizzly Bears", false)]
    [InlineData("Snow-Covered Forest", "Icehide Golem", true)]
    [InlineData("Snow-Covered Forest", "Grizzly Bears", false)]
    public async Task ColorlessAndSnowManaIsKeptWhileAHandNeedsIt(string land, string held, bool keeps)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var elves = Ready(game, you, "Llanowar Elves");
        var source = (Permanent)game.Place(you, land);
        game.Place(you, held, ZoneType.Hand);
        game.SetTurn(you);

        await Cast(game, you, "Pithing Needle");

        source.IsTapped.Should().Be(!keeps);
        elves.IsTapped.Should().Be(keeps);
    }

    // CR 605.1b — Overabundance adds mana to a tapped land and deals damage for it.
    [Fact]
    public async Task ALandWhoseTapDealsDamageIsNotTappedToKeepACreature()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Enter(you, "Overabundance");
        // Each Battlement makes {G}{G}, as the Forest does with Overabundance.
        var walls = new[] { Ready(game, you, "Overgrown Battlement"), Ready(game, you, "Overgrown Battlement") };
        var forest = (Permanent)game.Place(you, "Forest");
        game.SetTurn(you);
        var life = you.LifeTotal;

        await Cast(game, you, "Grizzly Bears");

        you.LifeTotal.Should().Be(life);
        walls.Count(wall => wall.IsTapped).Should().Be(1);
        forest.IsTapped.Should().BeFalse();
    }

    // Each color is still made as often, but not two together: the creature stays tapped, so the lands pay a second cost.
    // {1}{G}: a Forest and a Mountain pay {R}{G} later, a Taiga and a Manakin do not.
    // {3}: a Gruul Turf and a Wastes pay {1}{R}{G}, Birds and a Palladium Myr do not.
    [Theory]
    [InlineData("Manakin;Taiga;Forest;Mountain", "Grizzly Bears", "Manakin;Taiga", "{R}{G}")]
    [InlineData("Birds of Paradise;Palladium Myr;Gruul Turf;Wastes", "Palladium Myr", "Birds of Paradise;Palladium Myr", "{1}{R}{G}")]
    public async Task LandsThatPayTwoColorsTogetherAreNotTappedToKeepACreature(string board, string spell, string tapped, string later)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var sources = board.Split(';').Select(name => Ready(game, you, name)).ToList();
        game.SetTurn(you);

        await Cast(game, you, spell);

        sources.Where(source => source.IsTapped).Select(source => source.Name).Should().Equal(tapped.Split(';'));
        PaymentContext.For(you).Search.CanAutoPay(you, ManaCost.Parse(later)).Should().BeTrue();
    }

    // CR 106.6 — the Halfling's mana makes a legendary spell uncounterable (#4384): keeping it untapped would lose that.
    [Fact]
    public async Task ACreatureWhoseManaAffectsTheSpellStillPays()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var halfling = Ready(game, you, "Delighted Halfling");
        game.Place(you, "Plains");
        var wastes = (Permanent)game.Place(you, "Wastes");
        game.SetTurn(you);

        await Cast(game, you, "Thalia, Guardian of Thraben");

        halfling.IsTapped.Should().BeTrue();
        wastes.IsTapped.Should().BeFalse();
    }

    // CR 601.2g — keeping a creature never costs a sacrifice the payment did not already make.
    [Fact]
    public void KeepingACreatureSacrificesNoTreasure()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var elves = Ready(game, you, "Llanowar Elves");
        Majik.Core.Tokens.TokenFactory.CreateTreasure(you, game.Services.Zones);
        game.SetTurn(you);

        var chosen = PaymentContext.For(you).Search.SelectSourcesAllowing(you, ManaCost.Parse("{G}"), BotManaPolicy.MadeToBeSpent);

        chosen.Should().Equal(elves);
    }

    // On an opponent's turn no creature of yours can attack, and it can still block: lands pay first.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnAnOpponentsTurn_TheLandStillPaysFirst(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var elves = Ready(game, you, "Llanowar Elves");
        var forest = (Permanent)game.Place(you, "Forest");
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);

        await Cast(game, you, "Giant Growth", elves);

        forest.IsTapped.Should().BeTrue();
        elves.IsTapped.Should().BeFalse();
    }

    private static async Task Cast(TestGame game, Player player, string name, object target)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        game.Script(player).QueueTargets([target]);
        (await game.CastAsync(player, card)).Should().BeTrue();
    }
}
