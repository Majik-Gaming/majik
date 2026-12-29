using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class MandatoryCastCounterReaderTests
{
    private const string Printed = "Whenever a player casts a spell, put a +1/+1 counter on this creature.";

    [Fact]
    public void ACompleteOrdinaryParagraphReadsAMandatoryUntargetedCastTrigger()
    {
        var family = new TriggeredLineFamily();
        var card = EmbeddedCardRepository.Shared.GetByName("Managorger Hydra")!;
        var reading = family.Read(card, Printed);
        Assert.NotNull(reading);
        Assert.Equal(Printed, family.TryRender(reading));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!));
        Assert.Equal(new TriggerDef.SpellCast(TriggerPlayer.APlayer, null), frame.When);
        Assert.Equal(new EffectDef.PutCounters(new Affected.ThisObject("this creature"),
            CounterType.PlusOnePlusOne, 1), frame.Effect);
        Assert.False(frame.Optional);
        Assert.Empty(frame.Targets);
    }

    [Theory]
    [InlineData("Station\n4+ | Flying\n", "")]
    [InlineData("STATION 4+\n", "")]
    [InlineData("Station\n4+ | ", "")]
    [InlineData("This creature has \"Flying\n", "\nHaste\".")]
    [InlineData("Choose one —\n• ", "")]
    [InlineData("", " Draw a card.")]
    public void DoesNotDetachAClauseFromItsPrintedParagraph(string before, string after)
    {
        var card = Host(before + Printed + after);
        Assert.Null(new TriggeredLineFamily().Read(card, Printed));
    }

    [Theory]
    [InlineData("\"", "\"")]
    [InlineData("“", "”")]
    public void OnlyTheExactOrdinaryOccurrenceOfAnAmbiguousCastTriggerReads(string open, string close)
    {
        var family = new TriggeredLineFamily();
        var grant = $"Other creatures you control have {open}Flying.\n{Printed}\nHaste.{close}";
        foreach (var text in new[] { $"{Printed}\n{grant}", $"{grant}\n{Printed}" })
        {
            var card = Host(text);
            var identical = PrintedLines.Of(card).Where(line => line.Text == Printed).ToArray();
            Assert.Equal(2, identical.Length);
            var ordinary = Assert.Single(identical, LineText.IsUnconditional);
            var quoted = Assert.Single(identical, line => !LineText.IsUnconditional(line));

            Assert.Null(family.Read(card, Printed));
            Assert.NotNull(family.Read(card, ordinary));
            Assert.Null(family.Read(card, quoted));
        }
    }

    [Theory]
    [InlineData("an opponent casts a spell", "put a +1/+1 counter on this creature")]
    [InlineData("a player casts a creature spell", "put a +1/+1 counter on this creature")]
    [InlineData("a player casts a spell", "put two +1/+1 counters on this creature")]
    [InlineData("a player casts a spell", "put a +1/+1 counter on target creature")]
    [InlineData("a player casts a spell", "if you control a creature with power 4 or greater, put a +1/+1 counter on this creature")]
    public void TheProductClaimsOtherMandatoryCastCounters(string trigger, string effect)
    {
        var text = $"Whenever {trigger}, {effect}.";
        var reading = new TriggeredLineFamily().Read(Host(text), text);
        Assert.NotNull(reading);
        Assert.StartsWith(WatchedEventPartition.Name + ";", reading.Parameters);
    }

    [Theory]
    [InlineData("a player casts a spell", "put a +1/+1 counter on target creature. Do this only once each turn")]
    [InlineData("a player casts a spell", "if that spell is red, put a +1/+1 counter on this creature")]
    public void DoesNotClaimOtherMandatoryCastInstructions(string trigger, string effect)
    {
        var text = $"Whenever {trigger}, {effect}.";
        Assert.Null(new TriggeredLineFamily().Read(Host(text), text));
    }

    [Fact]
    public void OptionalCastCounterKeepsItsExistingPartition()
    {
        var family = new TriggeredLineFamily();
        const string text = "Whenever a player casts a spell, you may put a +1/+1 counter on this creature.";
        var reading = family.Read(Host(text), text);
        Assert.NotNull(reading);
        Assert.StartsWith(TriggeredLineFamily.PlayerCastCounter + ";", reading.Parameters);
        Assert.True(Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!)).Optional);
    }

    private static CardEntity Host(string text) =>
        new() { Name = "Fixture Source", TypeLine = "Creature", OracleText = text };
}
