using Majik.TestSupport;
using Majik.Core.Abilities;
using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class SelfCostReductionFamilyWriterTests
{
    private static readonly SelfCostReductionFamily Family = new();

    [Theory]
    [InlineData("Broodstar", "affinity;artifact")]
    [InlineData("Spire Golem", "affinity;Island")]
    [InlineData("Memory Guardian", "affinity;artifact")]
    public void TheGeneratorReadsAndWritesAPrintedLine(string name, string parameters)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => Family.Read(row, l.RecordText) is not null);
        var reading = Family.Read(row, line.RecordText)!;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line.RecordText);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<CostModifierDef>()
            .Which.Should().Match<CostModifierDef>(f => f.Lifetime == ModifierLifetime.ThisSpell
                && f.Operation == CostOperation.Reduce && f.Pips == default && f.Amount is CostZoneAmount);

        DefinitionSource.Write(Written(row)).Should().Contain("new CostZoneAmount(").And.NotContain(line.Text);
    }

    [Theory]
    [InlineData("Frogmite", "Affinity")]
    [InlineData("Curtains' Call", "Undaunted")]
    public void TheBuiltCardCarriesItsPrintedKeyword(string name, string keyword)
    {
        using var game = new TestGame();

        var card = game.Game.CreateCard(game.Alice, name);

        card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(k => k.Keyword == keyword);
    }

    [Theory]
    [InlineData("Affinity for artifacts", "affinity;artifact")]
    [InlineData("Affinity for artifact creatures", "affinity;artifact creature")]
    [InlineData("Affinity for Equipment", "affinity;Equipment")]
    [InlineData("Affinity for Plains", "affinity;Plains")]
    [InlineData("Affinity for Elves", "affinity;Elf")]
    [InlineData("Affinity for Allies", "affinity;Ally")]
    [InlineData("Affinity for planeswalkers", "affinity;planeswalker")]
    [InlineData("Undaunted", "undaunted")]
    [InlineData("This spell costs {1} less to cast for each creature you control.", "per-permanent;1;creature;you")]
    [InlineData("This spell costs {2} less to cast for each Dragon you control.", "per-permanent;2;Dragon;you")]
    [InlineData("This spell costs {1} less to cast for each creature on the battlefield.", "per-permanent;1;creature;all")]
    [InlineData("This spell costs {1} less to cast for each creature you control with power 4 or greater.",
        "per-permanent;1;creature;you;4")]
    [InlineData("This spell costs {X} less to cast, where X is the total power of creatures you control.",
        "total;power;creature")]
    [InlineData("This spell costs {X} less to cast, where X is the total mana value of artifacts you control.",
        "total;mana value;artifact")]
    public void ALineReadsAndPrintsBack(string text, string parameters)
    {
        var row = Row("Zz Fixture", text: text);
        var reading = Family.Read(row, text)!;
        reading.Parameters.Should().Be(parameters);
        reading.Parameters.Should().NotContain(",");
        Family.TryRender(reading).Should().Be(text);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);

        var frame = Family.Define(reading)!.Value.Single();
        var writer = (IAbilitySourceWriter)Family;
        writer.TryWriteAbility(frame, "First")!.Value.Call.Should().Be(writer.TryWriteAbility(frame, "Second")!.Value.Call);
    }

    [Theory]
    [InlineData("Affinity for outlaws")]
    [InlineData("Affinity for tokens")]
    [InlineData("Affinity for historic permanents")]
    [InlineData("Affinity for snow lands")]
    [InlineData("Affinity for blue")]
    [InlineData("Affinity for instants")]
    [InlineData("Affinity for nonlands")]
    [InlineData("Affinity for Time Lords")]
    [InlineData("This spell costs {1} less to cast for each permanent you control.")]
    [InlineData("This spell costs {1} less to cast for each creature in your party.")]
    [InlineData("This spell costs {1} less to cast for each creature card in your graveyard.")]
    [InlineData("This spell costs {1} less to cast for each attacking creature you control.")]
    [InlineData("This spell costs {1} less to cast for each tapped creature you control.")]
    [InlineData("This spell costs {1} less to cast for each creature your opponents control.")]
    [InlineData("This spell costs {1} less to cast for each opponent.")]
    [InlineData("This spell costs {0} less to cast for each creature you control.")]
    [InlineData("This spell costs {1}{U} less to cast for each creature you control.")]
    [InlineData("This spell costs {1} more to cast for each creature you control.")]
    [InlineData("This spell costs {1} less to cast if you control a Wizard.")]
    [InlineData("Spells you cast have affinity for artifacts.")]
    [InlineData("Affinity for artifacts. Draw a card.")]
    [InlineData("This spell costs {1} less to cast for each creature you control with power 04 or greater.")]
    [InlineData("This spell costs {X} less to cast, where X is the greatest power among creatures you control.")]
    [InlineData("This spell costs {X} less to cast, where X is the total toughness of creatures you control.")]
    public void NeighboringLinesAreRefused(string line) => Family.Read(Row("Zz Fixture", text: line), line).Should().BeNull();

    [Theory]
    [InlineData("")]
    [InlineData("affinity")]
    [InlineData("affinity;")]
    [InlineData("affinity;artifacts")]
    [InlineData("affinity;Artifact")]
    [InlineData("affinity;artifact;x")]
    [InlineData("undaunted;1")]
    [InlineData("per-permanent;0;creature;you")]
    [InlineData("per-permanent;01;creature;you")]
    [InlineData("per-permanent;1;creature")]
    [InlineData("per-permanent;1;creature;opponents")]
    [InlineData("per-permanent;1;creature;all;4")]
    [InlineData("per-permanent;1;creature;you;0")]
    [InlineData("total;toughness;creature")]
    [InlineData("total;power")]
    public void NoncanonicalParametersNeitherPrintNorDefine(string parameters)
    {
        var reading = new LineReading(SelfCostReductionFamily.FamilyName, parameters);
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    [Fact]
    public void OnlyTheExactFrameIsWritten()
    {
        var writer = (IAbilitySourceWriter)Family;
        var amount = new CostZoneAmount(CostZoneScope.Own, CostZoneMeasure.Count, new CostSpellFilter.Type(CardType.Artifact));
        var frame = (CostModifierDef)Family.Define(new LineReading(SelfCostReductionFamily.FamilyName, "affinity;artifact"))!.Value.Single();
        writer.TryWriteAbility(frame, "First").Should().NotBeNull();
        CostModifierDef[] mutants =
        [
            frame with { Generic = 2 },
            frame with { Generic = 0 },
            frame with { Pips = new CostPips(Blue: 1) },
            frame with { Lifetime = ModifierLifetime.Battlefield },
            frame with { Caster = AffectedCaster.Any },
            frame with { Condition = CostCondition.OutsideCastersTurn },
            frame with { Operation = CostOperation.Increase },
            frame with { Filter = new CostSpellFilter.Type(CardType.Creature) },
            frame with { Amount = null },
            frame with { Amount = new CostAmount.SpellsCast(CostSpellHistory.Any) },
            frame with { Amount = amount with { Zone = ZoneType.Graveyard } },
            frame with { Amount = amount with { AtLeast = 1 } },
            frame with { Amount = amount with { Scope = CostZoneScope.Opponents } },
            frame with { Amount = amount with { Filter = new CostSpellFilter.Color(ManaColor.Blue) } },
            frame with { SourceParagraph = new FaceParagraph(1, "Affinity for artifacts") },
            frame with { PrintedKeyword = CostKeyword.Undaunted },
        ];
        foreach (var mutant in mutants) writer.TryWriteAbility(mutant, "First").Should().BeNull(mutant.ToString());
    }
}
