using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Primitives;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class BecomesTappedCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.BecomesTapped("this creature"),
            new EffectDef.GainLife(QuantityDef.Of(1)),
            (game, source) => Evaluate(game, new PermanentTappedEvent(source)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingTapNamesTheSameLandAcrossTwoForks(bool stacked)
    {
        using var live = Game();
        var land = (Permanent)live.Place(live.Bob, "Forest");
        var fresh = (Permanent)live.Place(live.Bob, "Forest");
        var aura = (Permanent)live.Place(live.Alice, "Psychic Venom");
        aura.AttachAura(land);
        using (live.Game.EnterScope())
        {
            Fx.Tap(land, live.Bob).Should().BeTrue();
            aura.AttachAura(fresh);
            land.ChangeController(live.Carol);
        }
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);

        var copy = Copy(live.Game, supplied: true);
        var child = Copy(copy.Game, supplied: true);
        foreach (var fork in new[] { copy, child })
        {
            fork.State.IsComplete.Should().BeTrue();
            await DriveAsync(fork);
            fork.Game.Players.Select(seat => seat.LifeTotal).Should().Equal(20, 20, 18);
        }
        Fingerprint(live.Game).Should().Be(before);
        await DriveAsync(live);
        Outcome(live.Game).Should().Be(Outcome(child.Game));
    }
}
