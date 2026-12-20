using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed class CastSpellPowerSequenceInAGameTests
{
    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 0)]
    public async Task CastPowerIsReadAgainAfterDrawAndDamageUsesTheOriginalSource(
        bool countered, bool blinked, int expectedDamage)
    {
        using var game = new TestGame(carol: new(), dave: new(Deck: ["Island", "Island"]));
        var caster = game.Players[3];
        game.SetTurn(caster);
        var source = (Permanent)game.Game.CreateCard(caster, "Grizzly Bears");
        var effect = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, 1),
            new EffectDef.IfCastSpellPower(new(4, AtLeast: true), new EffectDef.Draw(QuantityDef.Of(1))),
            new EffectDef.IfCastSpellPower(new(6, AtLeast: true),
                new EffectDef.DealDamage(DamagedPlayers.Opponents, new QuantityDef.SourcePower(source.Name)))));
        source.AddAbility(new TriggeredAbilityDef(
            new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature)),
            effect).Build(source, caster));
        game.Place(caster, source);

        for (var i = 0; i < 5; i++) game.Place(caster, "Forest", ZoneType.Hand);
        var card = (Permanent)game.Place(caster, "Rumbling Baloth", ZoneType.Hand);
        CastSpellPowerProbe.UseHandSize(card);
        game.AddMana(caster, "2GG");
        Assert.True(await game.CastAsync(caster, card));
        var spell = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        if (countered) Fx.Counter(game.Services.Stack, spell);
        if (blinked)
        {
            game.Services.Zones.MoveCardTo(source, ZoneType.Exile);
            game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield, caster);
            CountersService.Add(source, CounterType.PlusOnePlusOne, 5);
        }

        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();
        Assert.Equal(6, caster.Zones.Hand.Count);
        Assert.Equal(20, caster.LifeTotal);
        Assert.Equal(blinked ? 5 : 1, source.Counters.Count(CounterType.PlusOnePlusOne));
        var opponents = game.Players.Take(3).ToArray();
        Assert.All(opponents, player => Assert.Equal(20 - expectedDamage, player.LifeTotal));
        if (expectedDamage == 0) Assert.Empty(hits);
        else
        {
            Assert.Equal(opponents, hits.Select(hit => hit.TargetPlayer));
            Assert.All(hits, hit =>
            {
                Assert.Same(source, hit.SourceCard);
                Assert.Equal(expectedDamage, hit.Amount);
            });
        }
    }
}
