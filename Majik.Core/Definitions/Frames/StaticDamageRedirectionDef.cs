using Majik.Core.Cards;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>CR 611.3b, 614.9. The current controller or attached host is read for each damage event.</summary>
public sealed record StaticDamageRedirectionDef(DamageMatch Damage, DamageDestination Destination, bool OnlyUntapped = false) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        var permanent = (Permanent)context.Card;
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new DamageRedirection(Damage, Destination, new(context.Owner, permanent.Ref, permanent),
            standing: permanent, onlyUntapped: OnlyUntapped), standingAbility: ability);
    }
}
