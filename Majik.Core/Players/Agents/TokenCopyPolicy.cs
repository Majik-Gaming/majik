using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>The value of the removal and the copies, from the board both bots can see.</summary>
public static class TokenCopyPolicy
{
    internal static bool Judges(EffectDef? effect) => effect is EffectDef.CreateTokenCopies or EffectDef.ExileThenCopy;

    private static (EffectDef.CreateTokenCopies? Copies, bool Exiles) Read(EffectDef? effect) => effect switch
    {
        EffectDef.ExileThenCopy exile => (exile.Copy, true),
        EffectDef.CreateTokenCopies copy => (copy, false),
        _ => default,
    };

    internal static bool? WorthKicking(GameContext game, ICard card)
    {
        if (PrintedSpell(card) is not { Kicked: { } printedKicked } printed
            || !Judges(printed.Effect) && !Judges(printedKicked.Effect)) return null;
        if (game.SpellDefinitions?.Invoke(card, game.Self) is not { Kicked: { } kicked } spell
            || !Judges(spell.Effect) && !Judges(kicked.Effect)) return null;
        return KickedWorth(game, card, spell, kicked);
    }

    private static bool KickedWorth(GameContext game, ICard card, SpellDefinition spell, SpellDefinition kicked)
    {
        var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true);
        return Value(kicked) > Math.Max(0, Value(spell));

