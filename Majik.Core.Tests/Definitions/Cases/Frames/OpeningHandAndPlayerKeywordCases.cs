using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class OpeningHandActionDefCase : FrameCase<OpeningHandActionDef>
{
    private static readonly CopyReading Actions = new("its own actions from the opening hand",
        (copy, _) => copy.Abilities.OfType<OpeningHandAbility>().Select(a => (object?)a.Action));

    protected override OpeningHandActionDef Make() => new(OpeningHandMoment.YourFirstUpkeep, Draw(1));

    internal override IEnumerable<object> Different() =>
    [
        new OpeningHandActionDef(),
        new OpeningHandActionDef(OpeningHandMoment.TheFirstUpkeep, Draw(1)),
        new OpeningHandActionDef(OpeningHandMoment.YourFirstUpkeep, Draw(2)),
        new OpeningHandActionDef(OpeningHandMoment.YourFirstUpkeep, Draw(1), momentLast: true),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new OpeningHandActionDef(OpeningHandMoment.YourFirstUpkeep, null, false)),
        Refuse(() => new OpeningHandActionDef(OpeningHandMoment.BeginOnBattlefield, new EffectDef.BecomeMonarch(), false)),
    ];

    protected override Shown<BuiltAbility> Built(OpeningHandActionDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<OpeningHandAbility>());

    protected override Shown<CopySighting> OnACopy(OpeningHandActionDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Actions, frame));

    private static EffectDef.Draw Draw(int cards) => new(new QuantityDef.Fixed(cards));
}

internal sealed class PlayerKeywordDefCase : FrameCase<PlayerKeywordDef>
{
    protected override PlayerKeywordDef Make() => new(PlayerKeyword.Hexproof);

    internal override IEnumerable<object> Different() => [new PlayerKeywordDef(PlayerKeyword.Shroud)];

    protected override Shown<BuiltAbility> Built(PlayerKeywordDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(PlayerKeywordDef frame) =>
        Shown<CopySighting>.Nothing("the grant is on the player, made again while the copy is on the battlefield");
}
