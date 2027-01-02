using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

/// <summary>What a shield against one chosen source would stop now: the damage that waits on the stack or that an
/// unblocked attacker is about to deal (CR 609.7a, 615.8). Public information only.</summary>
internal static class ChosenSourceShieldWorth
{
    internal readonly record struct Hit(DamageSourceChoice Source, int Amount);

    /// <summary>The next damage each source would deal to <paramref name="you"/>, the greatest first. Damage that
    /// another shield already stops, or that can't be prevented (CR 615.12), is left out.</summary>
    internal static IReadOnlyList<Hit> Coming(GameContext game, Player you)
    {
        List<Hit>? hits = null;
        foreach (var entry in game.Stack.TargetableOnStack())
        {
            var item = StackEntry.Unwrap(entry);
            if (DamageSourceScope.SourceOf(item) is not Card card || EffectOf(item, game) is not { } effect) continue;
            Add(DamageSourceChoice.Of(card, entry), DamageTo(you, item, effect, card), combat: false);
        }
        if (game.Combat is { BlockersDeclared: true, CombatDamageDealt: false } combat)
            foreach (var attacker in combat.AttackingCreatures(you))
                if (combat.IsUnblocked(attacker))
                    Add(DamageSourceChoice.Of(attacker, null), attacker.CombatDamagePower(), combat: true);
        return hits is null ? [] : [.. hits.OrderByDescending(hit => hit.Amount)];

        void Add(DamageSourceChoice source, int amount, bool combat)
        {
            if (amount <= 0) return;
            if (you.Replacements is { } bus && DamageFunnel.IntentFor(you, amount, source.Card, combat,
                    DamageSourceInfo.Of(source.Card) with { Object = source.Object }) is { } intent)
            {
                if (bus.CantBePrevented(intent)) return;
                amount = bus.DamageArriving(intent);
            }
            if (amount > 0) (hits ??= []).Add(new(source, amount));
        }
    }

    /// <summary>Whether <paramref name="life"/> gained now is what <paramref name="you"/> survive the damage that is coming
    /// with (CR 704.5a). A blocked attacker with trample isn't counted, so none may be there.</summary>
    internal static bool LifeAvertsLoss(GameContext game, Player you, int life)
    {
        if (life <= 0) return false;
        var total = Coming(game, you).Sum(hit => hit.Amount);
        return OpponentThreat.TakesTheLastLife(you, total) && !OpponentThreat.TakesTheLastLife(you, total - life)
            && !(game.Combat is { CombatDamageDealt: false } combat && combat.AttackingCreatures(you)
                .Any(attacker => !combat.IsUnblocked(attacker) && CombatAbilities.HasKeyword(attacker, "Trample")));
    }

    /// <summary>The life <paramref name="shield"/> would save its controller, twice that when the prevented amount is
    /// used again, and a win's worth when it is what keeps them alive. A shield of theirs on the stack takes its own hit.</summary>
    internal static int Of(GameContext game, EffectDef.PreventNextFromChosenSource shield, ICard source)
    {
        var quality = shield.Quality;
        if (quality is ObjectFilter.HasChosenColor)
        {
            if (source is not Permanent permanent || ColorChoice.CurrentOf(permanent) is not { } color) return 0;
            quality = ObjectFilter.Is(color);
        }
        var coming = Coming(game, game.Self);
        if (coming.Count == 0) return 0;
        var waiting = game.Stack.TargetableOnStack().Count(entry => ReferenceEquals(entry.Controller, game.Self)
            && EffectOf(StackEntry.Unwrap(entry), game) is EffectDef.PreventNextFromChosenSource);
        var stopped = coming.Where(hit => hit.Source.Matches(quality)).Skip(waiting).FirstOrDefault().Amount;
        if (stopped == 0) return 0;
        var total = coming.Sum(hit => hit.Amount);
        return OpponentThreat.TakesTheLastLife(game.Self, total) && !OpponentThreat.TakesTheLastLife(game.Self, total - stopped)
            ? SacrificeGain.Win
            : shield.Then == PreventedThen.Nothing ? stopped : 2 * stopped;
    }

    internal static EffectDef? EffectOf(object? item, GameContext game) => item switch
    {
        Spell { Program.Origin.Face.Spell: { } printed } spell =>
            spell.WasKicked && printed.Kicked is { } kicked ? kicked.Effect : printed.Effect,
        Spell spell => game.SpellDefinitions?.Invoke(spell.Card, spell.Controller)?.AsAnnounced(spell.WasKicked).Effect,
        ActivatedAbility { Definition: ActivatedAbilityDef frame } => frame.Effect,
        TriggeredAbility trigger => trigger.DefinedEffect,
        _ => null,
    };

    private static int DamageTo(Player you, object? item, EffectDef effect, Card source)
    {
        if (effect is EffectDef.Sequence sequence) return sequence.Steps.Sum(step => DamageTo(you, item, step, source));
        if (item is not IStackObject entry || effect is not EffectDef.DealDamage { Dealer: null } damage) return 0;
        var opposed = ContextOpponents.AreOpposed(entry.Controller, you);
        var hit = damage.Recipient is Affected.Target && OntoTheStack.TargetsOf(entry).Contains(you)
            || damage.Players switch
            {
                DamagedPlayers.Each => true,
                DamagedPlayers.Opponents => opposed,
                DamagedPlayers.You => ReferenceEquals(entry.Controller, you),
                _ => false,
            };
        return hit ? AmountOf(entry, damage, source) ?? 0 : 0;
    }

    /// <summary>How much <paramref name="damage"/> of the spell or ability <paramref name="entry"/> is now; null when it can't
    /// be told.</summary>
    internal static int? AmountOf(IStackObject entry, EffectDef.DealDamage damage, Card? source) =>
        damage.Amount is QuantityDef.X && entry is Spell spell ? spell.ChosenX ?? 0
            : AmountForecast.For(damage.Amount, entry.Controller, entry is Spell ? source : null, source as Permanent);
}
