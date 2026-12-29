using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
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

    // CR 106.3, 601.2h-i. Mana from a Treasure is worth spending while something the caster controls reads it of this
    // cast (a grant of AsCast, or a cast trigger's "if") and the caster has such mana, floating or in a Treasure.
    internal static bool WantsTreasureMana(ICard spell, Player caster) =>
        caster.Game is { } game && (AGrantReadsIt(spell, caster, game) || ACastTriggerReadsIt(caster, game))
        && HasTreasureMana(caster);

    private static bool AGrantReadsIt(ICard spell, Player caster, Game.Game game)
    {
        if (game.Services.Effects.SpellKeywordGrants is not { Count: > 0 } grants
            || game.Services.TurnState.HasCastWithTreasureMana(caster)) return false;
        foreach (var (source, ability) in grants)
        {
            IReadOnlySet<ValueObjects.ManaColor>? colors = null;
            if (ability.Definition.Ordinal == SpellGrantOrdinal.FirstPaidWithTreasureManaEachTurn
                && source.IsPresentOnBattlefield && ReferenceEquals(source.Controller, caster)
                && source.HasAttachedAbility(ability) && ability.Definition.Filter.Matches(spell, ref colors)) return true;
        }
        return false;
    }

    private static bool ACastTriggerReadsIt(Player caster, Game.Game game)
    {
        var players = game.Players;
        for (var p = 0; p < players.Count; p++)
        {
            var battlefield = players[p].Zones.Battlefield.CardsView;
            for (var i = 0; i < battlefield.Count; i++)
            {
                if (battlefield[i] is not Card source || !ReferenceEquals(source.Controller, caster)
                    || !source.IsPresentOnBattlefield) continue;
                var abilities = source.Abilities;
                for (var j = 0; j < abilities.Count; j++)
                    if (abilities[j] is TriggeredAbility { ReadsTreasureManaOfYourCasts: true }) return true;
            }
        }
        return false;
    }

    private static bool HasTreasureMana(Player caster)
    {
        foreach (var unit in caster.ManaPool.Units)
            if (unit.Treasure) return true;
        foreach (var source in Payments.Payment.ManaSources(caster))
            if (source is Permanent { IsTapped: false } && Mana.ManaUnit.IsTreasureSource(source)) return true;
        return false;
    }
}
