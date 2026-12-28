using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 602.2b, 608.2c. An activation can create the same attack restriction as a spell.</summary>
public sealed class ForbidAttackActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "forbid-attack-activation";

    protected override IReadOnlyList<string> RequiredWords { get; } = [ForbidAttackEffectFamily.Ban];

    // The pool's activated lines about attacking their controller are attack taxes.
    public override bool ReadsNoLineYet => true;

    public ForbidAttackActivationFamily() : base(FamilyName, "CR 602.2b", "CR 508.1c", "CR 611.2c") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349015682" };

    private protected override bool Candidate(string line) => ForbidAttackEffectFamily.Candidate(line);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        grammar.Read<EffectDef.ForbidAttack>(NodeKind.Effect, phrase with { Text = SliceInfo.Lower(phrase.Text) });

    private protected override bool AcceptsEffect(EffectDef effect) => effect is EffectDef.ForbidAttack;

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame.Effect is EffectDef.ForbidAttack { AttackingPlayer: null, ProtectedPlayer: null } rule
        && (rule.Who is Affected.Each or Affected.ThisObject && frame.Targets.Count == 0
            || rule.Who is Affected.Target { Slot: 0 } && frame.Targets is [var target] && target == TargetSpec.CreaturePermanent);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => FamilyName;
}
