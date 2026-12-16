using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The case of the shared tap-for-mana frame (#5894).</summary>
internal sealed class TapManaDefCase : FrameCase<TapManaDef>
{
    protected override TapManaDef Make() => new TapManaDef(Seq.Of("{C}{C}"));

    // CR 605.1a: one mana ability for each output; a land's own basic types add theirs (CR 305.6, listed by the sweep).
    private static readonly CopyReading ManaAbilities = new("its mana abilities",
        (copy, _) => copy.Abilities.OfType<ManaAbility>().Select(ability => (object?)ability.ManaGenerated.ToBraceString()),
        face => FrameExpectations.IntrinsicMana(face));

    protected override Shown<BuiltAbility> Built(TapManaDef frame) =>
        Shown<BuiltAbility>.Of([.. frame.Outputs.Select(output =>
            BuiltAbility.Of<ManaAbility>(ability => ability.ManaGenerated.ToBraceString(), output))]);

    protected override Shown<CopySighting> OnACopy(TapManaDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(ManaAbilities, [.. frame.Outputs]));
}
