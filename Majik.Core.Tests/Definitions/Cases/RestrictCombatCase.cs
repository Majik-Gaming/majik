using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="EffectDef.RestrictCombat"/> (#6234).</summary>
internal sealed class EffectDefRestrictCombatCase : RecordCase<EffectDef.RestrictCombat>
{
    private static DurationDef.Conditional Remains => new(Seq.Of(
        new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)));

    protected override EffectDef.RestrictCombat Make() =>
        new(new Affected.Target(0), Seq.Of(CombatRestriction.CannotBlock));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.RestrictCombat(new Affected.ThisObject(), Seq.Of(CombatRestriction.CannotBlock)),
        new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of(CombatRestriction.CannotBeBlocked)),
        new EffectDef.RestrictCombat(new Affected.Target(0), default, requirement:
            new(DeclarationAction.Attack, DurationDef.UntilEndOfTurn, Player: AttackPlayer.You)),
        new EffectDef.RestrictCombat(new Affected.Target(0), default, requirement:
            new(DeclarationAction.Block, DurationDef.UntilEndOfCombat, new Affected.Target(1))),
        new EffectDef.RestrictCombat(new Affected.Target(0),
            Seq.Of(CombatRestriction.CannotAttack, CombatRestriction.CannotBlock)),
        new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of(CombatRestriction.CannotBlock), Remains),
        new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of(CombatRestriction.CannotAttack), Remains),
    ];

    // A group is judged each time it is asked, which this record does not do (CR 611.2c); the other lists are no printed wording.
    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.RestrictCombat(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature))), Seq.Of(CombatRestriction.CannotBlock))),
        Refuse(() => new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of<CombatRestriction>())),
        Refuse(() => new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of(CombatRestriction.CannotAttack))),
        Refuse(() => new EffectDef.RestrictCombat(new Affected.Target(0),
            Seq.Of(CombatRestriction.CannotBlock, CombatRestriction.CannotAttack))),
        Refuse(() => new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of(CombatRestriction.CannotBeBlocked), Remains)),
    ];
}
