using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class CountedDamageAllocationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task CountAndFixedDamageLeaveTheSamePosition(int count)
    {
        var fixedDamage = await Resolve(counted: false);
        var observed = await Resolve(counted: true);
        Assert.Equal(fixedDamage.Fingerprint, observed.Fingerprint);
        Assert.Equal(count == 0 ? 0 : 3, observed.Packets);
        Assert.Equal(fixedDamage.Packets, observed.Packets);
        output.WriteLine($"{count} cards in the counted zone, {observed.Packets} packets, fixed {fixedDamage.Bytes} bytes, counted {observed.Bytes} bytes");

        async Task<(string Fingerprint, int Packets, long Bytes)> Resolve(bool counted)
        {
            var bytes = long.MaxValue;
            var fingerprint = "";
            var packets = 0;
            for (var pass = 0; pass < 4; pass++)
            {
                using var game = new TestGame(carol: new(), dave: new(), seed: 1993);
                var you = game.Alice;
                for (var n = 0; n < count; n++) game.Place(you, "Ornithopter", ZoneType.Graveyard);
                var amount = new QuantityDef.InView(Quantity.Count(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.OwnedByYou)));
                var hit = new EffectDef.DealDamage(DamagedPlayers.Opponents, counted ? QuantityDef.AnnouncedX : QuantityDef.Of(count));
                var effect = counted ? new EffectDef.WhereX(amount, hit) { AmountPlacement = CountedSentence.Placement.DefinedX } : (EffectDef)hit;
                var definition = CardDefinition.Instant("Damage allocation fixture", "{R}").Spell(static _ => { }, effect).Build();
                var card = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
                var dealt = game.Record<DamageDealtEvent>();
                game.AddMana(you, "{R}");
                Assert.True(await game.CastAsync(you, card));
                var spent = await AllocationMeasurement.ObserveProcessBytesAsync(game.ResolveAsync);
                if (pass > 0) bytes = Math.Min(bytes, spent);
                Assert.All(dealt, packet => Assert.Equal(count, packet.Amount));
                packets = dealt.Count;
                fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            }
            return (fingerprint, packets, bytes);
        }
    }
}
