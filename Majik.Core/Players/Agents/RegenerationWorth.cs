using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Stack;

namespace Majik.Core.Players.Agents;

internal static class RegenerationWorth
{
    internal static int ForSource(GameContext game, Affected who, ICard source, Func<Permanent, bool>? givesUp)
    {
        var permanent = who switch
        {
            Affected.ThisObject => source as Permanent,
            Affected.AttachedHost => Affected.AttachedHost.Of(source),
            _ => null,
        };
        return permanent is not null && givesUp?.Invoke(permanent) != true ? For(game, permanent) : 0;
    }

    internal static int For(GameContext game, Permanent permanent)
    {
        if (permanent.Controller != game.Self || !permanent.IsPresentOnBattlefield || permanent.HasRegenerationShield
            || CombatAbilities.HasIndestructible(permanent)) return 0;
        foreach (var entry in game.Stack.ObjectsTopFirst)
        {
            var effect = entry switch
            {
                Spell spell => SpellEffect(spell, game),
                ActivatedAbility { Definition: ActivatedAbilityDef frame } => frame.Effect,
                _ => null,
            };
            if (effect is EffectDef.Regenerate regeneration && Hits(regeneration.Who)) return 0;
            if (effect is EffectDef.Destroy { CantBeRegenerated: false } destroy && Hits(destroy.Who))
                return SacrificeTradePolicy.Value(permanent);
            if (effect is EffectDef.DealDamage { Recipient: { } who, Amount: QuantityDef.Fixed damage } && Hits(who)
                && permanent.IsEffectivelyCreature() && damage.Value + permanent.MarkedDamage >= permanent.GetEffectiveToughness())
                return SacrificeTradePolicy.Value(permanent);

            bool Hits(Affected who) =>
                who is Affected.ThisObject && entry is ActivatedAbility ability && ability.Source == permanent
                || who is Affected.AttachedHost && entry is ActivatedAbility attached && Affected.AttachedHost.Of(attached) == permanent
                || who is Affected.Target && OntoTheStack.TargetsOf(entry).Contains(permanent)
                || who is Affected.Each each && each.IncludesFor(entry, permanent);
        }

        if (game.Combat is not { BlockersDeclared: true, CombatDamageDealt: false } combat
            || !permanent.IsEffectivelyCreature()) return 0;
        var fighters = SacrificeSituation.Fighting(combat, permanent);
        return fighters.Sum(p => p.CombatDamagePower()) + permanent.MarkedDamage >= permanent.GetEffectiveToughness()
            || fighters.Any(p => p.CombatDamagePower() > 0 && CombatAbilities.HasDeathtouch(p))
            ? SacrificeTradePolicy.Value(permanent) : 0;
    }

    private static EffectDef? SpellEffect(Spell spell, GameContext game)
    {
        if (spell.Program?.Origin.Face?.Spell is { } printed)
            return spell.WasKicked && printed.Kicked is { } kicked ? kicked.Effect : printed.Effect;
        return game.SpellDefinitions?.Invoke(spell.Card, spell.Controller)?.AsAnnounced(spell.WasKicked).Effect;
    }

    internal static int ForGroup(GameContext game, Affected.Each each, Func<Permanent, bool>? givesUp) =>
        game.Self.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(p => givesUp?.Invoke(p) != true && each.Includes(p, game.Self)).Sum(p => For(game, p));
}
