using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDamageToOtherOpponentsInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcedingDuringDamageOrderingDropsOnlyTheInvalidHits(bool casterLeaves)
    {
        using var game = Table(4);
        var chooser = game.Carol;
        var leaver = casterLeaves ? game.Alice : chooser;
        var waiting = new PendingReplacement();
        game.SetAgent(chooser, waiting);
        Permanent? first = null;
        Permanent? second = null;
        if (casterLeaves)
        {
            first = (Permanent)game.Place(game.Bob, "Craw Wurm");
            second = (Permanent)game.Place(chooser, "Craw Wurm");
            game.AddMana(game.Alice, "RR");
            Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Pyroclasm", ZoneType.Hand)));
        }
        else
        {
            game.Place(game.Alice, "Impact Tremors");
            await game.EnterAsync(game.Alice, "Grizzly Bears");
        }

        bool Applies(DamageIntent hit) => hit.TargetPlayer == chooser || second is not null && hit.TargetPermanent == second;
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => Applies(hit), (hit, _) => hit with { Amount = hit.Amount + 1 }, tag: "Add one damage"));
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => Applies(hit), (hit, _) => hit with { Amount = hit.Amount * 2 }, tag: "Double the damage"));
        var receipts = game.Record<DamageDealtEvent>();
        var resolution = game.ResolveAsync();
        try
        {
            Assert.Same(waiting.Asked.Task, await Task.WhenAny(resolution, waiting.Asked.Task).WaitAsync(HangGuard.Bound));
            Assert.Empty(receipts);
            var departure = game.Game.ConcedeWhenNextChecked(leaver);

            waiting.Answer.TrySetResult(1);
            await departure.WaitAsync(HangGuard.Bound);
        }
        finally
        {
            waiting.Answer.TrySetResult(1);
            await resolution.WaitAsync(HangGuard.Bound);
        }

        Assert.True(leaver.HasLost);
        if (casterLeaves)
        {
            Assert.Empty(receipts);
            Assert.Equal((0, 0), (first!.MarkedDamage, second!.MarkedDamage));
        }
        else
        {
            Assert.Equal(new[] { game.Bob, game.Players[3] }, receipts.Select(hit => hit.TargetPlayer));
            Assert.All(receipts, hit => Assert.Equal(1, hit.Amount));
            Assert.Equal(20, chooser.LifeTotal);
        }
    }
    [Fact]
    public async Task DamageRedirectedToALeaverReleasesItsOneShotForTheNextSeat()
    {
        using var game = Table(4);
        var dave = game.Players[3];
        var waiting = new PendingReplacement();
        game.SetAgent(game.Carol, waiting);
        game.Place(game.Alice, "Impact Tremors");
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.TargetPlayer == game.Bob || hit.TargetPlayer == dave,
            (hit, _) => hit.TargetPlayer == game.Bob
                ? hit with { TargetPlayer = game.Carol, Amount = hit.Amount + 1 }
                : hit with { Amount = hit.Amount + 1 }, oneShot: true, tag: "Change Bob or Dave's damage"));
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.TargetPlayer == game.Carol && hit.Amount == 1,
            (hit, _) => hit with { Amount = hit.Amount * 3 }, tag: "Triple the original damage"));
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.TargetPlayer == game.Carol && hit.Amount == 1,
            (hit, _) => hit with { Amount = hit.Amount * 4 }, tag: "Quadruple the original damage"));
        var receipts = game.Record<DamageDealtEvent>();
        var resolution = game.ResolveAsync();
        try
        {
            Assert.Same(waiting.Asked.Task, await Task.WhenAny(resolution, waiting.Asked.Task).WaitAsync(HangGuard.Bound));
            await game.Game.ConcedeWhenNextChecked(game.Carol).WaitAsync(HangGuard.Bound);
        }
        finally
        {
            waiting.Answer.TrySetResult(0);
            await resolution.WaitAsync(HangGuard.Bound);
        }

        Assert.True(game.Carol.HasLost);
        var dealt = Assert.Single(receipts);
        Assert.Same(dave, dealt.TargetPlayer);
        Assert.Equal(2, dealt.Amount);
    }

}