        double Value(SpellDefinition way)
        {
            if (way.Effect is not { } effect) return 0;
            var specs = way.TargetRequests.Select(request => request.Spec).ToArray();
            var pools = specs.Select(spec => (IReadOnlyList<object>)TargetEvaluator.Candidates(spec, game, chooser).ToArray()).ToList();
            return effect.ModeWorth(new ModeJudge.View(game, game.Self, new Seq<TargetSpec>(specs), pools, trackRemoved: false));
        }
    }

    internal static double? Worth(EffectDef effect, GameContext game, int slots, Func<int, TargetSpec> spec, TargetChooser chooser) =>
        Worth(effect, game, slot => (uint)slot < (uint)slots ? TargetEvaluator.Candidates(spec(slot), game, chooser).ToArray() : [],
            chooser.Source as Permanent);

    internal static double? Worth(EffectDef? effect, GameContext game, Func<int, IReadOnlyList<object>> pool, Permanent? source = null)
    {
        if (Read(effect) is not ({ } copies, var exiles)) return null;
        Player? target = copies.Creator?.Slot is { } recipient ? BestRecipient(game, pool(recipient)) : null;
        var vote = new Forecast(game);
        var count = copies.Count.For(game.Self);
        if (copies.Of is CopiedObject.Target original)
        {
            var best = double.NegativeInfinity;
            foreach (var candidate in pool(original.Slot))
                if (candidate is Permanent permanent)
                    best = Math.Max(best, vote.Score(copies, permanent, count, exiles, target));
            return double.IsNegativeInfinity(best) ? 0 : best;
        }
        return copies.Of is CopiedObject.ThisObject && source is not null
            ? vote.Score(copies, source, count, exiles, target) : null;
    }

    internal static double? ResolutionWorth(EffectDef effect, EffectContext context)
    {
        if (effect is not EffectDef.CreateTokenCopies copy || context.Resolution.Game is not { } game) return null;
        if (copy.Of.Resolve(context) is not { } chosen) return 0;
        var (original, reference) = chosen;
        var controller = reference is { } named ? ObjectViews.BattlefieldController(original, named) : original.Controller;
        var target = copy.Creator?.Slot is { } slot ? context.Target(slot) as Player : null;
        return new Forecast(game.AsSeenBy(context.Controller)).Score(copy, original,
            copy.Count.Evaluate(context), exiles: false, target, reference, controller);
    }

    /// <summary>The visible payoff before activation costs, or null for a different kind of ability.</summary>
    public static double? ActivationValue(IActivatedAbility ability, GameContext game) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent source }
        && Judges(frame.Effect) ? Worth(frame, source, game) : null;

    private static double? Worth(ActivatedAbilityDef frame, Permanent source, GameContext game) =>
        Worth(frame.Effect, game, frame.Targets.Count, slot => frame.Targets[slot], new TargetChooser(game.Self, source));

    /// <summary>Choose a creator or original for a spell, mode, or ability using its evaluated legal options.</summary>
    public static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        if (request.LegalCandidates is not [Permanent or Player, ..]) return null;
        return Read(request.Effect) is ({ } copies, var exiles) ? Pick(game, request, copies, exiles) : null;
    }

    private static SpellDef? PrintedSpell(ICard? card) =>
        card is Card { Definition: { } definition } held
            ? (definition.Faces is [var face] ? face : definition.AnnouncedFace(held))?.Spell : null;

    private static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request, EffectDef.CreateTokenCopies copies, bool exiles)
    {
        if (request.LegalCandidates[0] is Player && copies.Creator?.Slot is not null)
        {
            var recipient = BestRecipient(game, request.LegalCandidates);
            return recipient is null ? null : Answer(recipient);
        }
        if (request.LegalCandidates[0] is not Permanent || copies.Of is not CopiedObject.Target) return null;
        var vote = new Forecast(game);
        Player? target = null;
        if (copies.Creator?.Slot is not null)
            target = copies.Creator.Kind == CopyCreatorKind.TargetOpponent ? BestOpponent(game) : game.Self;
        var count = copies.Count.For(game.Self);
        double Value(Permanent permanent) => vote.Score(copies, permanent, count, exiles, target);

        var best = request.LegalCandidates.OfType<Permanent>().MaxBy(Value);
        if (best is null) return null;
        if (request.CopyRetarget?.CurrentTargets.FirstOrDefault() is Permanent kept && Value(kept) >= Value(best)) return [];
        return request.MinTargets == 0 && Value(best) <= 0 ? [] : Answer(best);
    }

    private static IReadOnlyList<object> Answer(object pick) => [pick];

    private static Player? BestRecipient(GameContext game, IReadOnlyList<object> candidates) =>
        candidates.OfType<Player>().Where(static player => player.IsInGame).MaxBy(player =>
            ContextOpponents.AreOpposed(game.Self, player) ? -OpponentThreat.Score(game.Self, player) : 1);

    private static Player? BestOpponent(GameContext game) => game.AllPlayers
        .Where(player => player.IsInGame && ContextOpponents.AreOpposed(game.Self, player))
        .MinBy(player => OpponentThreat.Score(game.Self, player));

    private sealed class Forecast(GameContext game)
    {
        // A copy going to the most dangerous opponent matters more than one going to another seat.
        private readonly Player? _threat = game.AllPlayers.Count > 2 ? OpponentThreat.Top(game, game.Self) : null;

        private double Side(Player player) => ContextOpponents.AreOpposed(game.Self, player)
            ? ReferenceEquals(player, _threat) ? -1.25 : -1 : 1;

        internal double Score(EffectDef.CreateTokenCopies copy, Permanent original, int count, bool exiles,
            Player? target, ObjectRef? reference = null, Player? originalController = null)
        {
            if (count <= 0) return 0;
            var controller = reference is null ? original.Controller : originalController;
            var removal = exiles && controller is not null ? -Side(controller) * ModeJudge.BoardWorth(original) : 0;
            var copies = CopyEffects.CopiableValuesOf(original, copy.Except?.ToExceptions(), reference).Spec.Values;
            var value = 1 + 0.2 * (copies.ManaValue + Math.Max(0, copies.Power.GetValueOrDefault()));
            var total = removal;
            foreach (var player in game.AllPlayers)
            {
                if (!player.IsInGame || !(copy.Creator?.Includes(player, game.Self, controller, target) ?? player == game.Self)) continue;
                // The original itself still wins the legend rule on its controller's battlefield.
                if (!exiles && original.IsPresentOnBattlefield && controller == player
                    && copies.Supertypes.Contains(CardSupertype.Legendary) && copies.Name == original.Name) continue;
                total += Side(player) * value * count;
            }
            return total;
        }

    }
}
