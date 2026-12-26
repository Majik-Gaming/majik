using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>A mana payment and a tap of the bearer to tap one creature (CR 107.5, 602.2, 701.26a).</summary>
/// <remarks>
/// Generates the whole line "{M}, {T}: Tap target creature." The activation chooses one creature before it pays the mana and
/// taps the source (CR 601.2c-i, 602.2b). The effect taps the same object if it is still a legal target, and the tap is
/// attributed to the activation's controller (CR 113.8, 608.2b, 701.26a).
/// </remarks>
public sealed class PayAndTapTargetFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Wording = ", {T}: Tap target creature.";
    private const string Parameters = ";tap;creature";

    public PayAndTapTargetFamily()
        : base("pay-and-tap-target", "CR 107.4", "CR 107.5", "CR 115.1c", "CR 602.2", "CR 608.2b", "CR 701.26a")
    {
        Info = Info with { Item = "Majik-Gaming/majik#5908", Form = ProofForm.Scenarios };
    }

    /// <summary>Whether the line is this family's.</summary>
    internal static bool Claims(string line) =>
        line.EndsWith(Wording, StringComparison.Ordinal) && IsManaCost(line[..^Wording.Length]);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.EndsWith(Wording, StringComparison.Ordinal)) return null;
        string? face = null;
        if (!text.StartsWith('{'))
        {
            if (card is null || card.Faces.Count == 0) return null;
            var printed = PrintedLines.Of(card).FirstOrDefault(line => line.Face is not null &&
                line.Section.Kind == SectionKind.None && !line.IsModal && line.RecordText == text);
            if (printed is null) return null;
            face = printed.Face;
            text = printed.Text;
        }
        var mana = text[..^Wording.Length];
        return IsManaCost(mana) ? new LineReading(Name, mana + Parameters, Rest: face) : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (ManaOf(reading) is not { } mana) return null;
        var line = mana + Wording;
        return reading.Rest is { } face ? $"{face}: {line}" : line;
    }

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        var reading = base.UnciteCore(citation, card);
        if (reading is null || card is null || card.Faces.Count == 0) return reading;
        var matches = ReadDistinctPrintedLines(card).Where(line => line.Parameters == reading.Parameters).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        ManaOf(reading) is { } mana ? new Seq<AbilityDef>([Frame(mana)]) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ManaOf(ability) is { } mana
            ? new AbilitySourceCall($"Activated(static costs => costs.Mana({DefinitionLiterals.Literal(mana)}).Tap(), "
                + "static targets => targets.Target(\"target creature\"), new EffectDef.Tap(new Affected.Target(0)))")
            : null;

    // #6145: the line as printed (no face name), for exactly this family's frame.
    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ManaOf(ability) is { } mana
            ? mana + Wording
            : null;

    // The stack already supplies the cost. Keep its existing effect description when adding the card label.
    bool IAbilitySourceWriter.LabelOnly => true;

    // Match the whole frame without constructing a second frame and parsing its target on every bind.
    private static TargetSpec CreatureTarget { get; } = TargetSpec.Creature();

    private static string? ManaOf(AbilityDef ability) =>
        ability is ActivatedAbilityDef
        {
            Costs: [CostDef.Mana mana, CostDef.TapSelf], Targets: [var target],
            Effect: EffectDef.Tap { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } },
            FlavorWord: null, Boast: false, MaxSpeed: false, ActivatedFrom: null, SourceParagraph: null, CostsLess: null,
        } frame && target == CreatureTarget && frame.Timing == TimingDef.AnyTime
            && !mana.Cost.Contains('\n') && ManaCostFamily.IsFixedCost(mana.Cost)
            ? mana.Cost : null;

    private string? ManaOf(LineReading reading)
    {
        if (reading.Family != Name || reading.Self is not null || !reading.Parameters.EndsWith(Parameters, StringComparison.Ordinal))
            return null;
        var mana = reading.Parameters[..^Parameters.Length];
        return IsManaCost(mana) ? mana : null;
    }

    internal static ActivatedAbilityDef Frame(string mana) => new(
        new Seq<CostDef>([new CostDef.Mana(mana), new CostDef.TapSelf()]),
        new Seq<TargetSpec>([CreatureTarget]), new EffectDef.Tap(new Affected.Target(0)), TimingDef.AnyTime);

    internal static bool IsManaCost(string text)
    {
        if (text.Contains('\n') || Grammar.Engine.Start().Read<CostDef.Mana>(NodeKind.Cost, new Phrase(text)) is null)
            return false;
        try
        {
            return !ManaCost.Parse(text).HasX;
        }
        catch (Exception ex) when (ex is OverflowException or FormatException)
        {
            return false;
        }
    }
}
