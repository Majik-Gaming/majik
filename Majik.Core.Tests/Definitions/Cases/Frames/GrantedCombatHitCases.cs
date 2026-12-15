using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Simulation;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using static Majik.Core.Definitions.PrintedTransformCreatureFaces;
using static Majik.Core.Tests.Definitions.Cases.RecordParts;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in GrantedCombatHit (#6085, PR B).</summary>
internal static class GrantedCombatHitCases
{
    internal sealed class GrantedCombatHitCase : FrameCase<GrantedCombatHit>
    {
        protected override GrantedCombatHit Make() => new GrantedCombatHit(ObjectFilter.Is(CardType.Creature), new CombatHitConsequence.Draw(1));

        // CR 611.3a: one removable static ability, and a live grant of the trigger to the permanents it names (CR 613.1f).
        protected override Shown<BuiltAbility> Built(GrantedCombatHit frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(GrantedCombatHit frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveAbilityGrants,
                new AbilityDef.Triggered($"Whenever this creature deals combat damage to a player, {frame.Consequence.Text}.")));
    }
}
