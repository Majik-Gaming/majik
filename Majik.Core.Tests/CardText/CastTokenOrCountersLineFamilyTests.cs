using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.CardText;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class CastTokenOrCountersLineFamilyTests
{
    private const string Token = "Whenever you cast a creature spell, create a 3/3 green Beast creature token.";
    private const string Counters = "Whenever you cast a noncreature spell, put three +1/+1 counters on target creature you control.";
    private static readonly CastTokenOrCountersLineFamily Family = new();

    [Fact]
    public void ACreatureSpellCreatesExactlyOneGreenThreeThreeBeast()
    {
        var frame = RequireFrame(Token);
        Assert.Equal(new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature)), frame.When);
        Assert.Empty(frame.Targets);
        var effect = Assert.IsType<EffectDef.CreateCreatureTokens>(frame.Effect);
        Assert.Equal(QuantityDef.Of(1), effect.Count);
        Assert.Equal((3, 3, ManaColor.Green), (effect.Power, effect.Toughness, Assert.Single(effect.Colors)));
        Assert.Equal(CardSubtype.Beast, Assert.Single(effect.Subtypes));
        Assert.Empty(effect.Keywords);
    }

    [Fact]
    public void APlainNoncreatureSpellRequiresOneControlledCreatureTarget()
    {
        var frame = RequireFrame(Counters);
        Assert.Equal(new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Except(new CostSpellFilter.Type(CardType.Creature))), frame.When);
        Assert.Equal(new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 3), frame.Effect);
        var target = Assert.Single(frame.Targets);
        Assert.Equal((1, 1), (target.Min, target.Max));
        Assert.Equal("target creature you control", TargetPhraseFamily.Print(target));
    }

    [Theory]
    [InlineData(Token, "a creature spell", "a noncreature spell")]
    [InlineData(Token, "a creature spell", "an artifact spell")]
    [InlineData(Token, "a 3/3 green Beast creature token", "two 3/3 green Beast creature tokens")]
    [InlineData(Token, "a 3/3", "a 3/4")]
    [InlineData(Token, "green Beast", "white Beast")]
    [InlineData(Token, "green Beast", "green Bear")]
    [InlineData(Token, "spell, create", "spell, you may create")]
    [InlineData(Counters, "three", "two")]
    [InlineData(Counters, "+1/+1", "-1/-1")]
    [InlineData(Counters, "target creature you control", "target creature")]
    [InlineData(Counters, "target creature you control", "another target creature you control")]
    [InlineData(Counters, "you cast", "an opponent casts")]
    [InlineData(Counters, "a noncreature spell", "a noncreature or Dragon spell")]
    public void ChangedCharacteristicsCountsTimingOrRecipientsAreNotClaimed(string original, string from, string to)
    {
        var changed = original.Replace(from, to, StringComparison.Ordinal);
        Assert.Null(Family.Read(Card(changed), changed));
    }

    [Fact]
    public void AnUnrestrictedTargetUsesTheSharedTriggerFamily()
    {
        const string text = "Whenever you cast a noncreature spell, put three +1/+1 counters on target creature.";
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(text, Card(text), out _);
        Assert.NotNull(frame);
        Assert.Equal(new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 3), frame.Effect);
        Assert.Equal("target creature", TargetPhraseFamily.Print(Assert.Single(frame.Targets)));
        Assert.Null(Family.Read(Card(text), text));
        var family = new TriggeredLineFamily();
        var reading = family.Read(Card(text), text);
        Assert.NotNull(reading);
        Assert.Equal(text, family.TryRender(reading));
    }

    [Fact]
    public void ANoncreatureCastDoesNotSupplyXToACounterTrigger()
    {
        const string text = "Whenever you cast a noncreature spell, put X +1/+1 counters on target creature.";
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(text, Card(text), out _));
        Assert.Null(new TriggeredLineFamily().Read(Card(text), text));
    }

    [Fact]
    public void DetachedAndQuotedParagraphsRefuseAndAnOwnedOccurrenceStillReads()
    {
        Assert.Null(Family.Read(Card("Landfall — Whenever a land you control enters, you gain 3 life."), Counters));
        var row = Card($"Equipped creature has “{Counters}”\n{Counters}");
        Assert.Null(Family.Read(row, Counters));
        var owned = PrintedLines.Of(row).Single(line => line.RecordText == Counters);
        Assert.NotNull(Family.Read(row, owned));
        Assert.True(OracleTriggeredAbilityBinder.InstallsFrame(row, owned));
    }

    private static TriggeredAbilityDef RequireFrame(string text)
    {
        var row = Card(text);
        var reading = Assert.IsType<LineReading>(Family.Read(row, text));
        Assert.Equal(text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), row));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        var writer = (IAbilitySourceWriter)Family;
        Assert.Equal(text, writer.TryPrintAbility(frame));
        Assert.NotNull(writer.TryWriteAbility(frame, row.Name));
        Assert.Null(new TriggeredLineFamily().Read(row, text));
        return frame;
    }

    private static CardEntity Card(string text) => new() { Name = "Fixture", TypeLine = "Enchantment", OracleText = text };
}
