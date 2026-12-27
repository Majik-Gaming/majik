using System.Text.Json;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "opt-in comparison against a separately built revision")]
public sealed class TriggerEventPoolSnapshot
{
    [Fact]
    public async Task Capture()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_TRIGGER_EVENT_SNAPSHOT") is not { } path) return;

        using var metrics = new StreamWriter(path + ".metrics");
        var events = 0;
        await Measure(() =>
        {
            _ = Grammar.Engine;
            events = TriggerProduct.Events.Length;
            Assert.NotNull(TriggerProduct.EventOf(new TriggerDef.SelfCycles()));
        }, () => $"Grammar and event table ({events} events)");

        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .OrderBy(card => card.Name, StringComparer.Ordinal).ToArray();
        var family = new TriggeredLineFamily();
        var readings = 0;
        var generated = 0;
        var playable = 0;
        using var file = new StreamWriter(path) { NewLine = "\n" };
        await Measure(() =>
        {
            foreach (var card in pool)
            {
                var implemented = EmbeddedCardRepository.Shared.IsImplemented(card.Name);
                if (implemented) playable++;
                file.WriteLine(JsonSerializer.Serialize(new { card.Name, implemented }));
                foreach (var line in PrintedLines.Of(card))
                {
                    if (family.Read(card, line) is not { } reading) continue;
                    readings++;
                    var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
                    var writer = new DefinitionSourceWriter(card.Name);
                    var source = TriggeredLineFamily.SourceOf(frame, writer);
                    file.WriteLine(JsonSerializer.Serialize(new { line.Number, reading, source, writer.Namespaces }));
                }
            }
        }, () => $"Pool ({pool.Length} cards, {playable} playable, {readings} trigger readings)");

        foreach (var card in pool)
        {
            var result = DefinitionGenerator.Generate(card);
            if (result.Card is not { } definition) continue;
            try
            {
                var source = DefinitionSource.Write(definition);
                file.WriteLine(JsonSerializer.Serialize(new { card.Name, source }));
                generated++;
            }
            catch (NotSupportedException exception)
            {
                file.WriteLine(JsonSerializer.Serialize(new { card.Name, unsupported = exception.Message }));
            }
        }
        metrics.WriteLine($"Generated definition sources: {generated}");

        foreach (var seats in new[] { 2, 4 })
        {
            using var table = TestGame.AtLeastSeats(seats);
            using var game = new TestGame(seed: 130);
            var you = game.Alice;
            for (var i = 0; i < 4; i++) game.Place(you, "Forest", ZoneType.Library);
            var wave = game.Place(you, "Dismantling Wave", ZoneType.Hand);
            var trinket = DestroyTargetInstructionGame.Trinket(game, game.Bob);
            var draw = (Permanent)game.Place(you, "Lorescale Coatl");
            game.AddMana(you, "6WW");

            void WriteFingerprint() => file.WriteLine(JsonSerializer.Serialize(
                StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount)));

            WriteFingerprint();
            Assert.True(await game.ActivateAsync(you, SelfCyclingInAGameTests.Cycling(wave)));
            await DefendingPlayerDamageInAGameTests.Announce(game, you);
            WriteFingerprint();
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, trinket.Zone);
            using (game.Game.EnterScope()) Fx.DrawCardsForTests(you, 1);
            await game.ResolveAsync();
            Assert.Equal(2, draw.Counters.Count(CounterType.PlusOnePlusOne));
            WriteFingerprint();
        }

        // Run each phase once so enabling benchmarks cannot duplicate snapshot rows.
        Task Measure(Action work, Func<string> describe)
        {
            var allocated = 0L;
            return Benchmark.OnceAsync(TimeSpan.MaxValue, () =>
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                work();
                allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                return Task.CompletedTask;
            }, elapsed => metrics.WriteLine($"{describe()}: {elapsed.TotalMilliseconds:F1} ms, {allocated} bytes"));
        }
    }
}
