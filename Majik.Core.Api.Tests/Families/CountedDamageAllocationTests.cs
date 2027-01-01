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
    private sealed record ObservedAmount(QuantityDef Inner, Action OnRead) : QuantityDef
    {
        internal override int Evaluate(EffectContext context)
        {
            OnRead();
            return Inner.Evaluate(context);
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(100, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(100, true)]
    public async Task CountAndFixedDamageLeaveTheSamePosition(int count, bool named)
    {
        var fixedDamage = await Resolve(counted: false);
        var observed = await Resolve(counted: true);
        Assert.Equal(fixedDamage.Fingerprint, observed.Fingerprint);
        Assert.Equal(count == 0 ? 0 : 3, observed.Packets);
        Assert.Equal(fixedDamage.Packets, observed.Packets);
        output.WriteLine($"{count} cards in the counted zone, one count, {observed.Packets} packets, fixed {fixedDamage.Bytes} bytes, counted {observed.Bytes} bytes");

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
                game.Place(you, "Ornithopter", ZoneType.Exile);
                var filter = named ? ObjectFilter.OwnedByYou & ObjectFilter.Named("Ornithopter") : ObjectFilter.OwnedByYou;
                QuantityDef amount = new QuantityDef.InView(Quantity.Count(Selector.CardsIn(ZoneType.Graveyard, filter)));
                var reads = 0;
                if (counted && pass == 0) amount = new ObservedAmount(amount, () => reads++);
                var hit = new EffectDef.DealDamage(DamagedPlayers.Opponents, counted ? QuantityDef.AnnouncedX : QuantityDef.Of(count));
                var effect = counted ? new EffectDef.WhereX(amount, hit) { AmountPlacement = CountedSentence.Placement.DefinedX } : (EffectDef)hit;
                var definition = CardDefinition.Instant("Damage allocation fixture", "{R}").Spell(static _ => { }, effect).Build();
                var card = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
                var dealt = game.Record<DamageDealtEvent>();
                game.AddMana(you, "{R}");
                Assert.True(await game.CastAsync(you, card));
                Assert.Equal(0, reads);
                var spent = await AllocationMeasurement.ObserveProcessBytesAsync(game.ResolveAsync);
                if (pass > 0) bytes = Math.Min(bytes, spent);
                else if (counted) Assert.Equal(1, reads);
                Assert.All(dealt, packet => Assert.Equal(count, packet.Amount));
                packets = dealt.Count;
                fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            }
            return (fingerprint, packets, bytes);
        }
    }
}
