using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class DamageFInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PariahRedirectsUnpreventableDamageAndKeepsItsSource(int seats)
    {
        using var game = Open(seats);
        var host = (Creature)game.Place(game.Alice, "Hill Giant");
        var aura = (Permanent)game.Place(game.Alice, "Pariah");
        var source = game.Place(game.Bob, "Child of Night");
        using var scope = game.Game.EnterScope();
        aura.AttachTo(host);
        DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);

        await DamageFunnel.DealWithResultAsync(game.Alice, 3, ResolutionContext(), source);
        Assert.Equal((3, 20, 23), (host.Damage, game.Alice.LifeTotal, game.Bob.LifeTotal));

        game.Leave(host, ZoneType.Exile);
        await DamageFunnel.DealWithResultAsync(game.Alice, 3, ResolutionContext(), source);
        Assert.Equal((17, 26), (game.Alice.LifeTotal, game.Bob.LifeTotal));

        Majik.Core.Abilities.ResolutionContext ResolutionContext() =>
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoPariahsAskOnceForTheWholeEvent(int seats)
    {
        using var game = Open(seats);
        using var scope = game.Game.EnterScope();
        var first = (Permanent)game.Place(game.Alice, "Wall of Stone");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        ((Permanent)game.Place(game.Alice, "Pariah")).AttachTo(first);
        ((Permanent)game.Place(game.Alice, "Pariah")).AttachTo(second);
        var source = game.Place(game.Bob, "Hill Giant");
        var another = game.Place(game.Bob, "Wind Drake");
        game.Script(game.Alice).QueueReplacementOrder(0);

        var events = await DamageFunnel.DealTogetherAsync([new(game.Alice, 1, source), new(game.Alice, 2, another)],
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null));

        Assert.Equal(events[0].Recipient, events[1].Recipient);
        Assert.Equal(3, first.MarkedDamage + second.MarkedDamage);
        Assert.Single(game.Script(game.Alice).ReplacementOrdersAsked);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReflectDamageUsesOneEventWithSeveralRecipients(int seats)
    {
        using var game = Open(seats);
        using var scope = game.Game.EnterScope();
        var source = game.Place(game.Bob, "Hill Giant");
        var target = (Permanent)game.Place(game.Alice, "Wall of Stone");
        game.Script(game.Alice).QueueFromPile(source);
        await ScenarioKit.Cast(game, game.Alice, "Reflect Damage", "3RW");
        await game.ResolveAsync();
        var context = Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null);

        var events = await DamageFunnel.DealTogetherAsync([new(game.Alice, 2, source), new(target, 3, source)], context);

        Assert.All(events, hit => Assert.Same(game.Bob, hit.Recipient));
        Assert.Equal((20, 15, 0), (game.Alice.LifeTotal, game.Bob.LifeTotal, target.MarkedDamage));
        await DamageFunnel.DealWithResultAsync(game.Alice, 2, context, source);
        Assert.Equal(18, game.Alice.LifeTotal);
    }

    private static TestGame Open(int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains"]);
        var extra = seats == 4 ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra);
    }

}
