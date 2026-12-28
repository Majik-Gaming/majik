using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SourceBoundExileIdentityTests
{
    [Fact]
    public async Task EmbalmedAngelAndTheOriginalReturnTheirOwnHeldCardsInOneBatch()
    {
        using var game = new TestGame();
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Craw Wurm");
        var toEmbalm = game.Place(game.Alice, "Angel of Sanctions", ZoneType.Graveyard);
        game.AddMana(game.Alice, "5W");
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueueYesNo(true);
        Assert.True(await game.ActivateAsync(game.Alice, ZoneKeywords.AbilityOf(toEmbalm, "Embalm")!));
        await game.ResolveAsync();
        var token = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.IsToken);
        Assert.Equal(ZoneType.Exile, first.Zone);

        game.Script(game.Alice).QueueTargets([second]);
        game.Script(game.Alice).QueueYesNo(true);
        var original = game.Enter(game.Alice, "Angel of Sanctions");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, second.Zone);

        var moves = game.Record<Majik.Core.Events.CardMovedEvent>();
        var context = ResolutionContext.For(game.Alice, null, null, chosenTargets: null);
        await game.Services.Zones.MoveCardsToAsync(
            [new Majik.Core.Services.ZoneMove(original, ZoneType.Graveyard), new Majik.Core.Services.ZoneMove(token, ZoneType.Graveyard)], context);
        var returns = moves.Where(move => move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Battlefield).ToArray();
        Assert.Equal(2, returns.Length);
        Assert.NotNull(returns[0].Simultaneous);
        Assert.Same(returns[0].Simultaneous, returns[1].Simultaneous);
        foreach (var card in new[] { first, second })
        {
            Assert.Equal(ZoneType.Battlefield, card.Zone);
            Assert.Same(game.Bob, card.Controller);
        }
    }

    [Fact]
    public async Task ACopyThatEntersGetsItsOwnHold()
    {
        using var game = new TestGame();
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Craw Wurm");
        game.Script(game.Alice).QueueTargets([first]);
        var source = (Permanent)game.Enter(game.Alice, "Banisher Priest");
        await game.ResolveAsync();

        game.Script(game.Alice).QueueTargets([second]);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = Assert.Single(TokenFactory.CreateCopies(source, game.Alice, zones: game.Services.Zones));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, first.Zone);
        Assert.Equal(ZoneType.Exile, second.Zone);
        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Exile, second.Zone);
        game.Leave(copy, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
    }

    [Fact]
    public async Task TwoFiringsOfOneEntryPutBothCardsInTheSameHold()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Panharmonicon");
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Craw Wurm");
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueueTargets([second]);
        var source = game.Enter(game.Alice, "Banisher Priest");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, first.Zone);
        Assert.Equal(ZoneType.Exile, second.Zone);
        game.Leave(source, ZoneType.Hand);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
    }

    [Fact]
    public async Task SacrificingTheSourceAsACostReturnsItsHeldCardBeforeResolution()
    {
        using var game = new TestGame();
        var victim = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([victim]);
        var source = (Permanent)game.Enter(game.Alice, "Werefox Bodyguard");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, victim.Zone);

        game.AddMana(game.Alice, "1W");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);

        await game.ResolveAsync();
        Assert.Equal(22, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task TheHoldSurvivesTheSourceBecomingACopy()
    {
        using var game = new TestGame();
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var model = (Permanent)game.Place(game.Alice, "Craw Wurm");
        game.Script(game.Alice).QueueTargets([victim]);
        var source = (Permanent)game.Enter(game.Alice, "Banisher Priest");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, victim.Zone);

        CopyEffects.RegisterCopy(game.Services.Effects, source, model);
        Assert.Equal(model.Name, CardNames.Current(source).Display);
        Assert.Equal(ZoneType.Exile, victim.Zone);

        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommanderReturnsOnlyIfItsOwnerLeavesItInExile(bool moveToCommandZone)
    {
        using var game = new TestGame(alice: new(Commanders: ["Isamaru, Hound of Konda"]),
            bob: new(Commanders: ["Yargle, Glutton of Urborg"]), format: GameFormat.Commander);
        var commander = Assert.Single(game.CommandersOf(game.Bob));
        game.MoveOntoBattlefield(game.Bob, commander);
        game.Script(game.Alice).QueueTargets([commander]);
        game.Script(game.Bob).QueueYesNo(moveToCommandZone);
        var source = game.Enter(game.Alice, "Banisher Priest");
        await game.ResolveAsync();
        Assert.Equal(moveToCommandZone ? ZoneType.Command : ZoneType.Exile, commander.Zone);

        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(moveToCommandZone ? ZoneType.Command : ZoneType.Battlefield, commander.Zone);
        Assert.Same(game.Bob, commander.Controller);
    }

    [Fact]
    public async Task RecheckingTargetsUsesTheManaValueAfterACopy()
    {
        using var game = new TestGame();
        var victim = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var larger = (Permanent)game.Place(game.Bob, "Craw Wurm");
        game.Script(game.Alice).QueueTargets([victim]);
        game.Enter(game.Alice, "Annex Sentry");
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context()));

        CopyEffects.RegisterCopy(game.Services.Effects, victim, larger);
        Assert.Equal(6, victim.GetEffectiveManaValue());
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, victim.Zone);
    }

    [Fact]
    public async Task ASourceOwnedByTheDepartingPlayerReleasesTheCard()
    {
        using var game = new TestGame(bob: new(Life: 3), carol: new());
        var victim = game.Place(game.Carol, "Grizzly Bears");
        game.Script(game.Bob).QueueTargets([victim]);
        var source = game.Enter(game.Bob, "Banisher Priest");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, victim.Zone);

        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, bolt, game.Bob));
        await game.ResolveAsync();

        Assert.True(game.Bob.HasLost);
        Assert.Equal(ZoneType.None, source.Zone);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
        Assert.Same(game.Carol, victim.Controller);
    }
}
