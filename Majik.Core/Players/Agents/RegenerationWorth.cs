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
        var permanent = who.FromSource(source);
        return permanent is not null && givesUp?.Invoke(permanent) != true ? For(game, permanent) : 0;
    }

    internal static int For(GameContext game, Permanent permanent)
    {
        if (permanent.Controller != game.Self || !permanent.IsPresentOnBattlefield || permanent.HasRegenerationShield
            || CombatAbilities.HasIndestructible(permanent)) return 0;
        foreach (var entry in game.Stack.ObjectsTopFirst)
        {
            if (TurnDamageWorth.OwnPrevention(entry, game.Self)) return 0;
            var effect = EffectOf(entry, game);
            if (effect is EffectDef.Regenerate regeneration && Hits(entry, regeneration.Who, permanent)) return 0;
            if (effect is EffectDef.Destroy { CantBeRegenerated: false } destroy && Hits(entry, destroy.Who, permanent))
                return SacrificeTradePolicy.Value(permanent);
            if (effect is EffectDef.DealDamage { Recipient: { } who, Amount: QuantityDef.Fixed damage } && Hits(entry, who, permanent)
                && permanent.IsEffectivelyCreature() && SacrificeSituation.DamageFrom(entry, permanent, damage.Value)
                    + permanent.MarkedDamage >= permanent.GetEffectiveToughness())
                return SacrificeTradePolicy.Value(permanent);
        }

        if (game.Combat is not { BlockersDeclared: true, CombatDamageDealt: false } combat
            || !permanent.IsEffectivelyCreature()) return 0;
        return SacrificeSituation.DiesOf(SacrificeSituation.CombatHits(permanent, SacrificeSituation.Fighting(combat, permanent)), permanent)
            ? SacrificeTradePolicy.Value(permanent) : 0;
    }

    // CR 117.3b. Reassess combat after an already announced regeneration resolves.
    internal static bool Pending(GameContext game, Permanent permanent)
    {
        foreach (var entry in game.Stack.ObjectsTopFirst)
            if (entry.Controller == game.Self && EffectOf(entry, game) is EffectDef.Regenerate regeneration
                && Hits(entry, regeneration.Who, permanent)) return true;
        return false;
    }

    private static EffectDef? EffectOf(IStackObject entry, GameContext game) => entry switch
    {
        Spell spell => SpellEffect(spell, game),
        ActivatedAbility { Definition: ActivatedAbilityDef frame } => frame.Effect,
        _ => null,
    };

    internal static bool Hits(IStackObject entry, Affected who, Permanent permanent) =>
        who is Affected.ThisObject && entry is ActivatedAbility ability && ability.Source == permanent
        || who is Affected.AttachedHost && entry is ActivatedAbility attached && Affected.AttachedHost.Of(attached) == permanent
        || who is Affected.Target && OntoTheStack.TargetsOf(entry).Contains(permanent)
        || who is Affected.Each each && each.IncludesFor(entry, permanent);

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
