using System.Diagnostics;
using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.AdditionalTriggerFiringsInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class AdditionalTriggerFiringsScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(8)]
    public async Task OneHundredCastsHaveLinearFiringsAndRepeatTheSeededState(int sources)
    {
        const int casts = 100;
        using var process = Process.GetCurrentProcess();
        var expected = await Play();
        var measured = await Play();
        Assert.Equal(expected.Fingerprint, measured.Fingerprint);
        output.WriteLine($"{sources} sources, {casts} casts: {measured.Bytes:N0} bytes, {measured.Cpu.TotalMilliseconds:F0} ms CPU.");

        async Task<(string Fingerprint, long Bytes, TimeSpan Cpu)> Play()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(703));
            using var game = new TestGame(seed: 703);
            game.SetTurn(game.Alice);
            for (var i = 0; i < sources; i++)
                Synthetic(game, game.Alice, RuleEffects.StaticCastOrCopyTriggerCount());
            var watcher = Synthetic(game, game.Alice, new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null),
                new EffectDef.GainLife(new QuantityDef.Fixed(1))));
            var trigger = Assert.Single(watcher.Abilities.OfType<TriggeredAbility>());
            var castEvents = game.Record<SpellCastEvent>();

            var start = process.TotalProcessorTime;
            var before = GC.GetTotalAllocatedBytes(precise: true);
            for (var i = 0; i < casts; i++)
            {
                await Cast(game, game.Alice, "Fog");
                await game.ResolveAsync();
            }
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            var cpu = process.TotalProcessorTime - start;
            Assert.Equal(20 + casts * (1 + sources), game.Alice.LifeTotal);

            if (sources == 0)
            {
                var source = new TriggerSourceAtMove(watcher.Ref, game.Alice, null);
                var events = castEvents.ToArray();
                ContinuousEffectsService.TriggerCountFor(trigger, events[0], source);
                var bytes = GC.GetAllocatedBytesForCurrentThread();
                var additions = 0;
                foreach (var cause in events)
                    additions += ContinuousEffectsService.TriggerCountFor(trigger, cause, source).Additional;
                Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - bytes);
                Assert.Equal(0, additions);
            }

            return (StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount), allocated, cpu);
        }
    }
}
