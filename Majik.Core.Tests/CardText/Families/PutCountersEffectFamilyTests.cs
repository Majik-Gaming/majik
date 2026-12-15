using FluentAssertions;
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
    [InlineData("put a +1/+1 counter on each creature you control")]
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
