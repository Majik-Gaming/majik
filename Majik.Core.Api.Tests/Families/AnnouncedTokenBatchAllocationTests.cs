using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class AnnouncedTokenBatchAllocationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task TheSameBatchHasTheSameFingerprintAndMoves(int x)
    {
        const int seed = 39187;
        var fixedBatch = await Resolve(QuantityDef.Of(x));
        var announced = await Resolve(QuantityDef.AnnouncedX);
        Assert.Equal(fixedBatch.Fingerprint, announced.Fingerprint);
        Assert.Equal(x, fixedBatch.Moves);
        Assert.Equal(fixedBatch.Moves, announced.Moves);
        output.WriteLine($"X={x} · fixed {fixedBatch.Bytes:N0} bytes · announced {announced.Bytes:N0} bytes · {announced.Moves} entries");

        async Task<(string Fingerprint, int Moves, long Bytes)> Resolve(QuantityDef count)
        {
            var bytes = long.MaxValue;
            var fingerprint = "";
            var moved = 0;
            for (var pass = 0; pass < 6; pass++)
            {
                using var game = new TestGame(seed: seed);
                var you = game.Alice;
                var definition = CardDefinition.Instant("Token allocation fixture", "{X}{W}")
                    .Spell(static _ => { },
                        new EffectDef.CreateCreatureTokens(count, 1, 1, ManaColor.White, Seq.Of(CardSubtype.Warrior), default))
                    .Build();
                Card card;
                using (game.Game.EnterScope())
                    card = game.Place(you, Assert.IsAssignableFrom<Card>(DefinitionBuild.Build(definition, you)), ZoneType.Hand);
                var entries = game.Record<CardMovedEvent>();
                await ScenarioKit.CastForX(game, you, card, x, x == 0 ? "W" : $"{x}W");
                var before = GC.GetTotalAllocatedBytes(precise: true);
                await game.ResolveAsync();
                if (pass > 0) bytes = Math.Min(bytes, GC.GetTotalAllocatedBytes(precise: true) - before);
                moved = entries.Count(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true });
                fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            }
            return (fingerprint, moved, bytes);
        }
    }
}
