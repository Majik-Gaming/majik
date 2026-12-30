using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A temporary power and toughness change that binds one count across both axes (CR 107.1b, 107.3c, 608.2h,
/// 611.2c–d, 613.4c). The turn-change hosts own subjects, targets, keywords, and duration.</summary>
public sealed class CountedTurnChangeFamily : INodeFamily<EffectDef>
{
    private const string Domain = "domain — ";
    private const string Grant = " and gain";
    private const string Duration = " until end of turn";

    public string Id => "effect.counted-turn-change";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.WhereX);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 107.3c", "CR 608.2h", "CR 611.2c", "CR 613.4c"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360574812",
        Form = ProofForm.PerCardGames,
    };

    internal static bool Candidate(ReadOnlySpan<char> text) =>
        text.Contains(" get", StringComparison.Ordinal)
        && text.Contains("until end of turn", StringComparison.Ordinal)
        && (text.Contains(CountedSentence.WhereX, StringComparison.Ordinal)
            || text.Contains(CountedSentence.ForEach, StringComparison.Ordinal));

    public EffectDef? Read(Phrase phrase, IGrammar grammar)
    {
        if (!Candidate(phrase.Text) || grammar is not IRenderer renderer) return null;
        var domain = phrase.Text.StartsWith(Domain, StringComparison.OrdinalIgnoreCase);
        var words = domain ? phrase with { Text = SliceInfo.Lower(phrase.Text[Domain.Length..]) } : phrase;
        var defined = CountedSentence.ReadWhereX(words, grammar);
        var at = defined is null ? words.Text.IndexOf(CountedSentence.WhereX, StringComparison.Ordinal) : -1;
        var objectWords = at < 0 ? null : words.Text[(at + CountedSentence.WhereX.Length)..];
        if (objectWords is not null)
        {
            var head = words.Text[..at];
            var target = head.StartsWith("target ", StringComparison.OrdinalIgnoreCase)
                || head.StartsWith("another target ", StringComparison.OrdinalIgnoreCase);
            if (ObjectAmountWords.Read(objectWords, words.Card, target ? 0 : null) is { } projection and not QuantityDef.SacrificedManaValue)
                defined = (head, projection);
        }
        var slot = defined is { } x ? (x.Head, x.Amount, CountedSentence.Placement.DefinedX)
            : CountedSentence.ReadForEach(words, grammar, Duration, Grant);
        if (slot is not { } filled) return null;
        var (body, amount, place) = filled;
        if ((!CountQuantityFamily.IsCounted(amount) && ObjectAmountWords.Print(amount) is null)
            || domain && amount.AsCounted?.Expression is not Quantity.BasicLandTypesOf) return null;

        var parts = TurnChangeRows.ReadParts(words with { Text = body }, grammar);
        var sweep = parts is null ? PumpEffectFamily.ReadSweep(words with { Text = body }, grammar) : null;
        parts ??= sweep;
        if (parts is null || Pump(parts) is not { } pump) return null;
        if (amount is QuantityDef.TargetPower or QuantityDef.TargetPermanentManaValue
            && (pump.Who is not Affected.Target { Slot: 0 } || renderer.Target(0) is not { Min: 1, Max: 1 })) return null;
        if ((amount == QuantityDef.SourcePower.Its || amount is QuantityDef.SourceToughness { PrintedReference: "its" })
            && pump.Who is not Affected.ThisObject) return null;
        if (place == CountedSentence.Placement.DefinedX)
        {
            // A target and its bounds are set on announcement, before the local value exists (CR 601.2c, 603.3d).
            if (pump.Who is Affected.Target target && renderer.Target(target.Slot) is
                { CountIsX: true } or { MaximumQuantity: QuantityDef.X } or { Filter.ReadsAnnouncedX: true }) return null;
            if (amount is QuantityDef.Scaled || !BoundAxis(pump.Power) || !BoundAxis(pump.Toughness)
                || pump.Power.XMultiplier == 0 && pump.Toughness.XMultiplier == 0) return null;
            // The attack-history row retains its own records, games and citation.
            if (CountedAttackPumpRow.PumpOf(new EffectDef.WhereX(amount, parts)) is not null) return null;
        }
        else
        {
            if (pump.Power.Printed is not { } power || pump.Toughness.Printed is not { } toughness
                || power == 0 && toughness == 0) return null;
            parts = ReplacePump(parts, Axes(pump, Bind(pump.Power, power), Bind(pump.Toughness, toughness)));
        }

        var effect = new EffectDef.WhereX(amount, parts) { AmountPlacement = place, Domain = domain, SweepSubject = sweep is not null };
        if (TurnChangeRows.Of(effect) is null) return null;
        var printed = Render(effect, renderer);
        return printed == phrase.Text || SliceInfo.Sentence(printed) == phrase.Text ? effect : null;
    }

    internal static EffectDef.ModifyPt? Pump(EffectDef effect) =>
        effect is EffectDef.Sequence { Steps: [EffectDef.ModifyPt pump, EffectDef.GrantKeywords] }
            ? pump : effect as EffectDef.ModifyPt;

    private static bool BoundAxis(QuantityDef axis) =>
        axis is QuantityDef.X or QuantityDef.Negated { Inner: QuantityDef.X } || axis.Printed == 0;

    private static QuantityDef Bind(QuantityDef axis, int factor) =>
        factor == 0 ? axis : new QuantityDef.Scaled(QuantityDef.AnnouncedX, factor);

    private static EffectDef.ModifyPt Axes(EffectDef.ModifyPt pump, QuantityDef power, QuantityDef toughness) =>
        new(pump.Who, power, toughness, pump.Duration) { DurationFirst = pump.DurationFirst };

    private static EffectDef ReplacePump(EffectDef effect, EffectDef.ModifyPt pump) =>
        effect is EffectDef.Sequence { Steps: [_, var grant] }
            ? new EffectDef.Sequence(Seq.Of<EffectDef>(pump, grant)) : pump;

    public string Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is not EffectDef.WhereX { AmountPlacement: { } place } node || Pump(node.Then) is not { } pump)
            throw new InvalidOperationException("The bound amount is not printed by this turn change.");
        var body = node.Then;
        if (place != CountedSentence.Placement.DefinedX)
        {
            pump = Axes(pump, Coefficient(pump.Power), Coefficient(pump.Toughness));
            body = ReplacePump(body, pump);
        }
        var words = node.SweepSubject && pump.Who is Affected.Each group
            && AffectedGroupFamily.PrintSweepGroup(group) is { } subject
            ? PumpEffectFamily.Print(pump, renderer, subject)
            : TurnChangeRows.RenderWithLeadingDuration(body, renderer) ?? renderer.Render(NodeKind.Effect, body);
        var instruction = CountedSentence.Insert(words, node.Amount, place, renderer, Duration, Grant);
        return node.Domain ? Domain + SliceInfo.Sentence(instruction) : instruction;
    }

    internal static string? TargetWords(EffectDef effect, TargetSpec spec)
    {
        if (effect is not EffectDef.WhereX { AmountPlacement: not null } bound
            || Pump(bound.Then)?.Who is not Affected.Target { Slot: 0 }) return null;
        var renderer = Grammar.Engine.Start();
        renderer.UseTargets([spec]);
        return SliceInfo.Sentence(renderer.Render(NodeKind.Effect, bound));
    }

    private static QuantityDef Coefficient(QuantityDef axis) =>
        axis is QuantityDef.Scaled { Inner: QuantityDef.X } scaled ? QuantityDef.Of(scaled.Multiplier) : axis;
}
