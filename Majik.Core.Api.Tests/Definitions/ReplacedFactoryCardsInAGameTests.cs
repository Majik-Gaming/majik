using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// Cards whose hand-written factory <c>replace-factories</c> replaced, in real games: what their old factory tests
/// showed about the engine, and that "you" is the player who controls the ability even when the card is another
/// player's and has left (CR 109.5, 602.2a, 113.7a).
/// </summary>
public sealed class ReplacedFactoryCardsInAGameTests
{
    private const string Pool = "{W}{W}{B}{B}{G}{G}{R}{R}{U}{U}";

    // A game in which Bob has taken Alice's permanent and may act with it.
    private static (TestGame Game, Card Source) Stolen(string card)
    {
        var game = new TestGame();
        var source = game.Place(game.Alice, card);
        var permanent = (Permanent)source;
        permanent.ChangeController(game.Bob);
        permanent.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, Pool);
        return (game, source);
    }

    private static ActivatedAbility Ability(Card card) =>
        card.Abilities.OfType<ActivatedAbility>().First(a => !a.Costs.Any(c => c.Description.Contains("Discard", StringComparison.OrdinalIgnoreCase)));

    private static async Task ActivateAndResolve(TestGame game, Player player, Card source, params object[] targets)
    {
        (await game.ActivateAsync(player, Ability(source), targets)).Should().BeTrue();
        await game.ResolveAsync();
    }

    // The source leaves while its ability is on the stack (CR 113.7a, 608.2h).
    private static async Task ActivateThenLoseTheSource(TestGame game, Player player, Card source)
    {
        (await game.ActivateAsync(player, Ability(source))).Should().BeTrue();
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
    }

    private static int Counters(Card card) => ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne);

    private static IReadOnlyCollection<string> Keywords(TestGame game, Card card) =>
        game.Services.Effects.Compute((Permanent)card).Keywords;

    [Theory]
    [InlineData("Bountiful Landscape", "Island")]
    [InlineData("Twisted Landscape", "Swamp")]
    public async Task AStolenLandscape_PutsItsControllersBasicOntoTheBattlefieldTapped(string card, string basic)
    {
        var (game, source) = Stolen(card);
        using var disposing = game;
        var mine = game.Place(game.Alice, basic, ZoneType.Library);
        var theirs = game.Place(game.Bob, basic, ZoneType.Library);

        await ActivateAndResolve(game, game.Bob, source);

        theirs.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)theirs).Controller.Should().BeSameAs(game.Bob);
        ((Permanent)theirs).IsTapped.Should().BeTrue();
        mine.Zone.Should().Be(ZoneType.Library);
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Renegade Map")]
    [InlineData("Traveler's Amulet")]
    public async Task AStolenMap_SearchesItsControllersLibrary_AndRevealsTheCard(string card)
    {
        var (game, source) = Stolen(card);
        using var disposing = game;
        var mine = game.Place(game.Alice, "Forest", ZoneType.Library);
        var theirs = game.Place(game.Bob, "Forest", ZoneType.Library);
        var revealed = game.Record<CardRevealedEvent>();

        await ActivateAndResolve(game, game.Bob, source);

        theirs.Zone.Should().Be(ZoneType.Hand);
        mine.Zone.Should().Be(ZoneType.Library);
        revealed.Should().ContainSingle("the card is revealed (CR 701.19b)");
    }

    [Theory]
    [InlineData("Renegade Map")]
    [InlineData("Traveler's Amulet")]
    public async Task AMap_WithNoBasicLand_IsStillSacrificed_AndMovesNothing(string card)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, card);
        var nonbasic = game.Place(game.Alice, "Stomping Ground", ZoneType.Library);
        game.AddMana(game.Alice, Pool);

        await ActivateAndResolve(game, game.Alice, source);

        nonbasic.Zone.Should().Be(ZoneType.Library);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task TwistedLandscape_FetchesNeitherAnotherBasicNorANonbasic()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Twisted Landscape");
        var plains = game.Place(game.Alice, "Plains", ZoneType.Library);
        var dual = game.Place(game.Alice, "Stomping Ground", ZoneType.Library);

        await ActivateAndResolve(game, game.Alice, source);

        plains.Zone.Should().Be(ZoneType.Library);
        dual.Zone.Should().Be(ZoneType.Library);
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task TwistedLandscape_Cycled_DrawsAndSaysSo()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Twisted Landscape", ZoneType.Hand);
        var top = game.Place(game.Alice, "Lightning Bolt", ZoneType.Library);
        game.AddMana(game.Alice, "{B}{R}{G}");
        var cycled = game.Record<CardCycledEvent>();

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Costs.Any(c => c.Description.Contains("Discard", StringComparison.OrdinalIgnoreCase))))).Should().BeTrue();
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Graveyard);
        top.Zone.Should().Be(ZoneType.Hand);
        cycled.Should().ContainSingle().Which.Card.Should().BeSameAs(source);
    }

    [Fact]
    public async Task AStolenTinkersTote_GivesItsControllerTheLife()
    {
        var (game, source) = Stolen("Tinker's Tote");
        using var disposing = game;

        await ActivateAndResolve(game, game.Bob, source);

        game.Bob.LifeTotal.Should().Be(23);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task AStolenSelflessSpirit_MakesItsControllersCreaturesIndestructible()
    {
        var (game, source) = Stolen("Selfless Spirit");
        using var disposing = game;
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Bob, "Grizzly Bears");

        await ActivateAndResolve(game, game.Bob, source);

        Keywords(game, theirs).Should().Contain("Indestructible");
        Keywords(game, mine).Should().NotContain("Indestructible");
    }

    [Fact]
    public async Task AStolenCaveOfTemptation_PutsTwoCountersOnAnyCreature_OnlyAsASorcery()
    {
        var (game, source) = Stolen("Cave of Temptation");
        using var disposing = game;
        var first = game.Place(game.Alice, "Grizzly Bears");
        var mine = game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        (await game.ActivateAsync(game.Bob, Ability(source), mine)).Should().BeFalse("it is activated only as a sorcery (CR 307.5)");
        Counters(mine).Should().Be(0);

        game.SetTurn(game.Bob);
        await ActivateAndResolve(game, game.Bob, source, mine);

        Counters(mine).Should().Be(2);
        Counters(first).Should().Be(0, "only the chosen target gets counters");
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Gavony Township", "Grizzly Bears")]
    [InlineData("Steel Overseer", "Ornithopter")]
    public async Task AStolenSourceThatHasLeft_PutsCountersOnItsActivatorsCreatures(string card, string creature)
    {
        var (game, source) = Stolen(card);
        using var disposing = game;
        var mine = game.Place(game.Alice, creature);
        var theirs = game.Place(game.Bob, creature);

        await ActivateThenLoseTheSource(game, game.Bob, source);

        Counters(theirs).Should().Be(1);
        Counters(mine).Should().Be(0);
    }

    [Theory]
    [InlineData("Gavony Township", "Grizzly Bears")]
    [InlineData("Steel Overseer", "Ornithopter")]
    public async Task HardenedScales_AddsACounterToEachCreature(string card, string creature)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, card);
        (source as Permanent)!.ClearSummoningSickness();
        game.Place(game.Alice, "Hardened Scales");
        var first = game.Place(game.Alice, creature);
        var second = game.Place(game.Alice, creature);
        var other = game.Place(game.Bob, creature);
        game.AddMana(game.Alice, Pool);

        await ActivateAndResolve(game, game.Alice, source);

        Counters(first).Should().Be(2);
        Counters(second).Should().Be(2);
        Counters(other).Should().Be(0);
    }

    [Fact]
    public async Task SteelOverseer_PumpsItself_AndNoCreatureThatIsNoArtifact()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Steel Overseer");
        ((Permanent)source).ClearSummoningSickness();
        var bears = game.Place(game.Alice, "Grizzly Bears");

        await ActivateAndResolve(game, game.Alice, source);

        Counters(source).Should().Be(1);
        Counters(bears).Should().Be(0);
    }

    [Fact]
    public async Task AStolenVaultThatHasLeft_GivesItsActivatorsCreaturesDeathtouchAndLifelink()
    {
        var (game, source) = Stolen("Vault of the Archangel");
        using var disposing = game;
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Bob, "Grizzly Bears");

        await ActivateThenLoseTheSource(game, game.Bob, source);

        Keywords(game, theirs).Should().Contain(["Deathtouch", "Lifelink"]);
        Keywords(game, mine).Should().NotContain("Deathtouch").And.NotContain("Lifelink");
    }
}
