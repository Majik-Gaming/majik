using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Whirlwing Stormbrood // Dynamic Soar: the creature's flash permission reaches a sorcery inset and a Dragon creature
/// spell (CR 609.4, 715.3b), and the inset is a sorcery of its own that the creature's flash does not reach
/// (CR 117.1a). Two copies of the card: one on the battlefield grants, the other's inset is cast.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class WhirlwingStormbroodInAGameTests
{
    private const string Card = "Whirlwing Stormbrood // Dynamic Soar";

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task OnAnOpponentsTurn_ASecondCopysSoarIsCastOnlyWhileTheFirstIsOnTheBattlefield(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var second = (Card)game.Place(you, Card, ZoneType.Hand);
        var mine = (Permanent)game.Place(you, "Grizzly Bears");
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        game.AddMana(you, "3GG");

        (await CastSoar(game, you, second, mine)).Should().BeFalse("the front's flash does not reach the sorcery inset");
        second.Zone.Should().Be(ZoneType.Hand);
        var first = (Permanent)game.Place(you, Card);
        (await CastSoar(game, you, second, mine)).Should().BeTrue("the first Whirlwing permits sorcery spells");
        await game.ResolveAsync();

        mine.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
        second.Zone.Should().Be(ZoneType.Library, "the Omen is shuffled into its owner's library (CR 720.3d)");
        first.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ItsControllerCastsDragonsAndSorceriesAtInstantTiming_ButNotOtherCreaturesOrArtifacts(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var dragon = game.Place(you, "Brimstone Dragon", ZoneType.Hand);
        var sorcery = game.Place(you, "Rampant Growth", ZoneType.Hand);
        var bear = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var artifact = game.Place(you, "Mind Stone", ZoneType.Hand);
        game.SetTurn(game.Players[^1], StepStateType.Upkeep, turn: seats);
        game.AddMana(you, "9RRRRGGGG");
        foreach (var card in new[] { dragon, sorcery, bear, artifact })
            YevaInAGameTests.Offered(game, you, card).Should().BeFalse();

        game.Place(you, Card);

        YevaInAGameTests.Offered(game, you, dragon).Should().BeTrue();
        YevaInAGameTests.Offered(game, you, sorcery).Should().BeTrue();
        YevaInAGameTests.Offered(game, you, bear).Should().BeFalse();
        YevaInAGameTests.Offered(game, you, artifact).Should().BeFalse();
        (await game.CastAsync(you, bear)).Should().BeFalse();
        (await game.CastAsync(you, dragon)).Should().BeTrue();
        await game.ResolveAsync();
        dragon.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task TheCreatureItself_HasFlash_AndTheSoarDoesNot()
    {
        using var game = NewGame();
        var you = game.Alice;
        var held = (Card)game.Place(you, Card, ZoneType.Hand);
        var mine = (Permanent)game.Place(you, "Grizzly Bears");
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        game.AddMana(you, "9UUGG");

        (await CastSoar(game, you, held, mine)).Should().BeFalse();
        (await game.CastAsync(you, held)).Should().BeTrue();
        await game.ResolveAsync();
        held.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 109.5, 611.3a, 613.1b, 707.2: the permission follows the controller, a token copy grants its own, and the
    // permission ends with the ability.
    [Fact]
    public async Task ThePermissionFollowsTheController_AndACopyGrantsItsOwn()
    {
        using var game = NewGame(3);
        var original = (Permanent)game.Place(game.Alice, Card);
        var yours = (Card)game.Place(game.Alice, "Rampant Growth", ZoneType.Hand);
        var carols = (Card)game.Place(game.Carol, "Rampant Growth", ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        game.AddMana(game.Alice, "3G");
        game.AddMana(game.Carol, "3G");
        YevaInAGameTests.Offered(game, game.Alice, yours).Should().BeTrue();
        YevaInAGameTests.Offered(game, game.Carol, carols).Should().BeFalse();

        game.Services.Effects.Register(ControlEffects.Gain(original, game.Carol));
        YevaInAGameTests.Offered(game, game.Alice, yours).Should().BeFalse();
        YevaInAGameTests.Offered(game, game.Carol, carols).Should().BeTrue();

        TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones);
        YevaInAGameTests.Offered(game, game.Alice, yours).Should().BeTrue("the token copy grants to its controller");
        game.Leave(original, ZoneType.Graveyard);
        YevaInAGameTests.Offered(game, game.Carol, carols).Should().BeFalse();
        await Task.CompletedTask;
    }

    private static TestGame NewGame(int seats = 2)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null);
    }

    private static Task<bool> CastSoar(TestGame game, Player caster, Card card, Permanent target)
    {
        game.Script(caster).QueueTargets([target]);
        return game.ActAsync(caster, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new AdventureAlternativeCost(card.AdventureSpec!)));
    }
}
