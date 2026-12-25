using Majik.Core.Cards;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>The source's controller may cast the spells the filter names at instant timing (CR 109.5, 609.4, 611.3a,
/// 702.8a). The filter is read from the spell as it is proposed, so a face of a card is judged by its own type, subtype
/// and colour (CR 709.3a, 716.3b, 721.3b).</summary>
public sealed record StaticFlashPermissionDef : FrameDef
{
    public StaticFlashPermissionDef(CostSpellFilter spells)
    {
        ArgumentNullException.ThrowIfNull(spells);
        if (!ReadsTheSpellAlone(spells))
            throw new ArgumentException("A flash permission reads card types, subtypes and colours of the spell.", nameof(spells));
        Spells = spells;
    }

    public CostSpellFilter Spells { get; }

    private static bool ReadsTheSpellAlone(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Type or CostSpellFilter.Subtype or CostSpellFilter.Color => true,
        CostSpellFilter.Both both => ReadsTheSpellAlone(both.Left) && ReadsTheSpellAlone(both.Right),
        CostSpellFilter.Either either => ReadsTheSpellAlone(either.Left) && ReadsTheSpellAlone(either.Right),
        _ => false,
    };

    internal sealed class Permission(CostSpellFilter spells) : FrameBuildContext.StaticAbility
    {
        internal CostSpellFilter Spells { get; } = spells;
    }

    internal override void Materialize(FrameBuildContext context)
    {
        var source = (Permanent)context.Card;
        var ability = context.Add(new Permission(Spells));
        var filter = Spells;
        context.WhileOnBattlefield(() =>
        {
            var token = new object();
            // HasAttachedAbility below answers CR 613.1f for this ability alone, so an ability given later is kept.
            using var marked = Majik.Core.Effects.StandingSource.Of(null);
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
