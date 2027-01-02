using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"[costs]: Draw a card.", "You gain 1 life.", "Scry 1.", "Surveil 1.", "Mill a card.", "Each player mills a
/// card.", "Destroy all [group].", "Exile all [group].", "Return this creature to its owner's hand." and "Return target
/// creature to its owner's hand.": an activation whose whole effect is one instruction of <see cref="SimpleInstructionRows"/>, done as the ability
/// resolves, by its controller unless the words name every player (CR 602.2b, 608.2c, 109.5). The
/// costs are paid as it is activated, so a source sacrificed for them does not stop it (CR 113.7a).</summary>
/// <remarks>The frame, the costs, what is refused and the citation are <see cref="ActivatedLineFamily"/>'s. The partition is
/// the instruction row. A target of another instruction, "may", a counted number and a second instruction have no row. A frame
/// an earlier draw family prints stays that family's.</remarks>
public sealed class SimpleActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "simple-activation";

    // Earlier fixed draws and the established self-regeneration family keep their printed frames.
    private static readonly IAbilitySourceWriter[] EarlierWriters =
        [new ArtifactSacrificeDrawFamily(), new SacrificeSourceFixedDrawFamily(), new SourceCounterDrawFamily(),
            new CommanderIdentityLifeDrawFamily(), new RegenerateSelfFamily(), new CombatRestrictionThisTurnFamily(),
            new ActivatedFlyingSweepFamily(), new LookAndTakeActivationFamily(), new TreasureExileActivationFamily(),
            new LandSearchActivationFamily()];

    private static readonly Lazy<SimpleActivationFamily> SharedReader = new(() => new());

    public SimpleActivationFamily() : base(FamilyName, "CR 602.2", "CR 602.2b", "CR 601.2h", "CR 602.5b", "CR 602.5d",
        "CR 608.2c", "CR 109.5", "CR 113.7a", "CR 302.6", "CR 701.21a", "CR 119.3", "CR 121.1", "CR 701.17", "CR 701.22",
        "CR 701.25", "CR 701.26a", "CR 701.26b", "CR 502.3", "CR 701.8", "CR 701.13", "CR 603.10a", "CR 400.3", "CR 400.7", "CR 608.2b", "CR 115.1",
        "CR 701.14", "CR 707.2", "CR 707.4", "CR 707.9", "CR 603.7", "CR 707.10c", "CR 514.2", "CR 613.2a", "CR 118.7a", "CR 601.2f", "CR 702.26",
        "CR 301.5f", "CR 303.4m", "CR 608.2h", "CR 115.10a") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462659",
        Form = ProofForm.Scenarios,
        Partitions = [.. SimpleInstructionRows.All.Select(row => row.Partition)
            .Union(InstructionRows.Partitions(InstructionHost.Activation))],
        // Untapping is replaced by a stun counter (CR 122.1d); nothing replaces tapping.
        Exclusions = [new(Scenario.Replacement, "CR 614.1: no rule or counter replaces becoming tapped", SimpleInstructionRows.TapTarget),
            new(Scenario.Replacement, "CR 614.1: no rule or counter replaces becoming tapped", TapHostRow.Partition),
            new(Scenario.Replacement, PhaseOutEffectFamily.NoReplacement, SimpleInstructionRows.PhaseOut),
            new(Scenario.Replacement, "CR 614.1, 701.3: no replacement effect replaces attaching.", AttachSourceRow.Partition),
            new(Scenario.Replacement, "CR 614.1: no rule or counter replaces becoming a copy", SimpleInstructionRows.BecomeCopy),
            new(Scenario.Replacement, "CR 614.1: no rule or counter replaces a restriction on an untap step",
                SimpleInstructionRows.HoldTarget),
            new(Scenario.Replacement, "CR 611.1, 614.1: the change is continuous.", TurnChangeActivationRow.Partition),
            new(Scenario.Replacement, "CR 611.2a, 614.1: the change of control is continuous.", GainControlRow.Partition),
            new(Scenario.Replacement, "CR 611.2a, 614.1: a combat restriction is continuous.", "restrict-combat"),
            new(Scenario.Replacement, "CR 611.2a, 614.1: a combat requirement is continuous.", DeclarationRequirementRow.Partition),
            new(Scenario.Replacement, "CR 614.1: no rule or counter replaces exiling a card from a graveyard.", "exile-graveyard"),
            new(Scenario.Replacement, "CR 611.2a, 614.1: a blocking permission is continuous.", SimpleInstructionRows.AdditionalBlock),
            new(Scenario.Replacement, "CR 613.1f, 614.1: a granted ability is a continuous effect.", "chosen-protection"),
            new(Scenario.Replacement, "CR 613.1d, 614.1: a gained type is a continuous effect.", "gain-type"),
            new(Scenario.Replacement, "CR 613.1d, 614.1: an animation is a continuous effect.", "animate-permanent"),
            new(Scenario.Replacement, "CR 613.1d, 614.1: a new form is a continuous effect.", "become-form")],
    };

    private protected override bool Candidate(string line) => SimpleInstructionRows.MayHold(line)
        || SharedCandidate(line);

    private static bool SharedCandidate(string line)
    {
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        return colon >= 0 && InstructionRows.MayRead(line.AsSpan(colon + 2), InstructionHost.Activation);
    }

    // A text-built card can have a proved activation beside a keyword that is not generated yet.
    internal static ActivatedAbilityDef? ReadSharedFrame(CardEntity card, PrintedLine line)
    {
        if (!SharedCandidate(line.Text)) return null;
        var family = SharedReader.Value;
        return family.Read(card, line) is { } reading && family.From(reading) is { } frame
            && Exposed(frame) is not null && SimpleInstructionRows.Of(frame) is null ? frame : null;
    }

    private protected override bool AcceptsCost(CostDef cost) =>
        base.AcceptsCost(cost) || ActivationCostRows.Accepts(ActivationCostRows.Further, cost)
            || ActivationCostRows.Accepts(ActivationCostRows.Counted, cost) || ActivationCostRows.Placement.Accepts(cost)
            || ActivationCostRows.Life.Accepts(cost) || PaysTokenBatchX(cost)
            || ActivationCostRows.ExileSelf.Accepts(cost) || ActivationCostRows.Blight.Accepts(cost);

    private protected override bool AcceptsCondition(ConditionDef condition) => true;

    // A turn change that gives a quoted ability reads the quote (CR 113.2c); no other instruction of this family does.
    private protected override bool MayGiveQuote(string line) => ActivatedFrameFamily.GivesQuote(line);

    private protected override bool ReadsQuote(EffectDef effect) =>
        effect is EffectDef.GrantQuotedThisTurn or EffectDef.Sequence { Steps: [.., EffectDef.GrantQuotedThisTurn] };

    internal static bool PaysTokenBatchX(CostDef cost) =>
        cost is CostDef.Mana mana && mana.Cost.Contains("{X}", StringComparison.Ordinal) && ManaCostFamily.IsCost(mana.Cost);

    // The simple activation games supply and count these nouns independently of the frame reader.
    private protected override bool AcceptsReduction(ActivatedAbilityDef frame, ActivationCostReduction reduction) =>
        frame.Timing == TimingDef.AnyTime && frame.Costs.Any(cost => cost is CostDef.Mana)
        && CountNoun.Print(reduction.Count, plural: false) is { } noun && ActivatedFrameFamily.HasReductionGame(noun);

    // The frame hands over the sentence with its capital; the effect readers read it as inside a sentence. Scry, surveil and
    // mill are read only as a step, so no other frame's claims change with their readers.
    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar)
    {
        if (BecomeCopyPhrase.Read(phrase, grammar) is { } copy) return copy;
        // The costs are not in the phrase: the finished frame says whether they make "it" the source (Exposed).
        var x = phrase.Text.Contains(" X damage to each ", StringComparison.Ordinal)
            || phrase.Text.Contains(" base power and toughness X/X", StringComparison.Ordinal)
                ? TriggerOffer.AnnouncedX : TriggerOffer.None;
        if (InstructionRows.Read(phrase with { Referent = Referent.Source }, grammar, InstructionHost.Activation,
                TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.It | TriggerOffer.Host | x) is { } exposed)
            return exposed;
        var words = SliceInfo.Lower(phrase.Text);
        return (EffectDef?)HandEntryEndStepWords.Read(words)
            ?? grammar.Read<EffectDef>(NodeKind.Effect, phrase with
                { Text = words, AsStep = true, ReadsTokenBatchAmount = TokenBatchCount.Starts(words), ActivatedBounds = true });
    }

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.HandEntryWithEndStep delayed ? HandEntryEndStepWords.Words(delayed)
            : BecomeCopyPhrase.Write(effect, renderer.Target) ?? InstructionRows.Render(effect, renderer);

    private protected override bool Accepts(ActivatedAbilityDef frame)
    {
        if (frame.Costs.Any(ActivationCostRows.Life.Accepts))
        {
            var partition = SimpleInstructionRows.Of(frame)?.Partition;
            if (frame.Costs is [CostDef.TapSelf, CostDef.Life])
                return partition == SimpleInstructionRows.Draw || Exposed(frame) is FlipCoinsRow;
            return frame.Costs is [CostDef.Life] or [CostDef.Mana, CostDef.Life]
                && (partition is SimpleInstructionRows.Draw or SimpleInstructionRows.ReturnSelf
                    || Exposed(frame) is UntapSourceRow or PreventDamageRow or AttachSourceRow
                    || frame.Effect is EffectDef.Regenerate { Who: Affected.AttachedHost });
        }

        if (SimpleInstructionRows.Of(frame) is not { } row) return Exposed(frame) is not null;
        var usesX = frame.Effect.Removes?.ManaValue?.Value == QuantityDef.AnnouncedX
            || frame.Targets.Any(target => target.CountIsX || target.MaximumQuantity == QuantityDef.AnnouncedX)
            || row.Partition == SimpleInstructionRows.CreatureToken && frame.Effect.ReadsAnnouncedX;
        // CR 107.3a: an X of the cost is the X the instruction reads, and the other way round.
        if (frame.Costs.Any(PaysTokenBatchX) != usesX) return false;
        if (row.Partition == SimpleInstructionRows.NextCastCopy)
            return frame.Timing == TimingDef.AnyTime && frame.CostsLess is null
                && frame.Costs.All(cost => cost is CostDef.Mana or CostDef.TapSelf or CostDef.RemoveCounters
                    || ActivationCostRows.Blight.Accepts(cost))
                && frame.Costs.Select(cost => cost.GetType()).Distinct().Count() == frame.Costs.Count;
        if (!frame.Costs.Any(cost => cost is CostDef.PutCounters { Blights: false })) return true;

        // CR 602.2b. Only the proved combinations of {T}, optional fixed mana and one placement.
        return row.Partition is SimpleInstructionRows.Draw or SimpleInstructionRows.Scry
            && frame.Costs is [CostDef.TapSelf, CostDef.PutCounters] or [CostDef.Mana, CostDef.TapSelf, CostDef.PutCounters];
    }

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) =>
        SimpleInstructionRows.Of(frame)?.Partition ?? Exposed(frame)!.Id;

    private static TriggerInstructionRow? Exposed(ActivatedAbilityDef frame)
    {
        // The installed self-pump rider already owns the unqualified "its power" activation.
        if (frame.Effect is EffectDef.WhereX
            { Amount: QuantityDef.SourcePower { PrintedReference: "its" }, Then: EffectDef.ModifyPt { Who: Affected.ThisObject } })
            return null;
        var amount = CountedAmountRow.AmountOf(frame.Effect);
        if ((frame.Effect is EffectDef.WhereX { Amount: QuantityDef.SacrificedPower }
                || amount is QuantityDef.SacrificedPower or QuantityDef.SacrificedToughness)
            && !ObjectAmountCosts.PaysOneCreature(frame.Costs)) return null;
        // A chosen sacrifice introduces another object. An unqualified possessive cannot name the source (CR 608.2h).
        if (frame.Effect is EffectDef.GainLife or EffectDef.LoseLife
            && amount is QuantityDef.SourcePower { PrintedReference: "its" } or QuantityDef.SourceToughness { PrintedReference: "its" }
            && frame.Costs.Any(cost => cost is CostDef.Sacrifice)) return null;
        if (frame.CostsLess is not null || frame.Costs.Any(cost => cost is CostDef.PutCounters { Blights: false }))
            return null;
        var paysX = frame.Costs.Any(PaysTokenBatchX);
        var sweepsByX = frame.Effect is EffectDef.DealDamage { Recipient: Affected.Each, Amount: var dealt }
            && dealt == QuantityDef.AnnouncedX;
        var shieldsByX = frame.Effect is EffectDef.PreventDamage { Amount: var pool } && pool == QuantityDef.AnnouncedX;
        var setsSizeByX = frame.Effect is EffectDef.BecomeForm { GainsAllCreatureTypes: true } form && form.ReadsAnnouncedX;
        // CR 107.3a: an X of the cost is the X the instruction reads, and the other way round.
        var readsX = frame.Effect is EffectDef.LookAssignments or EffectDef.SearchForLands || sweepsByX || setsSizeByX;
        if (readsX ? paysX != frame.Effect.ReadsAnnouncedX : paysX != shieldsByX)
            return null;

        // A required self-sacrifice removes the original incarnation; a choice of sacrifice does not.
        // The ability can still use its source as a damage dealer (CR 113.7a, 400.7, 608.2h).
        // An attachment's last-known host can survive the cost that removed the source (CR 608.2h).
        var offers = TriggerOffer.Source | TriggerOffer.Host;
        if (!frame.Costs.Any(cost => cost is CostDef.SacrificeSelf or CostDef.ExileSelf)) offers |= TriggerOffer.SourcePermanent;
        if (ItIsTheSource(frame)) offers |= TriggerOffer.It;
        if (sweepsByX || setsSizeByX) offers |= TriggerOffer.AnnouncedX;
        var row = InstructionRows.Of(frame.Effect, frame.Targets, InstructionHost.Activation, offers);
        return row is TurnChangeActivationRow && PumpActivationFamily.OwnsTurnChange(frame) ? null : row;
    }

    private protected override bool NamesTheSource(string words, ActivatedAbilityDef frame, CardEntity card) =>
        words.Equals("it", StringComparison.OrdinalIgnoreCase) ? ItIsTheSource(frame) : base.NamesTheSource(words, frame, card);

    private protected override IReadOnlyList<IAbilitySourceWriter> Earlier => EarlierWriters;

    // A land's "{mana}, {T}: Surveil N" and "{M}, {T}: Tap target creature." are older families' lines.
    private protected override bool Leaves(CardEntity card, string line) =>
        PayAndTapToSurveilFamily.Claims(card, line) || PayAndTapTargetFamily.Claims(line) || FixedKeywordActionLineFamily.ReadsActivation(line);
}
