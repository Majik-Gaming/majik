using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The case of the "tapped for mana" triggered mana ability (CR 605.1b, 106.12a).</summary>
internal sealed class TappedForManaDefCase : FrameCase<TappedForManaDef>
{
    protected override TappedForManaDef Make() =>
        new(TapWording.YouTap, ObjectFilter.Is(CardType.Land), false, "{G}", true);

    internal override IEnumerable<object> Different() =>
    [
        new TappedForManaDef(TapWording.APlayerTaps, ObjectFilter.Is(CardType.Land), false, "{G}", true),
        new TappedForManaDef(TapWording.YouTap, ObjectFilter.Any, false, "{G}", true),
        new TappedForManaDef(TapWording.YouTap, ObjectFilter.Is(CardType.Land), true, "{G}", true),
        new TappedForManaDef(TapWording.YouTap, ObjectFilter.Is(CardType.Land), false, null, true),
        new TappedForManaDef(TapWording.YouTap, ObjectFilter.Is(CardType.Land), false, "{G}", false),
        new TappedForManaDef(TapWording.YouTap, ObjectFilter.Is(CardType.Land), false, "{G}", true, Attached: true),
        new TappedForManaDef(TapWording.YouTap, ObjectFilter.Is(CardType.Land), false, null, true, Mana: TappedMana.ChosenColor),
        new TappedForManaDef(TapWording.YouTap, ObjectFilter.Is(CardType.Land), false, "{G}", true, Damage: 1),
    ];

    private static readonly CopyReading Watchers = new("its tapped-for-mana abilities",
        (copy, _) => copy.Abilities.OfType<TappedForManaAbility>().Select(ability => (object?)nameof(TappedForManaAbility)));

    protected override Shown<BuiltAbility> Built(TappedForManaDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<TappedForManaAbility>());

    protected override Shown<CopySighting> OnACopy(TappedForManaDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Watchers, nameof(TappedForManaAbility)));
}
