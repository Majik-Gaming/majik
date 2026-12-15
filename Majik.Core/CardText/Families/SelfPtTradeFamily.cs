using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>A mana-only activation exchanging power for toughness or vice versa on the same object
/// until cleanup (CR 602.2, 611.2c, 613.4c, 514.2).</summary>
public sealed partial class SelfPtTradeFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string PowerUp = "power-up";
    public const string ToughnessUp = "toughness-up";
    private const string Duration = " until end of turn.";

    [GeneratedRegex(@"\A(?<cost>(?:\{[^{}]+\})+): (?<self>[^\r\n""“”]+) gets (?<p>[+-][1-9][0-9]*)/(?<t>[+-][1-9][0-9]*) until end of turn\.\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    public SelfPtTradeFamily() : base("self-pt-trade", "CR 602.2", "CR 611.2c", "CR 613.4c", "CR 514.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#5971", Form = ProofForm.Scenarios, Partitions = [PowerUp, ToughnessUp] };

    private static bool Candidate(string line) => line.Contains(" gets ", StringComparison.Ordinal)
        && line.Contains(" until end of turn.", StringComparison.Ordinal) && line.Contains('/') && line.Contains(':');

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !Candidate(text)) return null;
        var line = LineText.Bare(text);
        string? face = null;
        if (!line.StartsWith('{'))
        {
            if (card.Faces.Count == 0) return null;
            var printed = PrintedLines.Of(card).FirstOrDefault(l => l.Face is not null && l.RecordText == line);
            if (printed is not { Section.Kind: SectionKind.None, IsModal: false }) return null;
            face = printed.Face;
            line = printed.Text;
        }
        else if (card.OracleText is not null && InSection(card, line)) return null;

        return ReadTrade(card, line) is { } trade
            ? new LineReading(Name, $"{trade.Cost};{Signed(trade.Power)};{Signed(trade.Toughness)}", trade.Self, face)
            : null;
    }

    private static bool InSection(CardEntity card, string line)
    {
        var conditional = false;
        foreach (var printed in PrintedLines.Of(card))
        {
            if (printed.Text == line && !printed.IsModal && printed.Section.Kind == SectionKind.None) return false;
            if (printed.Parts.Any(part => part.Text == line || (part.Section.Kind == SectionKind.Mode
                    && part.Text.StartsWith("• ", StringComparison.Ordinal) && part.Text.AsSpan(2).SequenceEqual(line))))
                conditional = true;
        }
        return conditional;
    }

    // The binder has already split the text and checked modal and section boundaries (CR 700.2, 711.2).
    internal static ActivatedAbilityDef? ReadFrame(CardEntity card, string line) => ReadTrade(card, line)?.ToFrame();

    private static Trade? ReadTrade(CardEntity card, string line)
    {
        if (!line.StartsWith('{') || !line.EndsWith(Duration, StringComparison.Ordinal) || !Candidate(line)) return null;
        if (Printed().Match(line) is not { Success: true } match) return null;
        var cost = match.Groups["cost"].Value;
        var self = match.Groups["self"].Value;
        return ValidCost(cost) && TryDeltas(match.Groups["p"].Value, match.Groups["t"].Value, out var power, out var toughness)
            && SelfReference.IsWholeReference(self, card)
            ? new Trade(cost, self, power, toughness)
            : null;
    }

    private static bool ValidCost(string cost)
    {
        if (!ManaCostFamily.IsCost(cost)) return false;
        try
        {
            return !ManaCost.Parse(cost).HasX;
        }
        catch (Exception ex) when (ex is OverflowException or FormatException)
        {
            return false;
        }
    }

    private static bool TryDeltas(string p, string t, out int power, out int toughness)
    {
        var hasPower = int.TryParse(p, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out power);
        var hasToughness = int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out toughness);
        return hasPower && hasToughness && Opposite(power, toughness) && p == Signed(power) && t == Signed(toughness);
    }

    private static bool Opposite(int power, int toughness) => power != 0 && toughness != 0
        && power != int.MinValue && toughness != int.MinValue && Math.Sign(power) != Math.Sign(toughness);

    private static string Signed(int value) => value.ToString("+0;-0;0", CultureInfo.InvariantCulture);

    private ActivatedAbilityDef? Definition(LineReading reading) =>
        reading.Family == Name && reading.Self is { Length: > 0 } self
        && reading.Parameters.Split(';') is [var cost, var p, var t] && ValidCost(cost)
        && TryDeltas(p, t, out var power, out var toughness)
            ? new Trade(cost, self, power, toughness).ToFrame()
            : null;

    protected override string? PrintLine(LineReading reading)
    {
        if (Definition(reading) is not { } frame) return null;
        var line = Grammar.Engine.Start().Render(NodeKind.Ability, frame);
        return reading.Rest is { } face ? $"{face}: {line}" : line;
    }

    public override LineReading? Uncite(string citation, CardEntity? card = null) =>
        card is null || !citation.StartsWith("family:self-pt-trade(", StringComparison.Ordinal) ? null
            : PrintedLines.Of(card).Select(line => Read(card, line.RecordText))
            .Where(reading => reading is not null && Cite(reading) == citation).Distinct().Take(2).ToArray() is [var only]
                ? only : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Definition(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    // Layers alone: the pump is on the object itself, with no target. The reference is the words the line uses for the card,
    // or the generic "this creature" (Affected.ThisObject.ThisCreature).
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && Of(frame) is { } trade
            ? AbilitySourceCall.Needing($"Activated(static c => c.Mana({DefinitionLiterals.Literal(trade.Cost)}), static t => {{ }}, "
                + $"new EffectDef.ModifyPt({SelfSource(trade.Self, cardName)}, new QuantityDef.Fixed({DefinitionLiterals.Number(trade.Power)}), "
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(trade.Toughness)}), DurationDef.UntilEndOfTurn))", "Majik.Core.Layers")
            : null;

    private static string SelfSource(string? reference, string cardName) =>
        reference == Affected.ThisObject.ThisCreature.PrintedReference
            ? "Affected.ThisObject.ThisCreature"
            : $"new Affected.ThisObject({DefinitionLiterals.SelfReference(reference, cardName)})";

    internal static Trade? Of(ActivatedAbilityDef frame)
    {
        if (frame is { Costs: [CostDef.Mana mana], Effect: EffectDef.ModifyPt
                { Who: Affected.ThisObject { PrintedReference.Length: > 0 } reference,
                    Power: QuantityDef.Fixed p, Toughness: QuantityDef.Fixed t } } && Opposite(p.Value, t.Value))
        {
            var trade = new Trade(mana.Cost, reference.PrintedReference, p.Value, t.Value);
            if (frame == trade.ToFrame() && ValidCost(trade.Cost)) return trade;
        }
        return null;
    }

    internal readonly record struct Trade(string Cost, string Self, int Power, int Toughness)
    {
        public ActivatedAbilityDef ToFrame() => new(Seq.Of<CostDef>(new CostDef.Mana(Cost)), default,
            new EffectDef.ModifyPt(new Affected.ThisObject(Self), new QuantityDef.Fixed(Power), new QuantityDef.Fixed(Toughness),
                DurationDef.UntilEndOfTurn), TimingDef.AnyTime);
    }
}
