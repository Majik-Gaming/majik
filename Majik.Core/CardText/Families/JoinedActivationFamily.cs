using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Two or three independent instructions after the same activation costs (CR 602.2b, 608.2b–c).
/// The stack resolves them in printed order before it checks state-based actions or stacks triggers (CR 704.3).</summary>
public sealed class JoinedActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "joined-activation";
    private static readonly IAbilitySourceWriter[] Older =
        [new ActivatedLootFamily(), new ActivatedPairedDrawFamily(), new ActivatedConditionalStepsFamily(),
            new ActivatedDrawThenHandEntryFamily(), new DoubleCountersActivationFamily()];

    private readonly bool _asksEveryJoin;

    public JoinedActivationFamily() : this(false) { }

    /// <summary>With <paramref name="asksEveryJoin"/>, the family without its test of the words, for the guard that the
    /// test hides no line.</summary>
    internal JoinedActivationFamily(bool asksEveryJoin) : base(FamilyName, "CR 602.2b", "CR 608.2b", "CR 608.2c", "CR 704.3")
    {
        _asksEveryJoin = asksEveryJoin;
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360545223",
            Form = ProofForm.PerCardGames,
        };
    }

    protected override IReadOnlyList<string> RequiredWords { get; } = [": "];

    private protected override bool Candidate(string line)
    {
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        if (colon < 0) return false;
        var instruction = line.AsSpan(colon + 2);
        var timing = instruction.IndexOf(". Activate ", StringComparison.Ordinal);
        return _asksEveryJoin || JoinedInstructionSteps.MayJoin(timing < 0 ? instruction : instruction[..timing]);
    }

    private protected override IReadOnlyList<IAbilitySourceWriter> Earlier => Older;
    // The older readers are asked only about a line this family reads: most lines with a join are neither's.
    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (base.ReadPrintedLine(printed, card, text) is not { } reading) return null;
        foreach (var writer in Older)
            if (((WholeLineFamily)writer).Read(card, printed) is not null) return null;
        return reading;
    }

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) => frame.Effect is EffectDef.Instructions;
    private protected override string CostSourceSeparator => ",\n                ";

    private protected override bool AcceptsCost(CostDef cost) =>
        base.AcceptsCost(cost) || ActivationCostRows.Accepts(ActivationCostRows.Further, cost)
            || ActivationCostRows.Accepts(ActivationCostRows.Counted, cost) || ActivationCostRows.Life.Accepts(cost)
            || ActivationCostRows.ExileSelf.Accepts(cost);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        OrderedSteps.Read(phrase with { Text = SliceInfo.Lower(phrase.Text), Referent = Referent.Source },
            grammar, JoinedInstructionSteps.Activation);

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        OrderedSteps.Render((EffectDef.Instructions)effect, renderer, JoinedInstructionSteps.Activation);

    private protected override bool Accepts(ActivatedAbilityDef frame)
    {
        if (frame.Effect is not EffectDef.Instructions joined) return false;
        // A token can fire other abilities, but creating it cannot activate this one again (CR 602.2, 603.2).
        var offers = TriggerOffer.Source | TriggerOffer.NewToken | TriggerOffer.Host;
        if (!frame.Costs.Any(cost => cost is CostDef.SacrificeSelf or CostDef.ExileSelf)) offers |= TriggerOffer.SourcePermanent;
        if (ItIsTheSource(frame)) offers |= TriggerOffer.It;
        return JoinedInstructionSteps.Activation.Fits(joined, frame.Targets, offers);
    }

    private protected override bool NamesTheSource(string words, ActivatedAbilityDef frame, CardEntity card) =>
        words.Equals("it", StringComparison.OrdinalIgnoreCase) || base.NamesTheSource(words, frame, card);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";
}
