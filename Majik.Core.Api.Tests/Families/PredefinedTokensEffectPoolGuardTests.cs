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
/// triggered frame reads with it renders back as printed, no paragraph is also a whole line of <see cref="PredefinedTokenFamily"/>
/// (a line is read whole by one family only), and no paragraph is claimed by the triggered line family, whose games do not
/// see tokens made yet. The numbers are printed for the pull request.
/// </summary>
[Trait("Category", "Guard")]
public sealed class PredefinedTokensEffectPoolGuardTests(ITestOutputHelper output)
{
    /// <summary>What the frames read today, as a floor: it only rises.</summary>
    private const int ActivatedFloor = 30;
    private const int TriggeredFloor = 60;

    private sealed record Reading(string Card, int Line, string Text, string Recorded, string Frame, EffectDef.CreatePredefinedTokens Effect, string? Rendered);

    private static IReadOnlyList<Reading> Readings()
    {
        var found = new List<Reading>();
        foreach (var card in AbilityCatalog.Pool())
        foreach (var line in PrintedLines.Of(card).Where(l => l.Number > 0 && !l.IsModal))
        {
            var text = LineText.Bare(line.Text);
            if (Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, card, out var activated) is { Effect: EffectDef.CreatePredefinedTokens a } frame)
                found.Add(new(card.Name, line.Number, text, LineText.Bare(line.RecordText), "activated", a, Print(activated, frame)));
            else if (Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, card, out var triggered) is { Effect: EffectDef.CreatePredefinedTokens t } when)
                found.Add(new(card.Name, line.Number, text, LineText.Bare(line.RecordText), "triggered", t, Print(triggered, when)));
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
        var wholeBy = new Dictionary<string, List<string>>();
        foreach (var reading in Readings())
        {
            var card = EmbeddedCardRepository.Shared.GetByName(reading.Card)!;
            var families = DefinitionGenerator.Readers.Where(f => f.Read(card, reading.Recorded) is not null).Select(f => f.Id).ToList();
            if (families.Count > 0) wholeBy[$"{reading.Card}: {reading.Text}"] = families;
        }

        output.WriteLine($"{wholeBy.Count} of those paragraphs are read whole by a family: "
            + string.Join(", ", wholeBy.Values.SelectMany(f => f).GroupBy(f => f).Select(g => $"{g.Key} {g.Count()}")));
        wholeBy.Where(w => w.Value.Count > 1).Should().BeEmpty("a line is read whole by one family only");
        var triggered = DefinitionGenerator.Readers.OfType<TriggeredLineFamily>().Select(f => f.Id).ToList();
        wholeBy.Values.SelectMany(f => f).Should().NotContain(triggered,
            "the triggered line family's games see no token made, so it claims no line with this effect (#6584)");
    }
}
