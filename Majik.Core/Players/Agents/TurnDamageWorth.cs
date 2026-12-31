using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Stack;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

/// <summary>Values the same damage the shield would prevent, using public combat and stack objects.</summary>
internal static class TurnDamageWorth
{
    internal static int For(GameContext game, EffectDef.PreventAllDamageThisTurn shield, ICard? source, object? candidate,
        Func<Permanent, bool>? givesUp = null)
    {
        if (Waiting(game)) return 0;
        var damage = shield.Damage;
        var picks = candidate is null ? null : ImmutableHashSet.Create(EffectDef.PreventAllDamageThisTurn.DamageObjectOf(candidate));
        var bindings = new DamageMatchBindings(game.Self, (source as Card)?.Ref, source as Permanent, picks, picks);
        if (damage.From.Kind != DamageEndpointKind.ChosenSource) return Score(bindings);
        return Choices(game).Where(choice => choice.Matches(damage.From.Filter))
            .Select(choice => Score(bindings with { Chosen = choice })).DefaultIfEmpty(0).Max();

        int Score(DamageMatchBindings bound)
        {
            // A hit an earlier shield stops saves nothing more, so a second one is worth only what still arrives.
            var combat = damage.Kind == DamageKind.Noncombat ? 0
                : InteractionWorth.Fog(game, givesUp, damage, bound);
            return damage.Kind == DamageKind.Combat ? combat : combat + OnStack(game, damage, bound);
        }
    }

    internal static IReadOnlyDictionary<ObjectRef, int> ScoreChoices(GameContext game, DamageMatch damage)
    {
        return Choices(game).Where(choice => choice.Matches(damage.From.Filter)).ToDictionary(choice => choice.Object, choice =>
        {
            var bindings = new DamageMatchBindings(game.Self, Chosen: choice);
            var combat = damage.Kind == DamageKind.Noncombat ? 0 : InteractionWorth.Fog(game, match: damage, bindings: bindings);
            return combat + (damage.Kind == DamageKind.Combat ? 0 : OnStack(game, damage, bindings));
        });
    }

    private static IEnumerable<DamageSourceChoice> Choices(GameContext game)
    {
        var stack = game.Stack.TargetableOnStack().Select(StackEntry.Unwrap).OfType<IStackObject>()
            .Where(item => PublishedEffect(item) is not null && DamageSourceScope.SourceOf(item) is Card)
            .Select(item => DamageSourceChoice.Of((Card)DamageSourceScope.SourceOf(item)!, item));
        var fighting = game.Combat is { BlockersDeclared: true, CombatDamageDealt: false } combat
            ? combat.AttackingOrBlocking().Select(card => DamageSourceChoice.Of(card, null)) : [];
        return stack.Concat(fighting).DistinctBy(choice => choice.Object);
    }

    // Only read the already-published program on the stack. Asking whether those cards can be cast again could call us back.
    private static EffectDef? PublishedEffect(IStackObject item) => item switch
    {
        Spell { Program.Origin.Face.Spell: { } frame } spell =>
            spell.WasKicked && frame.Kicked is { } kicked ? kicked.Effect : frame.Effect,
        ActivatedAbility { Definition: ActivatedAbilityDef frame } => frame.Effect,
        TriggeredAbility trigger => trigger.DefinedEffect,
        _ => null,
    };

    /// <summary>Whether the bot's own prevention for this turn is still on the stack: what it saves is seen once it
    /// has resolved, and the bot has priority again before anything below it resolves (CR 117.3b, 608.1).</summary>
    internal static bool Waiting(GameContext game) =>
        game.Stack.TargetableOnStack().Any(entry => OwnPrevention(entry, game.Self));

    // Only wait for threats below this object. An opponent's response above it resolves first (CR 608.1).
    internal static bool OwnPrevention(IStackObject entry, Player self) =>
        entry.Controller == self && StackEntry.Unwrap(entry) is IStackObject item
        && PublishedEffect(item)?.IncludesTurnDamagePrevention() == true;

    private static int OnStack(GameContext game, DamageMatch match, DamageMatchBindings bindings)
    {
        if (game.Self.Game?.Services.Replacements is not { } bus) return 0;
        var value = 0;
        foreach (var entry in game.Stack.TargetableOnStack())
        {
            if (StackEntry.Unwrap(entry) is not IStackObject item || PublishedEffect(item) is not { } effect
                || DamageSourceScope.SourceOf(item) is not Card card) continue;
            using var resolving = DamageSourceScope.Enter(item);
            foreach (var recipient in Recipients(item, effect))
            {
                if (recipient is not (Player or Permanent)) continue;
                var amount = DamageShieldWorth.ComingFrom(effect, item, card, recipient);
                if (amount <= 0 || DamageFunnel.IntentFor(recipient, amount, card, combat: false) is not { } hit
                    || !match.Matches(hit, bindings) || bus.CantBePrevented(hit)) continue;
                amount = bus.DamageArriving(hit);
                if (amount == 0) continue;
                if (recipient is Player player)
                {
                    var harm = hit.SourceInfo?.PoisonToPlayers == true
                        ? new OpponentThreat.Harm(0, amount) : new OpponentThreat.Harm(amount, 0);
                    value += player != game.Self ? -amount : harm.Kills(player) ? 10_000 : amount;
                }
                else if (recipient is Permanent permanent)
                    value += (permanent.Controller == game.Self ? 1 : -1)
                        * (permanent.IsEffectivelyCreature() && (hit.SourceInfo?.Deathtouch == true
                            || amount + permanent.MarkedDamage >= permanent.GetEffectiveToughness())
                            ? SacrificeTradePolicy.GiveUpValue(permanent) : 0);
            }
        }
        return value;

        // A sweep names no targets, so everything its instruction can reach is asked.
        IEnumerable<object> Recipients(IStackObject item, EffectDef effect) =>
            effect.IncludesDamage(static damage => damage.Recipient is Affected.Each || damage.Players != DamagedPlayers.None)
                ? game.AllPlayers.Where(player => !player.HasLost).Cast<object>()
                    .Concat(game.AllPlayers.SelectMany(player => player.Zones.Battlefield.CardsView))
                    .Concat(OntoTheStack.TargetsOf(item)).Distinct()
                : OntoTheStack.TargetsOf(item);
    }
}
