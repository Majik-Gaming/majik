using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Keywords;

public sealed class SeededRandomnessTests
{
    /// <summary>CR 702.85a. The live cascade's random bottom order comes from the game's seed.</summary>
    [Fact]
    public async Task CascadeBottomsTheSameCardsInTheSameOrderForTheSameSeed()
    {
        async Task<string[]> Resolve()
        {
            using var game = new TestGame(seed: 7);
            var alice = game.Alice;
            var lands = new[] { "Forest", "Island", "Mountain", "Plains", "Swamp", "Forest", "Island" };
            foreach (var name in lands) game.Place(alice, name, ZoneType.Library);
            var hit = game.Place(alice, "Grizzly Bears", ZoneType.Library);
            var source = game.Place(alice, "Bloodbraid Elf", ZoneType.Hand);
            game.Script(alice).QueueYesNo(true);
            game.AddMana(alice, "2RG");
            Assert.True(await game.CastAsync(alice, source));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, hit.Zone);
            Assert.True(GameRandomRegistry.ForOrder(alice).HasDrawn);
            return [.. alice.Zones.Library.CardsView.Select(card => card.Name)];
        }

        var first = await Resolve();
        Assert.Equal(7, first.Length);
        Assert.Equal(first, await Resolve());
    }
}
