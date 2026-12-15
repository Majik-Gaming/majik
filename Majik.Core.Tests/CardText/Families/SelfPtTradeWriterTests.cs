using FluentAssertions;
using Majik.Console.Commands;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6076 — the writer of the mana-only self power and toughness trade (CR 602.2, 611.2c, 613.4c, 514.2), moved
/// with its family from the shared command tests. The activation needs `Majik.Core.Layers` and nothing else beyond the
/// envelope.</summary>
[Trait("NotAGuard", "unit tests of one family's writer, the command over a folder of its own")]
public sealed class SelfPtTradeWriterTests : IDisposable
{
    private readonly GeneratedFolder _generated = new();

    private string _folder => _generated.Path;

    public void Dispose() => _generated.Dispose();

    private (int Exit, string Output) Run(params string[] args) => _generated.Run(args);

    private string Read(string file) => _generated.Read(file);

    [Theory]
    [InlineData("Breathstealer", "{B}")]
    [InlineData("Flowstone Crusher", "{R}")]
    public void AFixedSelfTrade_GeneratesOneTypedActivation(string name, string cost)
    {
        var run = Run("--card", name);
        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var plan = GenerateDefinitionsCommand.Generate([card]);
        var definition = plan.Written.Should().ContainSingle().Subject.Definition;
        var frame = definition.Faces[0].Abilities.Should().ContainSingle().Subject.Should().BeOfType<ActivatedAbilityDef>().Subject;
        frame.Should().Be(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana(cost)), default,
            new EffectDef.ModifyPt(new Affected.ThisObject("This creature"), new QuantityDef.Fixed(1),
                new QuantityDef.Fixed(-1), DurationDef.UntilEndOfTurn), TimingDef.AnyTime));
        Read(Directory.GetFiles(_folder).Select(Path.GetFileName).Single()!).Should()
            .Contain("new EffectDef.ModifyPt(Affected.ThisObject.ThisCreature,").And.NotContain("\"This creature\"");
    }

    [Theory]
    [InlineData("Fixture the Guardian", "Fixture the Guardian", "new Affected.ThisObject(CardName)")]
    [InlineData("Fixture the Guardian", "Fixture", "new Affected.ThisObject(CardName[..7])")]
    [InlineData("Fixture the Guardian", "this permanent", "new Affected.ThisObject(\"this permanent\")")]
    public void TheSelfReference_IsWrittenAsTheLineHasIt(string card, string subject, string expected)
    {
        var row = Row(card, "Legendary Creature — Bird", text: $"{{B}}: {subject} gets +1/-1 until end of turn.");

        var text = FileOf(row);

        text.Should().Contain(expected).And.Contain("using Majik.Core.Layers;\n").And.NotContain("Targeting");
    }

    [Fact]
    public void ATradeWithoutAPrintedReference_HasNoWriter()
    {
        var bare = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{B}")), default,
            new EffectDef.ModifyPt(new Affected.ThisObject(null), new QuantityDef.Fixed(1), new QuantityDef.Fixed(-1), DurationDef.UntilEndOfTurn),
            TimingDef.AnyTime);

        var write = () => DefinitionSource.Write(Hand(bare));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }
}
