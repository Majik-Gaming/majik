using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6569 — the effect "create a Treasure token" / "investigate" over the whole pool: every printed paragraph an activated or a
/// triggered frame reads with it renders back as printed and is read whole by at most one family. The triggered line
/// family claims exactly the damage-counted Treasure lines played by <see cref="CombatDamageTokensInAGameTests"/>.
/// </summary>
[Trait("Category", "Guard")]
public sealed class PredefinedTokensEffectPoolGuardTests(ITestOutputHelper output)
{
    /// <summary>What the frames read today, as a floor: it only rises.</summary>
    private const int ActivatedFloor = 30;
    private const int TriggeredFloor = 60;

    private sealed record Reading(string Card, int Line, string Text, string Recorded, string Frame,
        EffectDef.CreatePredefinedTokens Effect, string? Rendered, bool IsCombatDamageTreasure = false);

    private static IReadOnlyList<Reading> Readings()
    {
        var found = new List<Reading>();
        var combatDamageTreasure = new CombatDamageTokensPartition();
        foreach (var card in AbilityCatalog.Pool())
        foreach (var line in PrintedLines.Of(card).Where(l => l.Number > 0 && !l.IsModal))
        {
            var text = LineText.Bare(line.Text);
            if (Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, card, out var activated) is { Effect: EffectDef.CreatePredefinedTokens a } frame)
                found.Add(new(card.Name, line.Number, text, LineText.Bare(line.RecordText), "activated", a, Print(activated, frame)));
            else if (Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, card, out var triggered) is { Effect: EffectDef.CreatePredefinedTokens t } when)
                found.Add(new(card.Name, line.Number, text, LineText.Bare(line.RecordText), "triggered", t,
                    Print(triggered, when), combatDamageTreasure.Accepts(when)));
        }
        return found;
    }

    private static string? Print(Grammar.Session session, AbilityDef frame)
    {
        var printer = Grammar.Engine.Start();
        printer.UseTargets(frame is ActivatedAbilityDef a ? [.. a.Targets] : frame is TriggeredAbilityDef t ? [.. t.Targets] : []);
        return printer.Render(NodeKind.Ability, frame);
    }

    [Fact]
    public void EveryParagraphTheFramesReadWithIt_RendersBackAsPrinted()
    {
        var readings = Readings();
        output.WriteLine($"{readings.Count} paragraphs of {readings.Select(r => r.Card).Distinct().Count()} cards: "
            + string.Join(", ", readings.GroupBy(r => r.Frame).Select(g => $"{g.Key} {g.Count()}")));
        foreach (var token in readings.GroupBy(r => r.Effect.Investigate ? "investigate" : r.Effect.Token.Name).OrderByDescending(g => g.Count()))
            output.WriteLine($"  {token.Key}: {token.Count()}");

        readings.Count(r => r.Frame == "activated").Should().BeGreaterThanOrEqualTo(ActivatedFloor);
        readings.Count(r => r.Frame == "triggered").Should().BeGreaterThanOrEqualTo(TriggeredFloor);
        var wrong = readings.Where(r => r.Rendered != r.Text).Select(r => $"{r.Card}: {r.Text} => {r.Rendered}").ToList();
        wrong.Should().BeEmpty("a node that renders to other words than it was read from drops or adds a word");
    }

    [Fact]
    public void ALineAFrameReadsWithIt_IsReadWholeByNoMoreThanOneFamily()
    {
        var wholeBy = new List<string>();
        var proof = new TriggeredLineProof();
        foreach (var reading in Readings())
        {
            var card = EmbeddedCardRepository.Shared.GetByName(reading.Card)!;
            var families = DefinitionGenerator.Readers
                .Select(f => (Family: f, Reading: f.Read(card, reading.Recorded)))
                .Where(result => result.Reading is not null).ToList();
            var paragraph = $"{reading.Card}, line {reading.Line}: {reading.Text}";
            families.Should().HaveCountLessThanOrEqualTo(1, "{0} can be read whole by only one family", paragraph);

            var triggered = families.Where(result => result.Family is TriggeredLineFamily).ToList();
            if (reading.IsCombatDamageTreasure)
            {
                var claim = triggered.Should().ContainSingle("{0} belongs to the proved triggered family", paragraph).Which;
                proof.PartitionOf(claim.Reading!).Should().Be(CombatDamageTokensPartition.Name,
                    "{0} is played by the combat-damage Treasure games", paragraph);
            }
            else
            {
                // The watched events make tokens too ("dies, investigate"): their own games play those lines.
                triggered.Select(result => proof.PartitionOf(result.Reading!)).Should().OnlyContain(
                    partition => partition == WatchedEventPartition.Name,
                    "{0} is outside the proved combat-damage Treasure partition", paragraph);
            }

            wholeBy.AddRange(families.Select(result => result.Family.Id));
        }

        output.WriteLine($"{wholeBy.Count} of those paragraphs are read whole by a family: "
            + string.Join(", ", wholeBy.GroupBy(id => id).Select(g => $"{g.Key} {g.Count()}")));
    }
}
