using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class PayAndTapTargetProof : WholeLineProof<PayAndTapTargetFamily>
{
    private const string Original = "original";

    protected override CardEntity Host(LineReading node) => node.Rest is null
        ? new CardEntity { Name = "Tap fixture", TypeLine = "Creature — Human Wizard", OracleText = Family.TryRender(node) }
        : EmbeddedCardRepository.Shared.GetByName("Giant Killer // Chop Down")!;

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts[Original] = node;
        scene.Facts["target"] = scene.Game.Place(scene.Game.Bob, "Grizzly Bears");
        scene.Facts["bystander"] = scene.Game.Place(scene.Game.Alice, "Hill Giant");
        scene.Game.Place(scene.Game.Alice, "Plains");
        scene.Game.SetTurn(scene.Game.Bob);
    }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine) =>
        PlayFrame(node, scene, omitLine ? null : (ActivatedAbilityDef)Family.Define(node)!.Value.Single());

    internal static Task PlayFrame(LineReading node, Scene scene, ActivatedAbilityDef? frame)
    {
        var original = (LineReading)scene.Facts[Original]!;
        scene.Facts["played"] = node;
        var definition = CardDefinition.Creature("Tap ability subject", "{W}", 2, 2);
        if (frame is not null) definition.WithAbility(frame);
        var source = scene.Game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition.Build(), scene.You));
        source.ClearSummoningSickness();
        return PayAndTapTargetProofTests.Play(scene.Game, scene.You, source, (Permanent)scene.Facts["target"]!,
            (Permanent)scene.Facts["bystander"]!, original.Parameters[..original.Parameters.IndexOf(';')]);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        ((LineReading)scene.Facts["played"]!).Rest.Should().Be(node.Rest, "the reading retains its printed face");

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var mana = node.Parameters[..node.Parameters.IndexOf(';')];
        var suffix = node.Parameters[mana.Length..];
        var firstSymbolEnd = mana.IndexOf('}');
        var increased = int.TryParse(mana.AsSpan(1, firstSymbolEnd - 1), out var amount)
            ? $"{{{amount + 1}}}{mana[(firstSymbolEnd + 1)..]}"
            : "{1}" + mana;
        yield return node with { Parameters = increased + suffix };
        yield return node with { Parameters = "{R}" + suffix };
        yield return node with { Parameters = mana + ";untap;creature" };
        yield return node with { Parameters = mana + ";tap;land" };
        if (node.Rest is not null) yield return node with { Rest = "Chop Down" };
    }
}

public sealed partial class PayAndTapTargetProofTests
{
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task EveryDistinctReadingRunsItsPrintedCostsAndEffect()
    {
        var proof = ProofRunner.For(new PayAndTapTargetProof());
        var cases = proof.Cases.ToArray();
        cases.Should().HaveCount(13);
        foreach (var reading in cases) await proof.Baseline(reading);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProofRejectsADroppedTapCostOrWrongTargetSlot(bool dropTap)
    {
        var proof = new PayAndTapTargetProof();
        var reading = Family.Read(null, "{2}{W}, {T}: Tap target creature.")!;
        using var scene = new Scene();
        proof.Arrange(reading, scene);
        var frame = PayAndTapTargetFamily.Frame("{2}{W}");
        var broken = new ActivatedAbilityDef(
            dropTap ? new Seq<CostDef>([frame.Costs[0]]) : frame.Costs,
            frame.Targets, dropTap ? frame.Effect : new EffectDef.Tap(new Affected.Target(1)), frame.Timing);
        var play = () => PayAndTapTargetProof.PlayFrame(reading, scene, broken);
        await play.Should().ThrowAsync<Xunit.Sdk.XunitException>();
    }

    [Fact]
    public void SourceWriterRejectsFlagsThatItsBuilderDoesNotEmit()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Blinding Mage")!;
        var generated = DefinitionGenerator.Generate(row).Card!;
        var ability = PayAndTapTargetFamily.Frame("{W}") with { Boast = true };
        var definition = CardDefinition.Creature(row.Name, "{1}{W}", 1, 2).WithAbility(ability).Build();

        Action write = () => DefinitionSource.Write(generated with { Definition = definition });
        write.Should().Throw<NotSupportedException>();
    }
}
