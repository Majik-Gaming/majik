using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class CastSpellPowerSequenceReaderTests
{
    private const string Eshki = "Eshki, Temur's Roar";
    private const string Line = "Whenever you cast a creature spell, put a +1/+1 counter on Eshki. "
        + "If that spell's power is 4 or greater, draw a card. "
        + "If that spell's power is 6 or greater, Eshki deals damage equal to Eshki's power to each opponent.";

    private static CardEntity Source => new() { Name = Eshki, TypeLine = "Legendary Creature — Human Warrior" };

    [Fact]
    public void TheCreatureCastBindsEachConditionAndEveryPrintedSelfReference()
    {
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(Line, Source, out var targets);
        Assert.NotNull(frame);
        Assert.Empty(targets.Targets);
        Assert.Equal(new TriggeredAbilityDef(
            new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature)),
            new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.PutCounters(new Affected.ThisObject("Eshki"), CounterType.PlusOnePlusOne, 1),
                new EffectDef.IfCastSpellPower(new(4, AtLeast: true), new EffectDef.Draw(QuantityDef.Of(1))),
                new EffectDef.IfCastSpellPower(new(6, AtLeast: true),
                    new EffectDef.DealDamage(DamagedPlayers.Opponents, new QuantityDef.SourcePower("Eshki")))))), frame);
        Assert.Equal(Line, Grammar.Engine.Start().Render(NodeKind.Ability, frame));
    }

    [Theory]
    [InlineData("a creature spell", "an artifact spell")]
    [InlineData("a creature spell", "a spell")]
    [InlineData("Whenever you cast", "Whenever an opponent casts")]
    [InlineData("Whenever", "Ferocious — Whenever")]
    [InlineData("put a", "you may put a")]
    [InlineData("on Eshki", "on target creature")]
    [InlineData("on Eshki", "on it")]
    [InlineData("on Eshki", "on Eshki Dragonclaw")]
    [InlineData("that spell's power", "its power")]
    [InlineData("power is 4", "power is 04")]
    [InlineData("power is 4", "mana value is 4")]
    [InlineData("4 or greater", "4 or less")]
    [InlineData("draw a card", "draw two cards")]
    [InlineData("Eshki deals", "Grizzly Bears deals")]
    [InlineData("equal to Eshki's power", "equal to its power")]
    [InlineData("equal to Eshki's power", "equal to Eshki, Temur's Roar's power")]
    [InlineData("each opponent", "target opponent")]
    [InlineData("each opponent", "each player")]
    [InlineData("each opponent.", "each opponent. Draw a card.")]
    [InlineData("spell, put", "spell, if you are the monarch, put")]
    public void UnsupportedWordsLeaveTheWholeLineUnread(string printed, string replacement)
    {
        var changed = Line.Replace(printed, replacement, StringComparison.Ordinal);
        Assert.Null(Grammar.Engine.ReadLine<TriggeredAbilityDef>(changed, Source, out var targets));
        Assert.Empty(targets.Targets);
    }
}
