using Majik.Core.Abilities;
using Majik.Core.CardData.Parsing;
using Majik.Core.Definitions;
using static Majik.Core.Definitions.PrintedTransformCreatureFaces;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>Cases for printed transform frames. The cases marked absent from generated definitions
/// have cards on printed flip or transform routes (#6187).</summary>
internal static class PrintedTransformCreatureFacesCases
{
    internal sealed class PrintedTransformCreatureFacesPrintedMarkerCase : NoGeneratedCardYetFrameCase<PrintedMarker>
    {
        protected override PrintedMarker Make() => new PrintedMarker(new PrintedKeyword("Trample", null, null));
    }

    internal sealed class PrintedTransformCreatureFacesManaWardCase : NoGeneratedCardYetFrameCase<ManaWard>
    {
        protected override ManaWard Make() => new ManaWard(new PrintedKeyword("Ward", "{3}", 3), new CostDef.Mana("{3}"));
    }

    internal sealed class PrintedTransformCreatureFacesPrintedActivationCase : FrameCase<PrintedActivation>
    {
        protected override PrintedActivation Make() => new PrintedActivation(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.Mana("{1}")), default, new EffectDef.TransformSelf(), TimingDef.AnyTime),
            "{1}: Transform this creature.");

        protected override Shown<BuiltAbility> Built(PrintedActivation frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<ActivatedAbility>(ability => ability.Definition, frame.Ability));

        protected override Shown<CopySighting> OnACopy(PrintedActivation frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnActivatedAbilities, frame.Ability));
    }

    internal sealed class PrintedTransformCreatureFacesBinderActivationCase : NoGeneratedCardYetFrameCase<BinderActivation>
    {
        protected override BinderActivation Make() => new BinderActivation(
            "{T}: This creature deals 1 damage to any target.", "Face");
    }

    internal sealed class PrintedTransformCreatureFacesTapTransformCase : NoGeneratedCardYetFrameCase<TapTransform>
    {
        protected override TapTransform Make() => new TapTransform("creature", "{T}, Tap an untapped creature you control: Transform this creature.");
    }

    internal sealed class PrintedTransformCreatureFacesEndStepTransformCase : NoGeneratedCardYetFrameCase<EndStepTransform>
    {
        protected override EndStepTransform Make() => new EndStepTransform(3,
            "At the beginning of your end step, if you gained 3 or more life this turn, transform this creature.");
    }
}
