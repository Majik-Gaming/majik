using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>One activated instruction imposes a temporary prohibition (CR 602.2b, 608.2b–c, 611.2a).</summary>
public sealed class TurnProhibitionActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "turn-prohibition-activation";
    private const string Life = "can't gain life this turn";
    private const string Cast = "can't cast noncreature spells";
    private const string Tap = "Tap ";
    private const string Ban = ". Its activated abilities can't be activated this turn";
    private const string TapTarget = "target creature or planeswalker";

    public TurnProhibitionActivationFamily() : base(FamilyName, "CR 102.3", "CR 119.7",
        "CR 514.2", "CR 602.2b", "CR 608.2b", "CR 611.2a") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=361693576",
        Form = ProofForm.PerCardGames,
    };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" can't "];

    private protected override bool Candidate(string line) => line.Contains(':')
        && (line.EndsWith(Life + ".", StringComparison.Ordinal) || line.EndsWith(Cast + ".", StringComparison.Ordinal)
            || line.EndsWith(Ban + ".", StringComparison.Ordinal));

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Tap + TapTarget + Ban
            ? OrderedSteps.Read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, grammar, JoinedInstructionSteps.Activation)
            : TurnProhibitionRow.ReadWords(phrase, grammar);


    private protected override bool ReadsEnergyCost => true;
    private protected override bool AcceptsCost(CostDef cost) => cost is CostDef.Energy || base.AcceptsCost(cost);

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) => frame.Effect is EffectDef.TurnProhibition || IsTapBan(frame.Effect);

    private protected override bool Accepts(ActivatedAbilityDef frame)
    {
        if (IsTapBan(frame.Effect))
            return frame.Costs is [CostDef.TapSelf, CostDef.Energy]
                && frame.Targets is [{ Description: TapTarget, Min: 1, Max: 1 }];
        if (frame.Effect is not EffectDef.TurnProhibition prohibition) return false;
        return prohibition.Action switch
        {
            ProhibitedAction.GainLife when prohibition.Scope == ProhibitionScope.Opponents =>
                frame.Targets.Count == 0 && frame.Costs is [CostDef.Mana],
            ProhibitedAction.CastNoncreatureSpells when prohibition.TargetSlot == 0 =>
                frame.Targets is [{ Filter: CombatDamagedPlayerSelector, Min: 1, Max: 1 }]
                && frame.Costs is [CostDef.SacrificeSelf],
            _ => false,
        };
    }

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";

    internal static bool IsTapBan(EffectDef effect) => effect is EffectDef.Instructions
        {
            Joins: [EffectDef.StepJoin.Sentence],
            Subjects: [EffectDef.StepSubject.Usual, EffectDef.StepSubject.It],
            Steps: [EffectDef.Tap { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } target },
                EffectDef.PermanentBan { Rules: [RuleChange.CantActivate { ExcludesManaAbilities: false }] } ban],
        } && ban.Who == target && ban.Duration == DurationDef.UntilEndOfTurn;

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.Instructions steps && IsTapBan(steps)
            ? OrderedSteps.Render(steps, renderer, JoinedInstructionSteps.Activation)
            : TurnProhibitionRow.Words(effect, renderer);
}
