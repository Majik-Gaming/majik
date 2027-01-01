using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.1c, 509.1b, 611.2a. Restrict one object, or each legal pick of a single target slot, this turn.
/// A pump with the same subject and a restriction in one sentence is one instruction.</summary>
internal sealed class RestrictCombatRow : TriggerInstructionRow
{
    internal override string Id => "restrict-combat";
    internal override InstructionExposure Exposure { get; } =
        new(typeof(EffectDef.RestrictCombat), InstructionHost.Activation, [], "can't be blocked this turn");

    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = [" can't be blocked this turn"];
    internal override bool MatchesJoined(EffectDef effect) =>
        effect is EffectDef.RestrictCombat { Who: Affected.Target, Duration: null, Requirement: null };
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        phrase.Text.EndsWith(" this turn", StringComparison.Ordinal)
        && grammar.Read<EffectDef.RestrictCombat>(NodeKind.Effect, phrase) is { } rule && MatchesJoined(rule, host) ? rule : null;
    internal override bool MatchesJoined(EffectDef effect, InstructionHost host) =>
        MatchesJoined(effect) || host == InstructionHost.Activation
            && effect is EffectDef.RestrictCombat { Who: Affected.AttachedHost, Duration: null,
                Restrictions: [CombatRestriction.CannotBeBlocked] };

    internal override bool MatchesExposed(EffectDef effect) => effect is EffectDef.RestrictCombat
        { Duration: null, Restrictions: [CombatRestriction.CannotBeBlocked],
            Who: Affected.ThisObject or Affected.Target { Slot: 0, JoinedSource: null } };

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        session.Read<EffectDef.RestrictCombat>(NodeKind.Effect, phrase);

    internal override bool Records(EffectDef effect) => effect is EffectDef.RestrictCombat { Requirement: null }
        or EffectDef.Sequence { Steps: [EffectDef.ModifyPt, EffectDef.RestrictCombat { Requirement: null }] };

    private static Affected? Subject(EffectDef effect)
    {
        if (effect is EffectDef.Sequence { Steps: [EffectDef.ModifyPt pump, EffectDef.RestrictCombat rule] })
        {
            if (rule.Restrictions is not [CombatRestriction.CannotBeBlocked]
                || pump.Who != rule.Who || TurnChangeRows.Of(pump) is null) return null;
            effect = rule;
        }
        return effect is EffectDef.RestrictCombat { Duration: null, Requirement: null } restriction ? restriction.Who : null;
    }

    internal override bool Matches(EffectDef effect) => Subject(effect) is Affected.ThisObject
        or Affected.TriggeringPermanent or Affected.Target { Slot: 0, JoinedSource: null } or Affected.Each;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        Subject(effect) is not Affected.Each || trigger is TriggerDef.YourStep { Step: StateMachine.StepStateType.Upkeep };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        Subject(effect) is Affected.Target target
            ? Several(targets, ZoneType.Battlefield) && target.Distributive == (targets[0].Max > 1)
            : targets.Count == 0;

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var who = Subject(effect);
        return who?.AsAntecedent switch
        {
            Referent.Source => Changes(who),
            Referent.TriggeringPermanent => TriggerOffer.Object,
            _ => TriggerOffer.None,
        };
    }

    internal override bool Joins(EffectDef effect) => effect is EffectDef.RestrictCombat;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        const string noun = "that creature";
        if (!phrase.Text.Contains("can't ", StringComparison.Ordinal)) return null;
        if (phrase.Referent == Referent.TriggeringPermanent && phrase.Text.StartsWith(noun + " can't ", StringComparison.Ordinal)
            && session.Read<EffectDef.RestrictCombat>(NodeKind.Effect, phrase with { Text = "it" + phrase.Text[noun.Length..] }) is { } rule)
            return new EffectDef.RestrictCombat(new Affected.TriggeringPermanent(noun), rule.Restrictions);

        return CombatRestrictionThisTurnFamily.ReadTogether(phrase, session) is { Steps: [EffectDef.ModifyPt, _] } pair
            ? pair : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is EffectDef.Sequence { Steps: [var pump, EffectDef.RestrictCombat restriction] })
            return CombatRestrictionThisTurnFamily.RenderTogether(pump, restriction, renderer);
        // The grammar prints "it". The event row also accepts the explicit noun.
        return effect is EffectDef.RestrictCombat { Who: Affected.TriggeringPermanent { PrintedReference: { } noun } } rule
            ? $"{noun} {RestrictCombatEffectFamily.VerbOf(rule.Restrictions)} this turn" : null;
    }
}
