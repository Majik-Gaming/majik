using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticTapManaGrantCase : FrameCase<StaticTapManaGrant>
{
    private static readonly CopyReading LiveTapManaGrants = new("its live tap mana grants and their recipients",
        (copy, _) => copy.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>()
            .Where(effect => ReferenceEquals(effect.Anchor, copy) && effect.Layer == Layer.Abilities && effect.IsLive())
            .Select(effect => (effect.Def.Affects, Mana: effect.Grant?.Ability.Def as TapManaDef))
            .Where(grant => grant.Mana is not null)
            .Select(grant => (object?)(grant.Affects, grant.Mana!)));

    protected override StaticTapManaGrant Make() => new(
        ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.HasCounters(), new TapManaDef(Seq.Of("{G}")));

    protected override Shown<BuiltAbility> Built(StaticTapManaGrant frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(StaticTapManaGrant frame) =>
        Shown<CopySighting>.Of(new CopySighting(LiveTapManaGrants, (Recipients(frame.Affected), frame.Granted)));

    private static Selector Recipients(ObjectFilter filter) =>
        filter is ObjectFilter.And(ObjectFilter.IsTheAttachedHost, var host)
            ? Selector.AttachedToMatching(host) : Selector.Permanents(filter);
}
