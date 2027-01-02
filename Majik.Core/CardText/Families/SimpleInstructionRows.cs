using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The closed list of instructions <see cref="SimpleActivationFamily"/> claims: one instruction, done by the ability's
/// controller, with no target unless its row says so. An instruction is one row here with its games. The reading is the grammar's effect readers and
/// the C# the record's own <c>SourceIn</c>.
/// </summary>
internal static class SimpleInstructionRows
{
    internal const string AdditionalBlock = "additional-block";
    internal const string Draw = "draw";
    internal const string GainLife = "gain-life";
    internal const string Scry = "scry";
    internal const string Surveil = "surveil";
    internal const string Mill = "mill";
    internal const string EachPlayerMills = "each-player-mills";
    internal const string DestroyGroup = "destroy-group";
    internal const string ExileGroup = "exile-group";

    internal const string GraveyardReturn = "graveyard-return";
    internal const string ReturnSelf = "return-self";
    internal const string ReturnTarget = "return-target";
    internal const string TapTarget = "tap-target";
    internal const string UntapTarget = "untap-target";
    internal const string PhaseOut = "phase-out";
    internal const string HoldTarget = "hold-untap-target";
    internal const string Fight = "targeted-fight";

    internal const string CountedGainLife = "counted-gain-life";
    internal const string HandEntry = "hand-entry";
    internal const string PutOwnedCommander = "put-owned-commander";
    internal const string BecomeCopy = "become-copy";
    internal const string CreatureToken = "creature-token";
    internal const string NextCastCopy = "copy-next-instant-or-sorcery";

