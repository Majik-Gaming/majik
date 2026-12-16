using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's definition form and writer")]
public sealed class AttackPermissionThisTurnWriterTests
{
    private static readonly AttackPermissionThisTurnFamily Family = new();
    private const string Permission = "can attack this turn as though it didn't have defender";

    [Theory]
    [InlineData("Mirror Wall", "activated;{W};;;")]
    [InlineData("Mobile Fort", "beside;{3};+3/-1;;Activate only once each turn.")]
    [InlineData("Walking Wall", "beside;{3};+3/-1;;Activate only once each turn.")]
    [InlineData("Wall of Wonder", "beside;{2}{U}{U};+4/-4;;")]
    [InlineData("Roving Keep", "beside;{7};+2/+0;trample;")]
    public void TheDefinitionAndCitationPreserveTheWholeFrame(string name, string parameters)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => l.Text.Contains(Permission));
        var written = Written(row);
        var citation = written.Lines.Single(l => l.Citation?.StartsWith("family:attack-permission-this-turn(") == true).Citation;

        citation.Should().Be($"family:attack-permission-this-turn({parameters})");
        var reading = Family.Uncite(citation!, row)!;
        Family.TryRender(reading).Should().Be(line.Text);
        var frame = Grammar.Engine.ReadLine<ActivatedAbilityDef>(line.Text, row, out _);
        written.Definition.Faces[0].Abilities.OfType<ActivatedAbilityDef>().Should().ContainSingle().Which.Should().Be(frame);
        Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().Be(frame);
        DefinitionSource.Write(written).Should().Contain("new EffectDef.AttackAsThoughNoDefender(");
    }

    /// <summary>The printed "-0" keeps its sign, and a subject that is neither "this creature" nor the card's own name is
    /// not written: a generated file holds no rules text.</summary>
    [Theory]
    [InlineData("This creature", true)]
    [InlineData("Fixture", true)]
    [InlineData("This artifact creature", false)]
    public void TheWriterSpellsTheSubjectAndASignedZero(string subject, bool written)
    {
        var line = $"{{W}}: {subject} gets +2/-0 until end of turn and {Permission}.";
        var row = Row("Fixture", text: line);
        if (Family.Read(row, line) is not { } reading)
        {
            written.Should().BeFalse();
            return;
        }

        Family.TryRender(reading).Should().Be(line);
        var call = ((IAbilitySourceWriter)Family).TryWriteAbility(Family.Define(reading)!.Value.Single(), "Fixture");
        (call is not null).Should().Be(written);
    }

    [Theory]
    [InlineData("{W}: This creature can attack this turn as though they didn't have defender.")]
    [InlineData("{W}: This creature gets +2/+0 until end of turn. It " + Permission + ".")]
    [InlineData("{W}: This creature gets +2/+0 for as long as it's attacking and " + Permission + ".")]
    [InlineData("{W}: This creature gets +2/+0 until end of turn and target creature " + Permission + ".")]
    [InlineData("{W}: Any number of target creatures " + Permission + ".")]
    [InlineData("{W}: Creatures you control with defender can attack this turn as though they didn't have defender.")]
    [InlineData("{W}: Target creature " + Permission + ".")]
    [InlineData("{W}, {T}: This creature " + Permission + ".")]
    [InlineData("Flavor — {W}: This creature " + Permission + ".")]
    [InlineData("{W}: This creature " + Permission + ". Activate only as a sorcery.")]
    [InlineData("This creature can attack as though it didn't have defender.")]
    public void OtherShapesAreOutsideThisFamily(string line) => Family.Read(Row("Fixture", text: line), line).Should().BeNull();

    [Theory]
    [InlineData("Target creature " + Permission, true)]
    [InlineData("This creature " + Permission, true)]
    [InlineData("This creature " + Permission + " if able", false)]
    [InlineData("Two target creatures " + Permission, false)]
    public void TheEffectReadsExactlyOneSubject(string text, bool reads)
    {
        var session = Grammar.Engine.Start(Row("Fixture"));
        var effect = session.Read<EffectDef.AttackAsThoughNoDefender>(NodeKind.Effect, new Phrase(text));
        (effect is not null).Should().Be(reads);
        if (effect is not null)
            session.Render(NodeKind.Effect, effect).Should().BeEquivalentTo(text);
    }

    [Fact]
    public void TheCompoundReadsAndRendersInPrintedOrder()
    {
        const string pump = "This creature gets +2/+0 and gains trample until end of turn";
        var text = pump + ". It " + Permission;
        var session = Grammar.Engine.Start(Row("Fixture"));
        var ordinary = session.Read<EffectDef.Sequence>(NodeKind.Effect, new Phrase(pump))!;
        ordinary.Steps.Should().HaveCount(2);
        session.Render(NodeKind.Effect, ordinary).Should().BeEquivalentTo(pump);
        var compound = session.Read<EffectDef.Sequence>(NodeKind.Effect, new Phrase(text))!;
        compound.Steps.Select(step => step.GetType()).Should().Equal(typeof(EffectDef.ModifyPt),
            typeof(EffectDef.GrantKeywords), typeof(EffectDef.AttackAsThoughNoDefender));
        session.Render(NodeKind.Effect, compound).Should().BeEquivalentTo(text);
        var reversed = new EffectDef.Sequence(new Seq<EffectDef>(compound.Steps.Reverse()));
        Action render = () => session.Render(NodeKind.Effect, reversed);
        render.Should().Throw<InvalidOperationException>();
    }
}
