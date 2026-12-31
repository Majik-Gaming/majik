using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in MaxSpeedDef (#6085, PR B).</summary>
internal static class MaxSpeedDefCases
{
    internal sealed class MaxSpeedDefCase : FrameCase<MaxSpeedDef>
    {
        protected override MaxSpeedDef Make() => new MaxSpeedDef(new GraveyardCastPermissionDef());

        private static readonly CopyReading Grants = new("the copied max speed grants",
            (copy, _) => copy.Abilities.OfType<ConditionalSelfGrant>().Where(SpeedRules.IsMaxSpeedGrant)
                .Select<ConditionalSelfGrant, object?>(grant => grant.Ability.GetType()));

        protected override Shown<BuiltAbility> Built(MaxSpeedDef frame) => Shown<BuiltAbility>.Of(
            [.. ChildTypes(frame).Select(type => BuiltAbility.Of<ConditionalSelfGrant>(
                grant => SpeedRules.IsMaxSpeedGrant(grant) ? grant.Ability.GetType() : null, type))]);

        protected override Shown<CopySighting> OnACopy(MaxSpeedDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(Grants, [.. ChildTypes(frame)]));

        private static IEnumerable<Type> ChildTypes(MaxSpeedDef frame) => frame.Abilities.Select(ability => ability switch
        {
            ActivatedAbilityDef => typeof(ActivatedAbility),
            TriggeredAbilityDef => typeof(TriggeredAbility),
            TapManaDef => typeof(ManaAbility),
            AbilityDef.Static => typeof(FrameBuildContext.StaticAbility),
            AbilityDef.Keyword => typeof(KeywordAbility),
            CostModifierDef => typeof(CostModifierAbility),
            GraveyardCastPermissionDef => typeof(GraveyardCastPermissionDef.GraveyardCastPermission),
            _ => throw new InvalidOperationException($"No build expectation for {ability}.")
        });
    }
}
