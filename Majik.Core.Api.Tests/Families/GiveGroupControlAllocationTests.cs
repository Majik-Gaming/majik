using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class GiveGroupControlAllocationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void GrantAndExpiryVisitOnlyTheAffectedAnchors(int count)
    {
        var single = Measure(count, group: false);
        var group = Measure(count, group: true);
        Assert.Equal(single.During, group.During);
        Assert.Equal(single.After, group.After);
        Assert.Equal(2 * count, group.IndexedGrants);
        output.WriteLine($"{count} recipients, {group.IndexedGrants} indexed grants, {single.Bytes:N0} bytes individually, {group.Bytes:N0} bytes together.");
    }

    private static (string During, string After, int IndexedGrants, long Bytes) Measure(int count, bool group)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(55));
        using var game = new TestGame(seed: 55);
        var bob = game.Bob;
        var effects = game.Services.Effects;
        var creatures = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(bob, "Grizzly Bears")).ToArray();
        var bystander = (Permanent)game.Place(bob, "Mind Stone");
        var control = new EffectDef.GainControl(new Affected.Target(0, Distributive: true))
            { Duration = DurationDef.UntilEndOfTurn };
        var context = new EffectContext(ResolutionContext.For(game.Alice, null, game.Context(), [creatures], CancellationToken.None), null);
        foreach (var creature in creatures) effects.Register(ControlEffects.Gain(creature, bob));

        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            GiveControl();
            if (count > 0) effects.ExpireEndOfTurn();
        });
        var bytes = group && count == 0 ? samples.AtMost(0) : samples.ObservedBytes;

        GiveControl();
        var during = Fingerprint();
        var indexed = 0;
        foreach (var creature in creatures)
        {
            Assert.Same(game.Alice, creature.Controller);
            indexed += effects.ControlOn(creature).Count;
        }
        Assert.Empty(effects.ControlOn(bystander));

        effects.ExpireEndOfTurn();
        foreach (var creature in creatures)
        {
            Assert.Same(bob, creature.Controller);
            Assert.Single(effects.ControlOn(creature));
        }
        return (during, Fingerprint(), indexed, bytes);

        void GiveControl()
        {
            if (group) control.Resolve(context).GetAwaiter().GetResult();
            else foreach (var creature in creatures) effects.Register(ControlEffects.GainUntilEndOfTurn(creature, game.Alice));
        }

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }
}
