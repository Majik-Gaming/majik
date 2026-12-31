using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Value the damage gained and lost at its actual destinations, using public combat and the stack.</summary>
internal sealed class DamageRedirectTargets() : TargetChoice(78, 68, 66)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.MaxTargets != 1) return null;
        var source = request.DamageForecastSource ?? game.Stack.LatestCastBy(self)?.Card;
        if (request.SourceIsSpell != false && RedirectsToBearer(source))
            return [.. request.LegalCandidates.OrderByDescending(candidate => BearerValue(self, candidate)).Take(1)];
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (effect is not EffectDef.RedirectDamage redirect) return null;
        var picks = request.LegalCandidates.OrderByDescending(candidate => Value(game, redirect, source, candidate, slot))
            .ThenByDescending(candidate => Fallback(candidate, self, redirect.Destination.Kind == DamageDestinationKind.Target
                && redirect.Destination.Slot == slot)).Take(1).ToArray();
        return picks.Length > 0 ? picks : null;
    }

    internal static bool RedirectsToBearer(ICard? card) => card is Card { Definition.Faces: [var face, ..] }
        && CurrentCharacteristics.HasSubtype(card, CardSubtype.Aura)
        && face.Abilities.Any(ability => ability is StaticDamageRedirectionDef { Destination.Kind: DamageDestinationKind.Attached });

    internal static int BearerValue(Player you, object candidate)
    {
        if (candidate is not Permanent { Controller: { } controller } bearer) return 0;
        if (CombatAbilities.HasIndestructible(bearer)) return controller == you ? 1 : 0;
        return ContextOpponents.AreOpposed(you, controller) ? 1 + SacrificeTradePolicy.GiveUpValue(bearer) : -1;
    }

    /// <summary>What naming each source is worth once the targets are known (CR 609.7a).</summary>
    internal static IReadOnlyDictionary<ObjectRef, int> SourceValues(GameContext game, EffectDef.RedirectDamage redirect,
        ICard? source, object? target, Player controller)
    {
        var values = new Dictionary<ObjectRef, int>();
        Value(game, redirect, source, target, controller: controller, bySource: values);
        return values;
    }

    internal static int Value(GameContext game, EffectDef.RedirectDamage redirect, ICard? source,
        object? candidate = null, int slot = 0, Player? controller = null, Dictionary<ObjectRef, int>? bySource = null)
    {
        var you = controller ?? game.Self;
        if (you.Replacements is not { } bus) return 0;
        var stackTargets = game.Stack.TargetableOnStack();
        if (stackTargets.Any(entry => entry.Controller == you
            && !ReferenceEquals(StackEntry.Unwrap(entry), game.Stack.CurrentlyResolving)
            && ChosenSourceShieldWorth.EffectOf(StackEntry.Unwrap(entry), game) is EffectDef.RedirectDamage)) return 0;

        var targets = candidate is null ? null : ImmutableHashSet.Create(EffectDef.PreventAllDamageThisTurn.DamageObjectOf(candidate));
        var bindings = new DamageMatchBindings(you, (source as Card)?.Ref, source as Permanent);
        var best = 0;
        var board = game.AllPlayers.Where(player => player.IsInGame).SelectMany(player => player.Zones.Battlefield.CardsView)
            .OfType<Permanent>().Where(card => card.IsPresentOnBattlefield).ToArray();
        foreach (var entry in stackTargets)
        {
            var item = StackEntry.Unwrap(entry);
            if (item is not IStackObject stack || DamageSourceScope.SourceOf(item) is not Card dealer
                || ChosenSourceShieldWorth.EffectOf(item, game) is not { } effect) continue;
            using var resolving = DamageSourceScope.Enter(item);
            var recipients = effect.IncludesDamage(static damage => damage.Recipient is Affected.Each || damage.Players != DamagedPlayers.None)
                ? game.AllPlayers.Cast<object>().Concat(board).Concat(OntoTheStack.TargetsOf(stack)).Distinct()
                : OntoTheStack.TargetsOf(stack);
            foreach (var target in recipients)
                Score(dealer, target, DamageShieldWorth.ComingFrom(effect, stack, dealer, target), combat: false);
        }
        if (game.Combat is { BlockersDeclared: true, CombatDamageDealt: false } combat)
        {
            foreach (var attacker in combat.AttackingCreatures())
                if (combat.IsUnblocked(attacker) && combat.DefenderOf(attacker) is { } defender)
                    Score(attacker, defender, attacker.CombatDamagePower(), combat: true);
            foreach (var body in board)
                foreach (var fighter in SacrificeSituation.Fighting(combat, body))
                    Score(fighter, body, fighter.CombatDamagePower(), combat: true);
        }

        return best;

        void Score(Card dealer, object target, int amount, bool combat)
        {
            if (amount <= 0 || DamageFunnel.IntentFor(target, amount, dealer, combat) is not { } hit) return;
            var live = bindings with
            {
                Chosen = DamageSourceChoice.Of(dealer, DamageSourceScope.Current),
                Sources = targets is not null && redirect.Damage.From.Slot == slot ? targets
                    : ImmutableHashSet.Create(new DamageObject(DamageMatch.SourceReference(hit), null)),
                Recipients = targets is not null && redirect.Damage.To.Slot == slot
                    && redirect.Damage.From.Kind != DamageEndpointKind.Target ? targets
                    : ImmutableHashSet.Create(EffectDef.PreventAllDamageThisTurn.DamageObjectOf(target)),
            };
            if (!redirect.Damage.Matches(hit, live) || bus.PreviewSingleDamage(hit) is not { } arriving || arriving.Target != target)
                return;
            if (redirect.Destination.Kind == DamageDestinationKind.Target && (candidate is null || redirect.Destination.Slot != slot)
                || redirect.Destination.Kind == DamageDestinationKind.ChosenPermanent && candidate is null)
            {
                foreach (var possible in redirect.Destination.Kind == DamageDestinationKind.ChosenPermanent
                    ? board.Where(body => body.Controller == you && (body.IsEffectivelyCreature() || body.IsEffectivePlaneswalker())).Cast<object>()
                    : game.AllPlayers.Cast<object>().Concat(board))
                    Try(possible);
            }
            else Try(candidate);

            void Try(object? bound)
            {
                if (redirect.Destination.Redirect(arriving, live, TrackedObject.Of(bound as Permanent), bound as Player) is not { } moved
                    || moved.Target == target) return;
                var final = bus.PreviewSingleDamage(moved);
                var gain = Loss(arriving, you) - Loss(final, you);
                best = Math.Max(best, gain);
                if (bySource is not null && live.Chosen is { } named)
                    bySource[named.Object] = Math.Max(bySource.GetValueOrDefault(named.Object, int.MinValue), gain);
            }
        }
    }

    private static int Loss(DamageIntent? hit, Player you)
    {
        if (hit is null) return 0;
        if (hit.TargetPlayer is { } player)
            return (player == you ? 1 : -1) * (hit.Amount +
                (OpponentThreat.TakesTheLastLife(player, hit.Amount) && hit.SourceInfo?.PoisonToPlayers != true ? 10000 : 0));
        if (hit.TargetPermanent is not { } permanent) return 0;

        var counters = hit.TargetPlaneswalker is not null ? permanent.GetEffectiveLoyalty() ?? 0
            : hit.TargetBattle is not null ? permanent.Counters.Count(Counters.CounterType.Defense) : 0;
        var dies = hit.TargetCreature is { } creature && !CombatAbilities.HasIndestructible(creature)
            && (hit.Amount + creature.MarkedDamage >= creature.GetEffectiveToughness() || hit.SourceInfo?.Deathtouch == true);
        var loss = dies || counters > 0 && hit.Amount >= counters
            ? SacrificeTradePolicy.GiveUpValue(permanent) : Math.Min(hit.Amount, counters);
        return permanent.Controller == you ? loss : -loss;
    }

    private static int Fallback(object candidate, Player you, bool destination) => candidate switch
    {
        Player player => (player == you) == destination ? -10 : 10,
        Permanent body => (body.Controller == you) == destination
            ? -SacrificeTradePolicy.GiveUpValue(body) : SacrificeTradePolicy.GiveUpValue(body),
        _ => 0,
    };
}
