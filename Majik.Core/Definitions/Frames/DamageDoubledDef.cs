using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>Which recipient a damage-doubling replacement covers (CR 120.1).</summary>
public enum DoubledDamageRecipient { Any, Opponent, OpponentOrTheirPermanent, You, ThisPermanent, Player }

/// <summary>CR 614.1a and 608.2h. Doubles damage selected by the source's current or last-known
/// characteristics and controller, with a separate recipient and combat restriction.</summary>
public sealed record DamageDoubledDef(ObjectFilter Sources, DoubledDamageRecipient Recipients, bool CombatOnly = false, bool SelfOnly = false) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        if (!Supports(Sources) || !Enum.IsDefined(Recipients))
            throw new NotSupportedException("Unsupported source or recipient for a damage multiplier.");
        var source = (Permanent)context.Card;
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        var match = new DamageMatch(
            new(SelfOnly ? DamageEndpointKind.Self : DamageEndpointKind.Filtered, Sources),
            new(Recipients switch
            {
                DoubledDamageRecipient.Any => DamageEndpointKind.Any,
                DoubledDamageRecipient.Opponent => DamageEndpointKind.Opponent,
                DoubledDamageRecipient.OpponentOrTheirPermanent => DamageEndpointKind.OpponentOrTheirPermanent,
                DoubledDamageRecipient.You => DamageEndpointKind.You,
                DoubledDamageRecipient.ThisPermanent => DamageEndpointKind.Self,
                DoubledDamageRecipient.Player => DamageEndpointKind.Players,
                _ => throw new NotSupportedException(),
            }), CombatOnly ? DamageKind.Combat : DamageKind.Any);
        context.Replace(new DamageDoubleReplacement(intent =>
            source.IsPresentOnBattlefield && source.HasAttachedAbility(ability) && source.Controller is { } you
            && match.Matches(intent, new DamageMatchBindings(you, source.Ref, source)), source, match.RequiresCreatureSource));
    }

    internal static bool Supports(ObjectFilter filter) => DamageMatch.SupportsSourceFilter(filter);
}