    internal static readonly IReadOnlyList<SimpleInstructionRow> All =
    [
        // CR 509.1a, 509.1b, 611.2a: the source may block one more creature this turn, and activations add up.
        Untargeted(AdditionalBlock, " can block an additional creature this turn", static effect => effect is
            EffectDef.BlockCapacityThisTurn { Who: Affected.ThisObject, Additional: 1 }),
        // CR 121.1, 121.2: one to five cards, no "for each" and no "equal to".
        Untargeted(Draw, ": Draw ", static effect => effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: >= 1 and <= 5 } }),
        // CR 119.3, 602.2b, 608.2h: counted life can use the sacrificed creature's information.
        new(CountedGainLife, ": You gain ", static frame => frame is
        {
            Targets.Count: 0,
            Effect: EffectDef.GainLife { Who: null or Drawers.You } gain,
        } && (CountQuantityFamily.IsCounted(gain.Amount)
            || gain.Amount is QuantityDef.SacrificedToughness && ObjectAmountCosts.PaysOneCreature(frame.Costs))),
        // Preserve the activation forms already proved with this partition (CR 119.3).
        Untargeted(GainLife, ": You gain ", static effect => effect is EffectDef.GainLife
            { Who: null or Drawers.You, Amount: QuantityDef.Fixed { Value: >= 1 } }),
        // CR 701.22, 701.25: the controller's own library. No "scry X".
        Untargeted(Scry, ": Scry ", static effect => effect is EffectDef.LibraryLook
            { Operation: LibraryOperation.Scry, Count: QuantityDef.Fixed { Value: >= 1 } }),
        Untargeted(Surveil, ": Surveil ", static effect => effect is EffectDef.LibraryLook
            { Operation: LibraryOperation.Surveil, Count: QuantityDef.Fixed { Value: >= 1 } }),
        // CR 701.17: the established controller and each-player activation partitions.
        Untargeted(Mill, ": Mill ", static effect => effect is EffectDef.Mill { Who: Drawers.You, Count: QuantityDef.Fixed { Value: >= 1 } }),
        Untargeted(EachPlayerMills, ": Each player mills ", static effect => effect is EffectDef.Mill
            { Who: Drawers.Each { Group: DamagedPlayers.Each }, Count: QuantityDef.Fixed { Value: >= 1 } }),
        // CR 400.3, 400.7: the source itself, as the object it was when the ability was activated.
        Untargeted(ReturnSelf, ": Return this ", static effect => effect is EffectDef.ReturnSelfToOwnersHand),
        // CR 602.2b, 608.2b: one slot of cards in your graveyard. The older subtype-or-Ugin line keeps its writer.
        new(GraveyardReturn, " from your graveyard ", static frame => frame is
        {
            Targets: [var target],
            Effect: EffectDef.ReturnFromGraveyard { Who: Affected.Target { Slot: 0, JoinedSource: null } },
        } && GraveyardTargetPhrase.SubtypeOf(target) is null),
        // CR 115.1, 608.2b: one chosen permanent.
        new(ReturnTarget, ": Return ", static frame => frame is
        {
            Targets.Count: 1,
            Effect: EffectDef.ReturnToOwnersHand { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } },
        }),
        // CR 115.1, 701.26a, 701.26b, 608.2b: the chosen permanents.
        new(TapTarget, ": Tap ", static frame => frame is
        {
            Targets: [var target], Effect: EffectDef.Tap { Who: Affected.Target { Slot: 0, JoinedSource: null } },
        } && TapWords.Proved(target)),
        new(UntapTarget, ": Untap ", static frame => frame is
        {
            Targets: [var target], Effect: EffectDef.Untap { Who: Affected.Target { Slot: 0, JoinedSource: null } },
        } && TapWords.Proved(target)),
        // CR 602.2b, 608.2b, 702.26: phase the source or the announced permanent targets as one group.
        new(PhaseOut, " phase", static frame => frame.Effect is EffectDef.PhaseOut phase
            && PhaseOutEffectFamily.Accepts(phase, frame.Targets)),
        // CR 115.1, 502.3, 608.2b: the chosen permanent is held in its controller's next untap step.
        // Found by its last words: ": Target " begins too many other lines, each read in full to be turned down.
        new(HoldTarget, " doesn't untap during its controller's next untap step", static frame => frame is
        {
            Targets: [var target], Effect: EffectDef.DoesNotUntapNextStep
                { TapFirst: false, Yours: false, Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } },
        } && TapWords.Proved(target)),
        // CR 602.2b, 701.14: both participants are announced before paying for the ability.
        new(Fight, " fights ", static frame => frame is
        {
            Effect: EffectDef.Fight { MayFight: false } fight,
            Costs: [CostDef.Mana, CostDef.TapSelf or CostDef.SacrificeSelf],
            Timing: var timing, CostsLess: null,
        } && timing == TimingDef.AnyTime && TargetedFightEffectFamily.Sources(frame.Targets) is not null
            && TargetedFightEffectFamily.Matches(fight, frame.Targets)),
        // CR 701.8, 701.13: every permanent of a group, none of them targeted (CR 115.1a).
        Untargeted(DestroyGroup, ": Destroy ", static effect => effect is EffectDef.Destroy { Who: Affected.Each }),
        Untargeted(ExileGroup, ": Exile ", static effect => effect is EffectDef.Exile { Who: Affected.Each }),
        // CR 608.2d, 903.3: the controller chooses one commander at resolution.
        Untargeted(PutOwnedCommander, PutOwnedCommanderEffectFamily.CommandZone, static effect =>
            effect is EffectDef.PutOwnedCommander { HasteAndReturn: false }),
        // CR 400.2, 608.2d: the controller chooses a card of their own hand as the ability resolves.
        Untargeted(HandEntry, ": You may put ", static effect => HandEntryEndStepWords.Accepts(effect)
            || effect is EffectDef.MayPutFromHand put && HandEntryCounterWords.IsActivatedEntry(put)),
        // CR 107.3a, 111.2, 602.2b, 701.7a: a token batch, with X announced only by an activation that pays for it.
        new(CreatureToken, ": Create ", static frame => frame.Targets.Count == 0 && (frame.Effect is EffectDef.CreateCreatureTokens
            { Count: QuantityDef.Fixed, Abilities.Count: 0 } tokens && CreatureTokenEffectFamily.CanWrite(tokens)
            || TokenBatchCount.IsVariableCreation(frame.Effect)
                && (!frame.Effect.ReadsAnnouncedX || frame.Costs.Any(SimpleActivationFamily.PaysTokenBatchX)))),
        // CR 603.7, 707.10c: resolving the activation registers a one-shot copy of the next qualifying cast.
        Untargeted(NextCastCopy, ": When you next cast an instant or sorcery spell this turn, copy ",
            static effect => effect is EffectDef.CopyNextInstantOrSorcery),
        // CR 707.2, 514.2, 608.2b: the source takes the copiable values of the chosen permanent until end of turn.
        new(BecomeCopy, BecomeCopyPhrase.Verb, static frame => frame is
        {
            Targets.Count: 1, Effect: EffectDef.BecomeCopy { Of: CopiedObject.Target { Slot: 0 }, Lasting: false },
        }),
    ];

    private static SimpleInstructionRow Untargeted(string partition, string marker, Func<EffectDef, bool> effect) =>
        new(partition, marker, frame => frame.Targets.Count == 0 && effect(frame.Effect));

    /// <summary>The row of <paramref name="frame"/>, or null when no row is exactly it.</summary>
    internal static SimpleInstructionRow? Of(ActivatedAbilityDef frame)
    {
        foreach (var row in All)
            if (row.Matches(frame)) return row;
        return null;
    }

    /// <summary>Whether the line holds the words a row's instruction begins with. Allocates nothing.</summary>
    internal static bool MayHold(string line)
    {
        foreach (var row in All)
            if (line.Contains(row.Marker, StringComparison.Ordinal)) return true;
        return false;
    }
}

/// <summary>One instruction: the partition of its lines, the words it is printed with after the costs, and the exact
/// effect record and targets it is.</summary>
internal sealed record SimpleInstructionRow(string Partition, string Marker, Func<ActivatedAbilityDef, bool> Matches);
