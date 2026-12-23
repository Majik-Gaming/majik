using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6120 — "put a +1/+1 counter on target creature" as an effect node: the words it reads and the ones it does not
/// (CR 122.1a, 115.1), each node rendered back to the words it was read from.</summary>
[Trait("NotAGuard", "unit tests of one node family's reader and render")]
public sealed class PutCountersEffectFamilyTests
{
    private static (EffectDef.PutCounters? Node, IReadOnlyList<TargetSpec> Targets, string? Written) Read(string phrase)
    {
        var session = Grammar.Engine.Start();
        var node = session.Read<EffectDef.PutCounters>(NodeKind.Effect, new Phrase(phrase));
        if (node is null) return (null, session.Targets, null);
        var renderer = Grammar.Engine.Start();
        renderer.UseTargets(session.Targets);
        return (node, session.Targets, renderer.Render(NodeKind.Effect, node));
    }

    [Theory]
    [InlineData("put a +1/+1 counter on target creature", 1)]
    [InlineData("put two +1/+1 counters on target creature", 2)]
    [InlineData("put three +1/+1 counters on target creature", 3)]
    [InlineData("put four +1/+1 counters on target creature", 4)]
    [InlineData("put five +1/+1 counters on target creature", 5)]
    public void ANumberOfCounters_OnATarget_IsReadAndRenderedBack(string phrase, int count)
    {
        var (node, targets, written) = Read(phrase);

        node.Should().Be(new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, count));
        targets.Should().ContainSingle().Which.Should().Be(TargetSpec.CreaturePermanent);
        written.Should().Be(phrase);
    }

    [Fact]
    public void AnotherTargetPhrase_IsTheGrammarsToRead_AndTheSlotIsTheFirst()
    {
        var (node, targets, written) = Read("put a +1/+1 counter on target creature you control");

        node.Should().NotBeNull();
        node!.Who.Should().Be(new Affected.Target(0));
        targets.Should().ContainSingle().Which.Should().NotBe(TargetSpec.CreaturePermanent);
        written.Should().Be("put a +1/+1 counter on target creature you control");
    }

    [Theory]
    [InlineData("put a +1/+1 counter on it", "it", 1)]
    [InlineData("put two +1/+1 counters on this creature", "this creature", 2)]
    public void APrintedSourceReferenceCreatesNoTarget(string phrase, string self, int count)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature" };
        var session = Grammar.Engine.Start(card);
        var node = session.Read<EffectDef.PutCounters>(NodeKind.Effect, new Phrase(phrase, card, Referent.Source));

        node.Should().Be(new EffectDef.PutCounters(new Affected.ThisObject(self), CounterType.PlusOnePlusOne, count));
        session.Targets.Should().BeEmpty();
        session.Render(NodeKind.Effect, node!).Should().Be(phrase);
    }

    [Fact]
    public void ATriggeringPermanentReferenceCreatesNoTarget()
    {
        const string phrase = "put a +1/+1 counter on it";
        var session = Grammar.Engine.Start();
        var node = session.Read<EffectDef.PutCounters>(NodeKind.Effect, new Phrase(phrase, Referent: Referent.TriggeringPermanent));

        node.Should().Be(new EffectDef.PutCounters(new Affected.TriggeringPermanent(), CounterType.PlusOnePlusOne, 1));
        session.Targets.Should().BeEmpty();
        session.Render(NodeKind.Effect, node!).Should().Be(phrase);
    }

    [Theory]
    [InlineData("put a +1/+1 counter on it", Referent.None)]
    [InlineData("put a +1/+1 counter on target creature each", Referent.Source)]
    [InlineData("put a +1/+1 counter on this creature and target creature each", Referent.Source)]
    [InlineData("put a -1/-1 counter on it", Referent.TriggeringPermanent)]
    [InlineData("put six +1/+1 counters on it", Referent.Source)]
    [InlineData("put two +1/+1 counter on it", Referent.Source)]
    [InlineData("put a +1/+1 counter on it and draw a card", Referent.Source)]
    public void ARejectedReadingLeavesNoTargetSlot(string phrase, Referent referent)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature" };
        var session = Grammar.Engine.Start(card);

        session.Read<EffectDef.PutCounters>(NodeKind.Effect, new Phrase(phrase, card, referent)).Should().BeNull();
        session.Targets.Should().BeEmpty();
    }

    // CR 608.2c: a group is picked as the effect resolves, so it declares no target.
    [Theory]
    [InlineData("put a +1/+1 counter on each creature you control", 1)]
    [InlineData("put a +1/+1 counter on each other creature you control", 1)]
    [InlineData("put two +1/+1 counters on each creature you control", 2)]
    [InlineData("put a +1/+1 counter on each Goblin you control", 1)]
    [InlineData("put a +1/+1 counter on each attacking creature", 1)]
    public void AGroup_IsReadRenderedBack_AndWrittenAsAnEqualRecord(string phrase, int count)
    {
        var (node, targets, written) = Read(phrase);

        node.Should().NotBeNull();
        node!.Counter.Should().Be(CounterType.PlusOnePlusOne);
        node.Count.Should().Be(count);
        node.Who.Should().BeOfType<Affected.Each>().Which.Distributive.Should().BeTrue();
        targets.Should().BeEmpty();
        written.Should().Be(phrase);
        var writer = new DefinitionSourceWriter("Fixture");
        node.SourceIn(writer).Should().NotBeNull();
    }

    [Theory]
    [InlineData("put a +1/+1 counter on enchanted creature", Attachment.Enchanted)]
    [InlineData("put two +1/+1 counters on equipped creature", Attachment.Equipped)]
    public void AnAttachedCreature_IsReadAndRenderedBack(string phrase, Attachment attachment)
    {
        var (node, targets, written) = Read(phrase);

        node.Should().NotBeNull();
        node!.Who.Should().Be(new Affected.AttachedHost(attachment));
        targets.Should().BeEmpty();
        written.Should().Be(phrase);
    }

    [Theory]
    [InlineData("put a -1/-1 counter on target creature", false, 1)]
    [InlineData("put three -1/-1 counters on each of up to two target creatures", true, 3)]
    public void NegativeCountersRoundTrip(string phrase, bool distributive, int count)
    {
        var (node, targets, written) = Read(phrase);

        node.Should().Be(new EffectDef.PutCounters(new Affected.Target(0, distributive), CounterType.MinusOneMinusOne, count));
        node!.Intent.Should().Be(Majik.Core.Cards.BotIntent.Removal);
        targets.Should().ContainSingle().Which.Max.Should().Be(distributive ? 2 : 1);
        written.Should().Be(phrase);
    }

    // CR 122.1b: a keyword counter is named by its keyword, in lower case, with "an" before a vowel.
    [Theory]
    [InlineData("put a flying counter on target creature", 1, "Flying")]
    [InlineData("put two first strike counters on target creature", 2, "First strike")]
    [InlineData("put a double strike counter on target creature", 1, "Double strike")]
    [InlineData("put an indestructible counter on target creature", 1, "Indestructible")]
    [InlineData("put a vigilance counter on target creature", 1, "Vigilance")]
    public void AKeywordCounter_IsReadByItsKeyword_AndRenderedBack(string phrase, int count, string keyword)
    {
        var (node, _, written) = Read(phrase);

        node.Should().NotBeNull();
        node!.Counter.Name.Should().Be(keyword);
        node.Count.Should().Be(count);
        written.Should().Be(phrase);
    }

    [Theory]
    [InlineData("put a decayed counter on target creature")]
    [InlineData("put an exalted counter on target creature")]
    [InlineData("put a Flying counter on target creature")]
    [InlineData("put an flying counter on target creature")]
    [InlineData("put a indestructible counter on target creature")]
    [InlineData("put two flying counter on target creature")]
    [InlineData("put a first-strike counter on target creature")]
    [InlineData("put a flying flying counter on target creature")]
    public void ACounterThatIsNoKeywordTheFamilyReads_IsRefused(string phrase) => Read(phrase).Node.Should().BeNull();

    [Fact]
    public void EveryKeywordCounterTheFamilyReads_HasAStaticNamedForItInTheCounterType()
    {
        foreach (var keyword in new[] { "flying", "first strike", "double strike", "deathtouch", "haste", "hexproof", "indestructible",
            "lifelink", "menace", "reach", "shadow", "trample", "vigilance" })
        {
            var (node, _, _) = Read($"put {(keyword[0] == 'i' ? "an" : "a")} {keyword} counter on target creature");
            var identifier = string.Concat(keyword.Split(' ').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

            typeof(CounterType).GetField(identifier)!.GetValue(null).Should().Be(node!.Counter, keyword);
        }
    }

    [Theory]
    [InlineData("put a +1/+1 counters on target creature")]
    [InlineData("put two +1/+1 counter on target creature")]
    [InlineData("put an +1/+1 counter on target creature")]
    [InlineData("put 1 +1/+1 counter on target creature")]
    [InlineData("put one +1/+1 counter on target creature")]
    [InlineData("put zero +1/+1 counters on target creature")]
    [InlineData("put six +1/+1 counters on target creature")]
    [InlineData("put X +1/+1 counters on target creature")]
    [InlineData("put a shield counter on target creature")]
    [InlineData("put on target creature")]
    [InlineData("put a +1/+1 counter")]
    [InlineData("put a +1/+1 counter on")]
    [InlineData("put a +1/+1 counter on this creature")]
    [InlineData("put a -1/-1 counter on each creature you control")]
    [InlineData("put a flying counter on each creature you control")]
    [InlineData("put a +1/+1 counter on creatures you control")]
    [InlineData("put a +1/+1 counter on all creatures you control")]
    [InlineData("put a +1/+1 counter on each creature you control and draw a card")]
    [InlineData("put a flying counter on enchanted creature")]
    [InlineData("put a +1/+1 counter on that creature")]
    [InlineData("put a +1/+1 counter on each of creatures you control")]
    [InlineData("put a +1/+1 counter on up to two target creatures")]
    [InlineData("put a +1/+1 counter on each of up to two  target creatures")]
    [InlineData("put a +1/+1 counter on each of target creature")]
    [InlineData("put a +1/+1 counter on up to two target creatures each")]
    [InlineData("put a +1/+1 counter on target creature and you gain 1 life")]
    [InlineData("Put a +1/+1 counter on target creature")]
    [InlineData("remove a +1/+1 counter from target creature")]
    public void WordsThatMakeAnotherInstruction_AreNotRead(string phrase)
    {
        Read(phrase).Node.Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public void ACountThatHasNoPrintedWording_CannotBeRendered(int count)
    {
        var node = new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, count);
        var renderer = Grammar.Engine.Start();
        renderer.UseTargets([TargetSpec.CreaturePermanent]);

        var write = () => renderer.Render(NodeKind.Effect, node);

        write.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AKindAndASubjectItDoesNotRead_CannotBeRendered()
    {
        var renderer = Grammar.Engine.Start();
        renderer.UseTargets([TargetSpec.CreaturePermanent]);
        var other = new EffectDef.PutCounters(new Affected.Target(0), CounterType.Charge, 1);
        var distributive = new EffectDef.PutCounters(new Affected.Target(0, Distributive: true), CounterType.PlusOnePlusOne, 1);
        var self = new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, 1);

        foreach (var node in new[] { other, distributive, self })
            ((Func<string>)(() => renderer.Render(NodeKind.Effect, node))).Should().Throw<InvalidOperationException>();
    }
}
