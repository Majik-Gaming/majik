using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class DestroySeveralTargetsWriterTests
{
    private const string Printed = "Destroy target artifact, target creature, target enchantment, and target land.";
    private static readonly DestroySeveralTargetsFamily Family = new();
    private static readonly IAbilitySourceWriter Writer = Family;

    [Theory]
    [InlineData("Decimate", "artifact;creature;enchantment;land")]
    [InlineData("Spiteful Blow", "creature;land")]
    [InlineData("Stomp and Howl", "artifact;enchantment")]
    public void APrintedLineRoundTripsWithIndependentRequiredSlots(string name, string parameters)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.RecordText.StartsWith("Destroy target ", StringComparison.Ordinal));
        var reading = Assert.IsType<LineReading>(Family.Read(card, line.RecordText));
        Assert.Equal(parameters, reading.Parameters);
        Assert.Equal(LineText.Bare(line.RecordText), Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading)));

        var spell = Assert.IsType<SpellDef>(Family.DefineSpell(reading));
        var kinds = parameters.Split(';');
        Assert.Equal(kinds.Select(kind => $"target {kind}"), spell.Targets.Select(target => target.Description));
        Assert.All(spell.Targets, target =>
        {
            Assert.Equal(1, target.Min);
            Assert.Equal(1, target.Max);
            Assert.Null(target.Rules.DistinctFromRequest);
        });
        var destroy = Assert.IsType<EffectDef.Destroy>(spell.Effect);
        var group = Assert.IsType<Affected.TargetGroup>(destroy.Who);
        Assert.Equal(Enumerable.Range(0, kinds.Length), group.Slots);
        var call = Writer.TryWriteSpell(spell, name);
        Assert.NotNull(call);
        Assert.Equal(kinds.Length, call.Value.Call.Split('\n').Count(line => line.TrimStart().StartsWith("targets.Target(", StringComparison.Ordinal)));
        Assert.Contains($"new EffectDef.Destroy(new Affected.TargetGroup(Seq.Of({string.Join(", ", group.Slots)})))", call.Value.Call);
        Assert.Null(Writer.TryWriteSpell(new SpellDef(spell.Targets, new EffectDef.Destroy(new Affected.Target(0))), name));
    }

    [Theory]
    [InlineData("Destroy target artifact, creature, enchantment, and land.")]
    [InlineData("Destroy target artifact or target creature.")]
    [InlineData("Destroy up to one target artifact and target enchantment.")]
    [InlineData("Destroy target tapped creature and target land.")]
    [InlineData("Destroy target creature and target instant.")]
    [InlineData("Destroy target artifact and target creature. Draw a card.")]
    [InlineData("{1}: Destroy target creature and target land.")]
    public void TheReaderRejectsDifferentSpellStructures(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", OracleText = text };
        Assert.Null(Family.Read(card, text));
    }

    [Theory]
    [InlineData("Choose one —\n• ")]
    [InlineData("When this enters, it gains \"\n")]
    [InlineData("Station\n4+ | ")]
    public void AStandaloneLookingPhraseCannotBindInsideAnotherAbility(string prefix)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", OracleText = prefix + Printed };
        Assert.Null(Family.Read(card, Printed));
    }
}
