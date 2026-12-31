using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Where a self-attaching permanent must stay, and what its triggers count (CR 301.5c, 603.3d, 603.4, 603.10a, 701.3b).</summary>
[WholeCards.OwnCardRows("each target filter with only an illegal creature in play: the Equipment enters and stays unattached")]
public sealed class AttachSourceBoundaryTests
{
    [Fact]
    public async Task ForebearsBladeThatDiesWithItsBearerTriggersAndStaysInTheGraveyard()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var bearer = Put(game, "Grizzly Bears");
        var other = Put(game, "Hill Giant");
        var blade = Put(game, "Forebear's Blade");
        blade.AttachTo(bearer);
        game.Script(game.Alice).OtherTargets = _ => [other];

        await Move(game, ZoneType.Graveyard, bearer, blade);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, blade.Zone);
        Assert.Empty(other.Attachments);
    }

    [Fact]
    public async Task ForebearsBladeFollowsOnlyTheCreatureItWasOn()
    {
        using var game = new TestGame();
        var first = Put(game, "Grizzly Bears");
        var second = Put(game, "Hill Giant");
        var foe = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var blade = Put(game, "Forebear's Blade");
        blade.AttachTo(first);
        blade.AttachTo(foe);
        game.Leave(first, ZoneType.Graveyard);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        // The bearer's controller doesn't matter; "you control" asks the Blade's controller.
        game.Script(game.Alice).OtherTargets = request => { Assert.Equal([second], request.LegalCandidates); return [second]; };
        game.Leave(foe, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Same(second, blade.AttachedTo);
        Assert.Equal(6, second.GetEffectivePower());

        game.Leave(second, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Null(blade.AttachedTo);
        Assert.True(blade.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEntrantThatCannotBeTheBearerAnyMoreIsNotOffered(bool blinked)
    {
        using var game = new TestGame();
        var old = Put(game, "Grizzly Bears");
        var rig = Put(game, "Stormrider Rig");
        rig.AttachTo(old);
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Hill Giant");
        Assert.True(await StackWaiting(game));
        if (blinked)
        {
            game.Leave(entrant, ZoneType.Exile);
            game.Place(game.Alice, entrant);
        }
        else
            entrant.AddAbility(new ProtectionAbility("artifacts"));
        await game.ResolveAsync();

        Assert.Same(old, rig.AttachedTo);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
    }

    [Fact]
    public async Task TheCreatureThatEnteredWithTheEquipmentCanTakeIt()
    {
        using var game = new TestGame();
        var rig = (Permanent)game.Place(game.Alice, "Stormrider Rig", ZoneType.Hand);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        await Move(game, ZoneType.Battlefield, bears, rig);
        await game.ResolveAsync();
        Assert.Same(bears, rig.AttachedTo);
    }

    [Fact]
    public async Task AnEquipmentThatIsACreatureCannotMove()
    {
        using var game = new TestGame();
        var club = Put(game, "Ronin Warclub");
        club.AttachTo(Put(game, "Grizzly Bears"));
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Hill Giant");
        Assert.True(await StackWaiting(game));
        game.Services.Effects.Register(TypeEffects.AddType(club, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(club, 3, 3));
        await game.ResolveAsync();

        Assert.Null(club.AttachedTo);
        Assert.Empty(entrant.Attachments);
        Assert.True(club.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData("Dwarven Mattock", "Grizzly Bears")]
    [InlineData("Pirate's Cutlass", "Grizzly Bears")]
    [InlineData("Mithril Coat", "Grizzly Bears")]
    [InlineData("Shining Armor", "Grizzly Bears")]
    [InlineData("Rosethorn Halberd", "Glory Seeker")]
    public async Task WithoutALegalTargetTheEquipmentStaysAlone(string name, string creature)
    {
        using var game = new TestGame();
        Put(game, creature);
        var equipment = (Permanent)await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        Assert.Null(equipment.AttachedTo);
        Assert.True(equipment.IsPresentOnBattlefield);
    }

    [Fact]
    public async Task CelebrationCountsATokenAndACreatureThatLeftButNoLands()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bears = Put(game, "Grizzly Bears");
        var garb = Put(game, "Bespoke Battlegarb");
        game.Script(game.Alice).OtherTargets = _ => [bears];
        game.Enter(game.Alice, "Forest");
        game.Enter(game.Alice, "Plains");
        game.Leave(game.Enter(game.Alice, "Savannah Lions"), ZoneType.Exile);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Null(garb.AttachedTo);

        using (game.Game.EnterScope())
            TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1), game.Alice, game.Services.Zones);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Same(bears, garb.AttachedTo);
    }

    [Fact]
    public async Task PickAxeBoostsWhoWearsItAsTheAbilityResolves()
    {
        using var game = new TestGame();
        var first = Put(game, "Grizzly Bears");
        var second = Put(game, "Grizzly Bears");
        var axe = Put(game, "Skyclave Pick-Axe");
        axe.AttachTo(first);
        game.Enter(game.Alice, "Forest");
        Assert.True(await StackWaiting(game));
        axe.AttachTo(second);
        await game.ResolveAsync();
        Assert.Equal((2, 4), (first.GetEffectivePower(), second.GetEffectivePower()));

        axe.Unattach();
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal((2, 4), (first.GetEffectivePower(), second.GetEffectivePower()));
    }

    [Fact]
    public async Task MantleOfTidesMovesInAnOpponentsTurn()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ["Island", "Island", "Island"]));
        game.SetTurn(game.Bob);
        var bears = Put(game, "Grizzly Bears");
        var mantle = Put(game, "Mantle of Tides");
        game.Script(game.Alice).OtherTargets = _ => [bears];
        foreach (var bearer in new[] { null, bears })
        {
            using (game.Game.EnterScope()) Fx.DrawCardsForTests(game.Alice, 1);
            await game.ResolveAsync();
            Assert.Same(bearer, mantle.AttachedTo);
        }
    }

    [Fact]
    public async Task TheTriggersControllerAnswersForAStolenEquipment()
    {
        using var floor = TestGame.AtLeastSeats(3);
        using var game = new TestGame();
        var rig = Put(game, "Stormrider Rig");
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Hill Giant");
        Assert.True(await StackWaiting(game));
        rig.ChangeController(game.Bob);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Same(entrant, rig.AttachedTo);
        Assert.Same(game.Bob, rig.Controller);
        Assert.Empty(game.Script(game.Bob).YesNoAsked);
        Assert.Equal(4, entrant.GetEffectivePower());
    }

    private static Permanent Put(TestGame game, string name) => (Permanent)game.Place(game.Alice, name);

    private static async Task Move(TestGame game, ZoneType to, params Permanent[] cards)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Zones.MoveCardsToAsync(cards.Select(card => new ZoneMove(card, to)).ToArray(),
            ResolutionContext.For(game.Alice, null, null, chosenTargets: null));
    }

    private static Task<bool> StackWaiting(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(
        game.Alice, game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
}
