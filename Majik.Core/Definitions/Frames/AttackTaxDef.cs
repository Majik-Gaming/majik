using Majik.Core.Combat;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>
/// "Creatures can't attack you unless their controller pays {cost} for each of those creatures" (CR 508.1d, 508.1g-h): a
/// static ability's cost to attack its present controller, and with <paramref name="Planeswalkers"/> the planeswalkers
/// that player controls (CR 109.5, 802.3a). It is in force while the permanent is on the battlefield and has the ability
/// (CR 604.1, 613.1f).
/// </summary>
/// <param name="Attackers">The creatures it costs; null is every creature.</param>
/// <param name="Planeswalkers">Whether it also protects the controller's planeswalkers.</param>
/// <param name="Generic">The generic mana for each creature, a printed number or a count read as the attack is declared.</param>
public sealed record AttackTaxDef(ObjectFilter? Attackers, bool Planeswalkers, Quantity Generic) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, new FrameBuildContext.StaticAbility(), (source, ability) =>
        {
            var registry = context.Build.Services.AttackRestrictions;
            return () =>
            {
                var tax = PayPerAttackerRestriction.Of(source, ability, Attackers, Planeswalkers, Generic);
                registry.Register(tax);
                return () => registry.Unregister(tax);
            };
        });
}
