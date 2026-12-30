using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Other ways into play, prices at the edge and mana split over spells, for the cards whose lines read a land's
/// entry or a turn's facts.</summary>
public sealed class LandAndTurnFactEdgesInAGameTests
{
    private static readonly string[] Library = [.. Enumerable.Repeat("Wastes", 20)];

    private static TestGame Game() => new(new TestSeat(Deck: Library), new TestSeat(Deck: Library));

    private static int Tokens(TestGame game, string name) =>
        game.Alice.Zones.Battlefield.GetCards().Count(card => card is Permanent { IsToken: true } token && token.Name == name);

    private static bool HasHaste(ICard card) => CombatAbilities.HasKeyword((Permanent)card, "Haste");

    // CR 614.12, 603.6a: what counts is how the land came in, whichever effect put it there.
    [Theory]
    [InlineData("played", 2, 1)]
    [InlineData("played", 4, 1)]
    [InlineData("searched", 2, 1)]
    [InlineData("searched", 4, 1)]
    [InlineData("returned", 2, 1)]
    [InlineData("tapped by an opponent's rule", 2, 0)]
    [InlineData("untapped by its controller's rule", 2, 1)]
    [InlineData("untapped after it entered", 2, 0)]
    public async Task GingerbreadCabin_MakesFoodOnlyWhenItEnteredUntapped(string way, int seats, int food)
    {
        const string name = "Gingerbread Cabin";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = Game();
        game.SetTurn(game.Alice);
        if (!way.StartsWith("untapped", StringComparison.Ordinal))
            for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest");
        switch (way)
        {
            case "played":
                Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(game.Place(game.Alice, name, ZoneType.Hand))));
                break;
            case "searched":
                var found = game.Place(game.Alice, name, ZoneType.Library);
                game.Script(game.Alice).QueueLibraryPick(_ => found);
                Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Crop Rotation", ZoneType.Hand)));
                break;
            case "returned":
                var land = game.Place(game.Alice, name);
                game.Script(game.Alice).QueueTargets([land]);
                game.Enter(game.Alice, "Flickerwisp");
                await game.ResolveAsync();
                Assert.Equal(ZoneType.Exile, land.Zone);
                await game.BeginStepAsync(StepStateType.End);
                break;
            case "tapped by an opponent's rule":
                game.Place(game.Bob, "Archon of Emeria");
                Assert.True(((Permanent)game.Enter(game.Alice, name)).IsTapped);
                break;
            case "untapped by its controller's rule":
                game.Place(game.Alice, "Spelunking");
                Assert.False(((Permanent)game.Enter(game.Alice, name)).IsTapped);
                break;
            case "untapped after it entered":
                game.Place(game.Alice, "Amulet of Vigor");
                var late = (Permanent)game.Enter(game.Alice, name);
                Assert.True(late.IsTapped);
                await game.ResolveAsync();
                Assert.False(late.IsTapped);
                break;
        }

        await game.ResolveAsync();
        Assert.Equal(food, Tokens(game, "Food Token"));
    }

    // CR 603.6a: lands that enter together each trigger the Field, the Field itself included.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FieldOfTheDead_SeesEveryLandThatEntersWithIt(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = Game();
        foreach (var name in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" }) game.Place(game.Alice, name);
        var lands = new[] { "Field of the Dead", "Wastes" }.Select(name => (Card)game.Place(game.Alice, name, ZoneType.Hand));
        await ZoneService.PutOntoBattlefieldAsync([.. lands.Select(land => new ZoneMove(land, ZoneType.Battlefield, game.Alice))],
            ResolutionContext.For(game.Alice, null, null, chosenTargets: null), game.Services.Zones);
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(game, "Zombie Token"));
    }

    // CR 106.6: the rider goes with each mana, so two creature spells paid with one each both get haste.
    [Fact]
    public async Task ArenaOfGlory_GivesHasteForEitherMana()
    {
        using var game = Game();
        var arena = (Permanent)game.Place(game.Alice, "Arena of Glory");
        game.AddMana(game.Alice, "R");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(arena,
            arena.Abilities.OfType<IManaAbility>().Single(ability => ability.ManaGenerated.TotalValue == 2))));
        for (var i = 0; i < 2; i++)
        {
            var raiders = game.Place(game.Alice, "Mons's Goblin Raiders", ZoneType.Hand);
            Assert.True(await game.CastAsync(game.Alice, raiders));
            await game.ResolveAsync();
            Assert.True(HasHaste(raiders));
        }

        Assert.Equal(0, game.Alice.ManaPool.Total);
    }

    // CR 119.4: a player may pay exactly the life they have, and not more; a refused price takes no mana.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    public async Task Greed_TakesLifeUpToTheLastPoint(int life, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Life: life, Deck: Library), new TestSeat(Deck: Library));
        game.SetTurn(game.Alice);
        var greed = (Permanent)game.Place(game.Alice, "Greed");
        var swamp = (Permanent)game.Place(game.Alice, "Swamp");
        var hand = game.Alice.Zones.Hand.Count;
        var paid = await game.ActivateAsync(game.Alice, Assert.Single(greed.Abilities.OfType<ActivatedAbility>()));
        Assert.Equal(life >= 2, paid);
        Assert.Equal(paid, swamp.IsTapped);
        Assert.Equal(paid ? life - 2 : life, game.Alice.LifeTotal);
        await game.ResolveAsync();
        Assert.Equal(life == 2, game.Alice.HasLost);
        if (life != 2) Assert.Equal(paid ? hand + 1 : hand, game.Alice.Zones.Hand.Count);
    }

    // CR 119.4: life paid is life lost, so the enchantment's own price meets its end step condition. A copied game keeps it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LunarConvocation_CountsTheLifePaidForIt(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = Game();
        game.SetTurn(game.Alice);
        var convocation = (Permanent)game.Place(game.Alice, "Lunar Convocation");
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Swamp");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(convocation.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        game.Alice.GainLife(2);
        var copied = GameStateCloner.Clone(game.Players).Players[0];
        Assert.Equal((2, 2), (copied.LifeLostThisTurn, copied.LifeGainedThisTurn));
        await game.BeginStepAsync(StepStateType.End);
        Assert.All(game.Players.Where(player => player != game.Alice), player => Assert.Equal(19, player.LifeTotal));
        Assert.Equal(1, Tokens(game, "Bat Token"));
    }

    // CR 608.2b: with its only target gone the ability does nothing, so no card is drawn. The price stays paid.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Yawgmoth_DrawsNothingWhenItsTargetIsGone(bool leaves)
    {
        using var game = Game();
        game.SetTurn(game.Alice);
        var yawgmoth = (Permanent)game.Place(game.Alice, "Yawgmoth, Thran Physician");
        game.Place(game.Alice, "Memnite");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var hand = game.Alice.Zones.Hand.Count;
        Assert.True(await game.ActivateAsync(game.Alice,
            yawgmoth.Abilities.OfType<ActivatedAbility>().Single(ability => ability.TargetRequests.Count > 0), bears));
        if (leaves) game.Leave(bears, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(19, game.Alice.LifeTotal);
        Assert.Equal(leaves ? hand : hand + 1, game.Alice.Zones.Hand.Count);
        if (!leaves) Assert.Equal(1, bears.Counters.Count(CounterType.MinusOneMinusOne));
    }
}
