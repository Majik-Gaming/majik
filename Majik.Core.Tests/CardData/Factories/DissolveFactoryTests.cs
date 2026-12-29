using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

public class DissolveFactoryTests
{
    [Fact]
    public async Task AfterCounter_EmptyLibrary_ScryNoOp_NoThrow()
    {
        using var game = new TestGame();
        var opt = await CastDissolve(game);

        Func<Task> resolve = () => game.ResolveAsync();
        await resolve.Should().NotThrowAsync("scry on empty library must not throw");
        opt.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Library.GetCards().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AfterCounter_ScryCanKeepOrBottomTheTopCard(bool keep)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Island"]));
        var cards = game.Alice.Zones.Library.GetCards().ToArray();
        var top = cards[0];
        if (keep) game.Script(game.Alice).QueueScryDecision(new ScryAction.ScryDecision(ToBottom: [], TopOrder: [top]));
        var opt = await CastDissolve(game);

        await game.ResolveAsync();

        opt.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Library.GetCards().Should().Equal(keep ? cards : cards.Reverse().ToArray());
    }

    private static async Task<Card> CastDissolve(TestGame game)
    {
        var opt = game.Place(game.Bob, "Opt", ZoneType.Hand);
        game.AddMana(game.Bob, "U");
        (await game.CastAsync(game.Bob, opt)).Should().BeTrue();
        var target = game.Services.Stack.Top!;

        var dissolve = game.Place(game.Alice, "Dissolve", ZoneType.Hand);
        game.AddMana(game.Alice, "1UU");
        (await game.CastAsync(game.Alice, dissolve, target)).Should().BeTrue();
        return opt;
    }
}
