using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Simulation;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in TriggeredAbilityDef (#6085, PR B).</summary>
internal static class TriggeredAbilityDefCases
{
    internal sealed class TriggeredAbilityDefCase : FrameCase<TriggeredAbilityDef>
    {
        protected override TriggeredAbilityDef Make() => new TriggeredAbilityDef(new TriggerDef.YourStep(Majik.Core.StateMachine.StepStateType.Upkeep), new EffectDef.TransformSelf());

        // CR 603.1: each printed triggered ability is one ability whose program is the frame; a registry keyword's has none, and a granted
        // one is another source's. A keyword written as a frame (backup, CR 702.165a) has both the frame and its name.
        private static object? FrameOf(TriggeredAbility ability) => (ability.Program as TriggerProgram.FrameProgram)?.Frame;

        internal static readonly CopyReading OwnTriggeredAbilities = new("its own triggered abilities",
            (copy, _) => copy.Abilities.OfType<TriggeredAbility>()
                .Where(ability => (ability.KeywordName is null || ability.Program is TriggerProgram.FrameProgram)
                    // A chapter ability is its chapter frame's (CR 714.2).
                    && ability.Condition is not Majik.Core.CardData.Sagas.SagaChapter
                    && ReferenceEquals(ability.Source, copy)
                    // A tapped-for-mana trigger is its own frame's (TappedForManaDefCase).
                    && ability is not Majik.Core.Abilities.TappedForManaAbility
                    // CR 201.5a: an ability that names its granter was given by another object.
                    && (ability.Program as TriggerProgram.FrameProgram)?.Granter is null)
                .Select(FrameOf));

        protected override Shown<BuiltAbility> Built(TriggeredAbilityDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<TriggeredAbility>(
                ability => FrameOf(ability) ?? (object?)ability.KeywordName, frame));

        protected override Shown<CopySighting> OnACopy(TriggeredAbilityDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(OwnTriggeredAbilities, frame));
    }
}
