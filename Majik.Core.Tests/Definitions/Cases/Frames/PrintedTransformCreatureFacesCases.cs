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

/// <summary>The frame cases of the records declared in PrintedTransformCreatureFaces (#6085, PR B).</summary>
internal static class PrintedTransformCreatureFacesCases
{
    internal sealed class PrintedTransformCreatureFacesPrintedMarkerCase : NoCardYetFrameCase<PrintedMarker>
    {
        protected override PrintedMarker Make() => new PrintedMarker(new PrintedKeyword("Trample", null, null));
    }

    internal sealed class PrintedTransformCreatureFacesManaWardCase : NoCardYetFrameCase<ManaWard>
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

    internal sealed class PrintedTransformCreatureFacesTapManaCase : FrameCase<TapMana>
    {
        protected override TapMana Make() => new TapMana(Seq.Of("{C}{C}"));

        // CR 605.1a: one mana ability for each output; a land's own basic types add theirs (CR 305.6, listed by the sweep).
        private static readonly CopyReading ManaAbilities = new("its mana abilities",
            (copy, _) => copy.Abilities.OfType<ManaAbility>().Select(ability => (object?)ability.ManaGenerated.ToBraceString()),
            face => FrameExpectations.IntrinsicMana(face));

        protected override Shown<BuiltAbility> Built(TapMana frame) =>
            Shown<BuiltAbility>.Of([.. frame.Outputs.Select(output =>
                BuiltAbility.Of<ManaAbility>(ability => ability.ManaGenerated.ToBraceString(), output))]);

        protected override Shown<CopySighting> OnACopy(TapMana frame) =>
            Shown<CopySighting>.Of(new CopySighting(ManaAbilities, [.. frame.Outputs]));
    }

    internal sealed class PrintedTransformCreatureFacesBinderActivationCase : NoCardYetFrameCase<BinderActivation>
    {
        protected override BinderActivation Make() => new BinderActivation(
            "{T}: This creature deals 1 damage to any target.", "Face");
    }

    internal sealed class PrintedTransformCreatureFacesTapTransformCase : NoCardYetFrameCase<TapTransform>
    {
        protected override TapTransform Make() => new TapTransform("creature", "{T}, Tap an untapped creature you control: Transform this creature.");
    }

    internal sealed class PrintedTransformCreatureFacesEndStepTransformCase : NoCardYetFrameCase<EndStepTransform>
    {
        protected override EndStepTransform Make() => new EndStepTransform(3,
            "At the beginning of your end step, if you gained 3 or more life this turn, transform this creature.");
    }
}
