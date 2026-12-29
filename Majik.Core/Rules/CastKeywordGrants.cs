using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Rules;

/// <summary>CR 601.2i, 604.1, 613.1f. Snapshot each grant after the costs are paid, from the registered
/// sources that still have the ability and are controlled by the caster.</summary>
internal static class CastKeywordGrants
{
    internal static IReadOnlyList<TriggeredAbility> AsCast(
        Spells.ISpell spell, Player caster, ZoneType castFrom, GameContext view)
    {
        if (caster.Game?.Services.Effects.SpellKeywordGrants is not { Count: > 0 } grants) return [];
        List<TriggeredAbility>? instances = null;
        foreach (var (source, ability) in grants)
        {
            if (!source.IsPresentOnBattlefield || !ReferenceEquals(source.Controller, caster)
                || !source.HasAttachedAbility(ability) || !ability.Definition.Gives(spell, castFrom, caster, view)) continue;

            // CR 702.85c. Each instance has its own firing, with the same announced cast value as a printed one.
            for (var i = 0; i < ability.Definition.Instances; i++)
                (instances ??= []).Add(CascadeHelper.Build(spell.Card, caster));
        }
        return instances ?? (IReadOnlyList<TriggeredAbility>)[];
    }
}
