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

/// <summary>The frame cases of the records declared in TriggeredAbilityDef (#6085, PR B).</summary>
internal static class TriggeredAbilityDefCases
{
    internal sealed class TriggeredAbilityDefCase : FrameCase<TriggeredAbilityDef>
    {
        protected override TriggeredAbilityDef Make() => new TriggeredAbilityDef(new TriggerDef.YourStep(Majik.Core.StateMachine.StepStateType.Upkeep), new EffectDef.TransformSelf());

        // CR 603.1: each printed triggered ability is one ability whose program is the frame; a keyword's has none, and a granted one is another source's.
        private static object? FrameOf(TriggeredAbility ability) => (ability.Program as TriggerProgram.FrameProgram)?.Frame;

        private static readonly CopyReading OwnTriggeredAbilities = new("its own triggered abilities",
            (copy, _) => copy.Abilities.OfType<TriggeredAbility>()
                .Where(ability => ability.KeywordName is null && ReferenceEquals(ability.Source, copy) && ability.Program is TriggerProgram.FrameProgram)
                .Select(FrameOf));

        protected override Shown<BuiltAbility> Built(TriggeredAbilityDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<TriggeredAbility>(FrameOf, frame));

        protected override Shown<CopySighting> OnACopy(TriggeredAbilityDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(OwnTriggeredAbilities, frame));
    }
}
