using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Rules;

/// <summary>
/// CR 601.2i, 604.1 — the keywords the static abilities in play give to a spell as it becomes cast
/// (<see cref="StaticSpellKeywordGrantDef"/>), read once, after the costs are paid, from the abilities each source has
/// then (CR 613.1f): a source that left or lost its abilities while the spell was being paid for gives nothing, and one
/// that goes after the spell is cast takes nothing back (CR 113.7a). The one reader of those grants: the cast pipeline
/// asks it and publishes what it returns with the cast.
/// </summary>
internal static class CastKeywordGrants
{
    /// <summary>The cascade triggers of one cast, one for each instance given, in the order of the seats and of each
    /// battlefield. The mana value is the spell's as cast, X included (CR 202.3e, 702.85a).</summary>
    internal static IReadOnlyList<TriggeredAbility> AsCast(
        Spells.ISpell spell, Player caster, ZoneType castFrom, IReadOnlyList<Player> allPlayers)
    {
        List<TriggeredAbility>? instances = null;
        // Read once, before this cast is recorded, so every source sees the same answer (CR 601.2i).
        var firstPaidWithTreasureMana = spell is Spells.Spell { ManaSpent.Treasure: > 0 }
            && caster.Game is { } game && !game.Services.TurnState.HasCastWithTreasureMana(caster);
        foreach (var player in allPlayers)
        {
            var battlefield = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < battlefield.Count; i++)
            {
                var source = battlefield[i];
                // CR 109.5 — "you" is the controller of the source now, wherever its card sits.
                if (!ReferenceEquals(source.Controller, caster)) continue;
                var abilities = source.Abilities;
                for (var j = 0; j < abilities.Count; j++)
                {
                    if (abilities[j] is not StaticSpellKeywordGrantDef.Grant { Definition: var grant } || !grant.Gives(spell.Card, castFrom, firstPaidWithTreasureMana))
                        continue;
                    // CR 702.85c — each instance triggers separately.
                    for (var n = 0; n < grant.Instances; n++)
                        (instances ??= []).Add(Build(grant.Granted, spell, caster));
                }
            }
        }
        return instances ?? (IReadOnlyList<TriggeredAbility>)[];
    }

    // CR 106.3, 601.2h-i. Mana from a Treasure is worth spending while something the caster controls reads it of this
    // cast (the grant of AsCast, or a cast trigger's "if") and the caster has such mana, floating or in a Treasure.
    internal static bool WantsTreasureMana(Card spell, Player caster)
    {
        if (caster.Game is not { } game) return false;
        var first = !game.Services.TurnState.HasCastWithTreasureMana(caster);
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
                {
                    if (abilities[j] is TriggeredAbility { ReadsTreasureManaOfYourCasts: true }
                        || first && abilities[j] is StaticSpellKeywordGrantDef.Grant
                            { Definition: { Ordinal: SpellGrantOrdinal.FirstPaidWithTreasureManaEachTurn } grant }
                        && grant.Gives(spell, spell.Zone, firstPaidWithTreasureMana: true))
                        return HasTreasureMana(caster);
                }
            }
        }
        return false;

        static bool HasTreasureMana(Player caster)
        {
            foreach (var unit in caster.ManaPool.Units)
                if (unit.Treasure) return true;
            foreach (var source in Payments.Payment.ManaSources(caster))
                if (source is Permanent { IsTapped: false } && Mana.ManaUnit.IsTreasureSource(source)) return true;
            return false;
        }
    }

    private static TriggeredAbility Build(GrantedSpellKeyword keyword, Spells.ISpell spell, Player caster) => keyword switch
    {
        GrantedSpellKeyword.Cascade => CascadeHelper.Build(spell.Card, caster, SpellManaValue.Of(spell)),
        _ => throw new ArgumentOutOfRangeException(nameof(keyword), keyword, null),
    };
}
