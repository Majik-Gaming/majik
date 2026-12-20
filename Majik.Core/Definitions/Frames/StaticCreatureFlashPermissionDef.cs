using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>The source's controller may cast creature spells of the named color at instant timing (CR 609.4, 611.3a, 702.8a).</summary>
public sealed record StaticCreatureFlashPermissionDef(ManaColor Color) : FrameDef
{
    internal sealed class Permission(ManaColor color) : IAbility
    {
        internal ManaColor Color { get; } = color;
    }

    internal override void Materialize(FrameBuildContext context)
    {
        var source = (Permanent)context.Card;
        var ability = context.Add(new Permission(Color));
        var filter = new CostSpellFilter.Both(new CostSpellFilter.Type(CardType.Creature), new CostSpellFilter.Color(Color));
        context.WhileOnBattlefield(() =>
        {
            var token = new object();
            FlashGrantRegistry.AddGrant(token, (spell, caster) =>
            {
                IReadOnlySet<ManaColor>? colors = null;
                return source.Zone == ZoneType.Battlefield && ReferenceEquals(source.Controller, caster)
                    && filter.Matches(spell, ref colors) && source.HasAttachedAbility(ability);
            });
            return () => FlashGrantRegistry.RemoveGrant(token);
        }, this);
    }
}
