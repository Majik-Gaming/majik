using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class FirstCastCopyInAGameTests
{
    private const string DoubleVision = "Double Vision";

    [Theory]
    [InlineData("pay {3}")]
    [InlineData("tap three untapped creatures you control")]
    public void ACopyBehindAResolutionPaymentRequiresItsOwnCapture(string payment) =>
        Assert.False(TriggerProductGame.Allowed(LesserSharedTypeCastInAGameTests.Head,
            $"you may {payment}. If you do, {CopyCastRow.Words}"));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyTheFirstSpellIsCopiedAndTheCopyMayHaveADifferentTarget(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var you = game.Alice;
        game.Place(you, DoubleVision);
        var bolt = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        var strike = game.Place(you, "Lightning Strike", ZoneType.Hand);
        var originalTarget = game.Place(game.Bob, "Grizzly Bears");
        var newTarget = game.Place(game.Players[^1], "Wind Drake");
        var copies = game.Record<SpellCopiedEvent>();
        game.AddMana(you, "1RR");
        Assert.True(await game.CastAsync(you, bolt, originalTarget));
        game.Script(you).QueueTargets([newTarget]);
        await game.ResolveAsync();
        Assert.True(await game.CastAsync(you, strike, game.Bob));
        await game.ResolveAsync();

        Assert.Single(copies);
        Assert.Equal(ZoneType.Graveyard, originalTarget.Zone);
        Assert.Equal(ZoneType.Graveyard, newTarget.Zone);
        Assert.Equal(17, game.Bob.LifeTotal);
    }
}
