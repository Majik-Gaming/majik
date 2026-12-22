using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the taken permanent did by an ability stops for every player, and starts again for its owner.</summary>
public sealed partial class OpportunisticDragonInAGameTests
{
    [Theory]
    [InlineData("Crucible of Worlds", "Forest", ZoneType.Graveyard)]
    [InlineData("Augur of Autumn", "Forest", ZoneType.Library)]
    [InlineData("Mystic Forge", "Sol Ring", ZoneType.Library)]
    [InlineData("Bolas's Citadel", "Grizzly Bears", ZoneType.Library)]
    public async Task ATakenPlayPermissionIsNobodysUntilTheDragonLeaves(string name, string card, ZoneType zone)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)await game.EnterAsync(game.Bob, name);
        var cards = game.Players.ToDictionary(player => player, player => game.Place(player, card, zone));
        AssertOnly(game.Bob);

        var dragon = await Taking(game, game.Alice, source);
        Assert.Same(game.Alice, source.Controller);
        AssertOnly(null);

        game.Leave(dragon, ZoneType.Graveyard);
        AssertOnly(game.Bob);

        void AssertOnly(Player? permitted)
        {
            foreach (var player in game.Players)
            {
                game.SetTurn(player);
                using var scope = game.Game.EnterScope();
                var context = game.Context(player);
                var offered = PlayPermissions.Lands(player, game.Players, context.ActivePlayer).Contains(cards[player])
                    || PlayPermissions.Casts(player, game.Players, context.ActivePlayer, context.TurnNumber)
                        .Any(cast => ReferenceEquals(cast.Card, cards[player]));
                Assert.Equal(ReferenceEquals(player, permitted), offered);
                if (zone == ZoneType.Library)
                    Assert.Equal(ReferenceEquals(player, permitted) ? LibraryTopVisibility.Controller : LibraryTopVisibility.Hidden,
                        LibraryTopPlayPermissions.VisibilityOfTop(player));
            }
        }
    }

    [Fact]
    public async Task ATakenLanternRevealsNoLibraryUntilTheDragonLeaves()
    {
        using var game = new TestGame(carol: new());
        foreach (var player in game.Players) game.Place(player, "Forest", ZoneType.Library);
        var lantern = (Permanent)await game.EnterAsync(game.Bob, "Lantern of Insight");
        AssertRevealed(true);

        var dragon = await Taking(game, game.Alice, lantern);
        AssertRevealed(false);

        game.Leave(dragon, ZoneType.Graveyard);
        AssertRevealed(true);

        void AssertRevealed(bool revealed)
        {
            using var scope = game.Game.EnterScope();
            Assert.All(game.Players, player => Assert.Equal(revealed,
                LibraryTopPlayPermissions.VisibilityOfTop(player) == LibraryTopVisibility.Public));
        }
    }

    [Fact]
    public async Task ATakenEquipmentStaysAttachedAndGivesNothing()
    {
        using var game = new TestGame();
        var bears = (Creature)Put(game, game.Bob, Bears);
        var axe = Put(game, game.Bob, "Bonesplitter");
        using (game.Game.EnterScope()) axe.AttachTo(bears);
        Assert.Equal(4, bears.Power);

        var dragon = await Taking(game, game.Alice, axe);
        Assert.Same(bears, axe.AttachedTo);
        Assert.Equal(2, bears.Power);

        game.Leave(dragon, ZoneType.Graveyard);
        Assert.Same(bears, axe.AttachedTo);
        Assert.Equal(4, bears.Power);
    }

    /// <summary>CR 603.10a, 613.1f: it had no ability as it died, with the Dragon or alone.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATakenCreatureThatDiesHasNoDiesAbility(bool together)
    {
        using var game = new TestGame();
        var traveler = Put(game, game.Bob, "Doomed Traveler");
        var dragon = await Taking(game, game.Alice, traveler);

        if (together)
        {
            using (game.Game.EnterScope()) { traveler.MarkDamage(1); dragon.MarkDamage(3); }
            game.CheckStateBasedActions();
            Assert.Equal(ZoneType.Graveyard, dragon.Zone);
        }
        else game.Leave(traveler, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, traveler.Zone);
        Assert.DoesNotContain(game.Players.SelectMany(player => player.Zones.Battlefield.GetCards()), card => card.Name == "Spirit");
    }

    /// <summary>CR 800.4a: the control effect of a player who leaves ends; the Dragon another player took remains, and so
    /// does the rest.</summary>
    [Fact]
    public async Task WhenOnlyTheChooserLeavesTheOwnerHasItBackWithoutItsAbilities()
    {
        using var game = Seats(4);
        var (chooser, thief) = (game.Players[3], game.Carol);
        var ace = Put(game, game.Bob, Ace);
        // The Dragon is the thief's own card, under the chooser's control as it entered.
        var dragon = (Permanent)game.Place(thief, Dragon, ZoneType.Exile);
        game.Script(chooser).QueueTargets([ace]);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(dragon, ZoneType.Exile, ZoneType.Battlefield, chooser);
        await game.ResolveAsync();
        Taken(game, ace, chooser);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(dragon, thief));

        Concede(game, chooser);

        Assert.Same(thief, dragon.Controller);
        Taken(game, ace, game.Bob);
        game.Leave(dragon, ZoneType.Graveyard);
        Freed(game, ace, game.Bob);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheBotTakesAnOpponentsPermanent(int seats)
    {
        using var game = seats == 4 ? Seats(4) : new TestGame();
        var mine = Put(game, game.Alice, Stone);
        var ace = Put(game, game.Bob, Ace);
        var bigger = Put(game, game.Players[^1], "Champion of the Parish");
        using (game.Game.EnterScope()) bigger.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 5);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false)));

        await game.EnterAsync(game.Alice, Dragon);
        await game.ResolveAsync();

        Assert.Same(game.Alice, mine.Controller);
        Taken(game, bigger, game.Alice);
        Assert.Same(game.Bob, ace.Controller);
    }

    [Fact]
    public async Task ATakenAttackerLeavesCombat()
    {
        using var game = new TestGame();
        var ace = Put(game, game.Bob, Ace);
        game.SetTurn(game.Bob, Majik.Core.StateMachine.StepStateType.DeclareAttackers);
        CombatState combat;
        using (game.Game.EnterScope()) combat = LiveAttack.Begin(game.Bob);
        combat.PutAttacking(ace, AttackTarget.Player(game.Alice));

        Assert.True(combat.IsAttacking(ace));
        await Taking(game, game.Alice, ace);

        Assert.False(combat.IsAttacking(ace));
    }
}
