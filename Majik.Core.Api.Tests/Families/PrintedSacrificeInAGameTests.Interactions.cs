using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PrintedSacrificeInAGameTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 4)]
    public async Task TheSoleTargetCanPayForTheSpell(bool flashback, int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var origin = flashback ? ZoneType.Graveyard : ZoneType.Hand;
        var rite = game.Place(you, Rite, origin);
        var target = game.Place(you, "Grizzly Bears");
        var price = flashback ? "{2}{W}{B}" : "{W}{B}";
        game.AddMana(you, price);
        game.Script(you).QueueTargets([target]);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(rite, [], AlternativeCost:
            flashback ? new FlashbackAlternativeCost(ManaCost.Parse(price)) : null)));
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Stack, rite.Zone);
        await game.ResolveAsync();
        Assert.Equal(flashback ? ZoneType.Exile : ZoneType.Graveyard, rite.Zone);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    [Fact]
    public async Task CancellationAfterTheTargetChoiceLeavesBothCardsAndManaAvailable()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var rite = game.Place(you, Rite, ZoneType.Hand);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var fodder = game.Place(you, "Memnite");
        var plains = game.Place(you, "Plains");
        var swamp = game.Place(you, "Swamp");
        var prompted = false;
        game.Script(you).QueueMana(_ =>
        {
            prompted = true;
            Assert.Single(game.Script(you).TargetRequestsSeen);
            return PaymentAnswer.Cancelled;
        });

        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(you, rite, target));
        Assert.True(prompted);
        Assert.Equal(ZoneType.Hand, rite.Zone);
        Assert.Equal(ZoneType.Battlefield, fodder.Zone);
        Assert.False(((Permanent)plains).IsTapped);
        Assert.False(((Permanent)swamp).IsTapped);

        Assert.True(await game.CastAsync(you, rite, target));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        Assert.Equal(ZoneType.Exile, target.Zone);
    }

    [Fact]
    public async Task ATokenPaysAndTheDeathTriggerGoesAboveRite()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var rite = game.Place(you, Rite, ZoneType.Hand);
        var artist = game.Place(you, "Blood Artist");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Permanent token;
        using (game.Game.EnterScope())
        {
            token = Assert.Single(TokenFactory.CreateCopies(target, game.Bob, 1, game.Services.Zones));
            token.ChangeController(you);
        }
        Assert.Same(game.Bob, token.Owner);
        var order = new List<string>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(e =>
        {
            if (e.Player == game.Bob) order.Add("death trigger");
        });
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card == target && e.ToZone == ZoneType.Exile) order.Add("Rite");
        });
        game.AddMana(you, "{W}{B}");
        game.Script(you).QueueChoice(_ => [token]);
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(rite, [])));
        await game.ResolveAsync();
        Assert.Equal(21, you.LifeTotal);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(new[] { "death trigger", "Rite" }, order);
        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Equal(ZoneType.Battlefield, artist.Zone);
        Assert.DoesNotContain(token, you.Zones.Battlefield.GetCards());
    }

    [Fact]
    public async Task ACounteredFlashbackIsExiledAndTheSacrificeStaysPaid()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var rite = game.Place(game.Alice, Rite, ZoneType.Graveyard);
        var fodder = game.Place(game.Alice, "Memnite");
        var target = game.Place(game.Bob, "Grizzly Bears");
        const string Price = "{2}{W}{B}";
        game.AddMana(game.Alice, Price);
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(rite, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse(Price)))));
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "{U}{U}", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, rite.Zone);
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
    }

    [Fact]
    public async Task AFreeCastStillNeedsTheSacrifice()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var rite = game.Place(you, Rite, ZoneType.Exile);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var context = game.Context(you);
        var free = Majik.Core.Game.EffectCast.WithoutPaying();
        Assert.NotNull(context.WhyNotCastWhileResolving!(you, rite, free));
        var fodder = game.Place(you, "Memnite");
        game.Script(you).QueueTargets([target]);
        Assert.True(await context.CastWhileResolving!(you, rite, free, CancellationToken.None));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        Assert.Equal(ZoneType.Exile, target.Zone);
    }

    [Fact]
    public void ASourceCannotBeBothTheSacrificeAndTheOnlySourceOfMana()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var rite = game.Place(you, Rite, ZoneType.Hand);
        game.Place(game.Bob, "Grizzly Bears");
        game.Place(you, "Lotus Petal");
        game.AddMana(you, "{B}");

        bool Offered() => OfferedPriorityActions.For(game.Context(you), game.Services.Effects)
            .OfType<PriorityAction.CastSpell>().Any(cast => ReferenceEquals(cast.Card, rite));

        Assert.False(Offered());
        game.Place(you, "Memnite");
        Assert.True(Offered());
    }
}
