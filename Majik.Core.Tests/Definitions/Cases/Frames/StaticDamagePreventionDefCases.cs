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

/// <summary>The frame cases of the records declared in StaticDamagePreventionDef (#6085, PR B).</summary>
internal static class StaticDamagePreventionDefCases
{
    internal sealed class StaticNoncombatDamagePreventionDefCase : FrameCase<StaticNoncombatDamagePreventionDef>
    {
        protected override StaticNoncombatDamagePreventionDef Make() => new StaticNoncombatDamagePreventionDef(ObjectFilter.Is(CardSubtype.Spirit));

        // CR 615.1, 611.3a: a removable static ability, and a prevention effect in force while the permanent is on the battlefield.
        protected override Shown<BuiltAbility> Built(StaticNoncombatDamagePreventionDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(StaticNoncombatDamagePreventionDef frame) =>
            Shown<CopySighting>.Nothing("the shield is one replacement, counted by Replacements");

        protected override int Replacements(StaticNoncombatDamagePreventionDef frame) => 1;
    }
}
