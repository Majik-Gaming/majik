using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

/// <summary>Values the difference in the actual targeting and blocking rules when a color changes.</summary>
internal static class ColorChangeWorth
{
    private static readonly ImmutableArray<ManaColor> Colors =
        [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];

    internal sealed record Offer(EffectDef.ChangeColors Change, IReadOnlyList<object> Targets, bool Single)
        : DecisionContext(Single ? DecisionReason.Color : DecisionReason.Modes,
            Single ? "Choose a color" : "Choose one or more colors")
    {
        internal ManaColor BestColor() => View is { } game ? Best(game, Change, Targets).Color : ManaColor.White;

        internal IReadOnlyList<int> BestOptions() => [Colors.IndexOf(BestColor())];
    }

    internal static bool ChangesColors(EffectDef? effect)
    {
        if (effect is EffectDef.ChangeColors) return true;
        if (effect is not EffectDef.Instructions steps) return false;
        for (var i = 0; i < steps.Steps.Count; i++)
            if (ChangesColors(steps.Steps[i])) return true;
        return false;
    }

    internal static bool IsActivation(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame } && ChangesColors(frame.Effect);

    internal static bool HasActivation(Player player)
    {
        var cards = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < cards.Count; i++)
        {
            if (cards[i] is not Card { IsPresentOnBattlefield: true } card) continue;
            var abilities = card.Abilities;
            for (var j = 0; j < abilities.Count; j++)
                if (abilities[j] is IActivatedAbility activation && IsActivation(activation)) return true;
        }

        return false;
    }

    internal static (ManaColor Color, int Value) Best(GameContext game, EffectDef.ChangeColors change, IReadOnlyList<object> targets)
    {
        if (change.Choice == ColorChangeChoice.Fixed)
            return (ManaColor.White, Score(game, change, targets, change.Colors.ToImmutableHashSet()));

        var best = ManaColor.White;
        var value = int.MinValue;
        foreach (var color in Colors)
        {
            var score = Score(game, change, targets, ImmutableHashSet.Create(color));
            if (score <= value) continue;
            best = color;
            value = score;
        }
        return (best, value);
    }

    private static int Score(GameContext game, EffectDef.ChangeColors change, IReadOnlyList<object> targets,
        ImmutableHashSet<ManaColor> colors)
    {
        var value = 0;
        List<(Permanent Creature, ImmutableHashSet<ManaColor> After)>? creatures = null;
        foreach (var raw in targets)
        {
            var target = StackEntry.Unwrap(raw);
            var before = target switch
            {
                Permanent permanent => CurrentCharacteristics.Colors(permanent),
                Spell spell => CurrentCharacteristics.Colors(spell),
                _ => null,
            };
            if (before is null) continue;
            var after = change.InAddition ? colors.Union(before) : colors;
            if (after.SetEquals(before)) continue;
            value += Response(game, target, after);
            if (target is Permanent candidate && candidate.IsEffectivelyCreature()) (creatures ??= []).Add((candidate, after));
        }
        return creatures is null ? value : value + CombatValue(game, creatures);
    }

    /// <summary>What the color is worth on one target; nothing while another change of its color by the same player waits.</summary>
    internal static int Of(GameContext game, EffectDef.ChangeColors change, object target) =>
        IsPending(game, StackEntry.Unwrap(target)) ? 0 : Best(game, change, [target]).Value;

    private static bool IsPending(GameContext game, object target)
    {
        foreach (var item in game.Stack.OnStack())
        {
            if (item.Controller != game.Self) continue;
            switch (StackEntry.Unwrap(item))
            {
                case Spell spell when spell.ChosenTargets.Any(chosen => ReferenceEquals(StackEntry.Unwrap(chosen), target))
                    && Recolors(game.SpellDefinitions?.Invoke(spell.Card, game.Self)?.Effect):
                case ActivatedAbility { Definition: ActivatedAbilityDef frame } ability when Recolors(frame.Effect)
                    && (frame.Targets.Count == 0 ? ReferenceEquals(ability.Source, target)
                        : ability.HeldTargetsForChange.Slots.Any(slot => slot.Any(held => held.Current is { } current && ReferenceEquals(StackEntry.Unwrap(current), target)))):
                    return true;
            }
        }
        return false;

        static bool Recolors(EffectDef? effect) => ChangesColors(effect) || ColorOf(effect) is not null;
    }

    /// <summary>The fewest targets that together are worth the most, and what they are worth (CR 601.2c). A group of opposing
    /// creatures can open an attack that no single one of them opens.</summary>
    internal static (IReadOnlyList<object> Targets, int Value) BestTargets(GameContext game, EffectDef.ChangeColors change,
        IReadOnlyList<object> candidates, int most)
    {
        var single = candidates.Select(candidate => (Candidate: candidate, Value: Of(game, change, candidate)))
            .OrderByDescending(pick => pick.Value).ToArray();
        if (most <= 1) return single is [var first, ..] ? ([first.Candidate], first.Value) : ([], 0);

        List<object> chosen = [.. single.TakeWhile(pick => pick.Value > 0).Select(pick => pick.Candidate)];
        if (chosen.Count == 0)
            chosen = [.. candidates.Where(candidate => candidate is Permanent { Controller: { } controller } permanent
                && permanent.IsEffectivelyCreature() && !IsPending(game, permanent) && ContextOpponents.AreOpposed(game.Self, controller))];
        if (chosen.Count == 0) return ([], 0);
        var value = Best(game, change, chosen).Value;
        for (var index = chosen.Count - 1; index >= 0 && chosen.Count > 1; index--)
        {
            List<object> fewer = [.. chosen[..index], .. chosen[(index + 1)..]];
            var without = Best(game, change, fewer).Value;
            if (without < value) continue;
            (chosen, value) = (fewer, without);
        }
        return value <= 0 ? ([], 0) : ([.. chosen.Take(most)], value);
    }

    /// <summary>The color in one sentence with a change of power, toughness or keywords of the same object.</summary>
    internal static EffectDef.ChangeColors? ColorOf(EffectDef? effect) =>
        effect is EffectDef.Sequence sequence ? PumpAndGrantEffectFamily.ColorStep(sequence) : null;

    /// <summary>That change without the color, in the order in which it is printed alone; null for any other effect.</summary>
    internal static EffectDef? BesideColor(EffectDef? effect)
    {
        if (ColorOf(effect) is not { } color) return null;
        var rest = ((EffectDef.Sequence)effect!).Steps.Where(step => !ReferenceEquals(step, color))
            .OrderBy(step => step is EffectDef.ModifyPt ? 0 : 1).ToArray();
        return rest is [var alone] ? alone : new EffectDef.Sequence(new Seq<EffectDef>(rest));
    }

    /// <summary>The most the color is worth on one of the bot's own permanents: the change beside it is for its own side.</summary>
    internal static int BesideItsChange(EffectDef effect, IEnumerable<Permanent> reached, GameContext game)
    {
        var color = ColorOf(effect)!;
        return reached.Where(permanent => permanent.Controller == game.Self)
            .Select(permanent => Of(game, color, permanent)).DefaultIfEmpty(0).Max();
    }

    // CR 608.2b: an opponent's harm that loses its target is a gain, the bot's own spell or ability that does is a loss.
    private static int Response(GameContext game, object target, ImmutableHashSet<ManaColor> after)
    {
        var value = 0;
        foreach (var item in game.Stack.TargetableOnStack())
        {
            var opposed = ContextOpponents.AreOpposed(game.Self, item.Controller);
            if (!opposed && item.Controller != game.Self) continue;
            if (StackEntry.Unwrap(item) is Spell spell)
            {
                for (var index = 0; index < spell.ChosenTargets.Count; index++)
                {
                    var victim = StackEntry.Unwrap(spell.ChosenTargets[index]);
                    if (!(ReferenceEquals(spell, target) || ReferenceEquals(victim, target))
                        || spell.RequestForTarget(index) is not { } request
                        || Stake(victim, opposed, TargetEffect.OfSpell(spell.Card, request, request.RequirementIndex,
                            spell.AnnouncedTargets?.Count ?? 1).Polarity) is not { } worth || !spell.IsTargetLegal(index, game)) continue;
                    using var projection = new ColorProjection(target, after);
                    if (!spell.IsTargetLegal(index, game)) value += worth;
                }
            }
            else if (item is StackEntry { Object: ActivatedAbility ability })
            {
                var chooser = new TargetChooser(ability.Controller, ability.Source, X: (ability as StackActivation)?.ChosenX ?? 0)
                    { Self = ability, SourceObject = ability.SourceObject };
                value += AbilityResponse(ability.HeldTargetsForChange, ability.TargetRequests, chooser,
                    (ability.Definition as ActivatedAbilityDef)?.Effect, opposed);
            }
            else if (item is StackEntry { Object: TriggeredAbility trigger })
            {
                value += AbilityResponse(trigger.HeldTargetsForChange, trigger.EffectiveTargetRequests,
                    TargetChooser.ForTrigger(trigger), trigger.DefinedEffect, opposed);
            }
        }
        return value;

        int AbilityResponse(HeldTargets held, IReadOnlyList<TargetRequest?> requests, TargetChooser chooser, EffectDef? effect,
            bool opposed)
        {
            var saved = 0;
            for (var slot = 0; slot < requests.Count && slot < held.Slots.Count; slot++)
            {
                if (requests[slot] is not { } request
                    || TargetEffect.OfSlot(request.Effect ?? effect, request.InstructionSlot ?? slot)?.Polarity is not { } polarity)
                    continue;
                foreach (var choice in held.Slots[slot])
                {
                    if (choice.Current is not { } current) continue;
                    var victim = StackEntry.Unwrap(current);
                    if (!(ReferenceEquals(chooser.Source, target) || ReferenceEquals(victim, target))
                        || Stake(victim, opposed, polarity) is not { } worth
                        || !TargetEvaluator.StillLegal(request.Spec, current, game, chooser)) continue;
                    using var projection = new ColorProjection(target, after);
                    if (!TargetEvaluator.StillLegal(request.Spec, current, game, chooser)) saved += worth;
                }
            }
            return saved;
        }

        int? Stake(object victim, bool opposed, TargetPolarity polarity)
        {
            if (opposed && polarity != TargetPolarity.Harmful) return null;
            int? worth = victim switch
            {
                Permanent permanent => SacrificeTradePolicy.Value(permanent),
                Spell spell => SacrificeTradePolicy.CardValue(spell.Card),
                Player => 2,
                _ => null,
            };
            if (!opposed) return -worth;
            var own = victim switch
            {
                Permanent permanent => !ContextOpponents.AreOpposed(game.Self, permanent.Controller),
                Spell spell => !ContextOpponents.AreOpposed(game.Self, spell.Controller),
                _ => victim == game.Self,
            };
            return own ? worth : null;
        }
    }

    // These queries run synchronously. Restore the real colors before the next game action.
    private readonly struct ColorProjection : IDisposable
    {
        private readonly IDisposable? _permanent;
        private readonly Spell? _spell;
        private readonly SpellColorState? _previous;

        internal ColorProjection(object target, ImmutableHashSet<ManaColor> colors)
        {
            if (target is Permanent permanent)
                _permanent = permanent.ReadAsColors(colors);
            else if (target is Spell spell)
            {
                _spell = spell;
                _previous = spell.ColorState;
                spell.SetColorState(new(_previous?.Changes ?? [], colors, spell.CopyObservation));
            }
        }

        public void Dispose()
        {
            _permanent?.Dispose();
            _spell?.SetColorState(_previous);
        }
    }

    // CR 509.1a: an attack gets through only when nobody is left who can block it, and one block more or less counts once.
    private static int CombatValue(GameContext game, List<(Permanent Creature, ImmutableHashSet<ManaColor> After)> changes)
    {
        var combat = game.Combat;
        if (combat is { BlockersDeclared: true } || game.CurrentPhase is not
            (StepStateType.PreCombatMain or StepStateType.BeginningOfCombat or StepStateType.DeclareAttackers)) return 0;
        var effects = changes[0].Creature.ActiveEffects;
        var declared = combat?.AttackingCreatures();
        var attackers = declared is { Count: > 0 } ? declared
            : game.ActivePlayer.Zones.Battlefield.CardsView.Creatures()
                .Where(p => BlockLegality.CanAttack(p, out _, effects)).ToArray();
        var fights = new List<(Permanent Attacker, Permanent[] Blockers)>();
        foreach (var attacker in attackers)
        foreach (var player in game.AllPlayers)
        {
            if (!ContextOpponents.AreOpposed(game.ActivePlayer, player) || attacker.Controller != game.Self && player != game.Self
                || combat?.DefendingPlayerOf(attacker) is { } defending && defending != player) continue;
            var blockers = player.Zones.Battlefield.CardsView.Creatures().ToArray();
            fights.Add((attacker, blockers));
        }
        if (!fights.Exists(fight => Changes(fight.Attacker) || fight.Blockers.Any(Changes))) return 0;

        var before = Blocks();
        bool[][] after;
        var projections = new List<ColorProjection>(changes.Count);
        try
        {
            foreach (var (creature, colors) in changes) projections.Add(new ColorProjection(creature, colors));
            after = Blocks();
        }
        finally
        {
            foreach (var projection in projections) projection.Dispose();
        }

        // An attack that isn't declared yet goes to whichever opponent can't block it.
        var through = new Dictionary<Permanent, (bool Before, bool After)>();
        var blocks = new Dictionary<Permanent, (bool Before, bool After, int Power)>();
        for (var i = 0; i < fights.Count; i++)
        {
            var (attacker, blockers) = fights[i];
            var own = attacker.Controller == game.Self;
            var power = Math.Max(1, attacker.GetEffectivePower());
            if (own || Changes(attacker))
            {
                var open = through.GetValueOrDefault(attacker);
                through[attacker] = (open.Before || !before[i].Contains(true), open.After || !after[i].Contains(true));
            }
            if (own) continue;
            for (var j = 0; j < blockers.Length; j++)
            {
                if (!Changes(blockers[j])) continue;
                var seen = blocks.GetValueOrDefault(blockers[j]);
                blocks[blockers[j]] = (seen.Before || before[i][j], seen.After || after[i][j],
                    before[i][j] == after[i][j] ? seen.Power : Math.Max(seen.Power, power));
            }
        }
        return through.Sum(attack => attack.Value.Before == attack.Value.After ? 0
                : Math.Max(1, attack.Key.GetEffectivePower()) * (attack.Value.After == (attack.Key.Controller == game.Self) ? 1 : -1))
            + blocks.Values.Sum(block => block.Before == block.After ? 0 : block.After ? block.Power : -block.Power);

        bool Changes(Permanent creature) => changes.Exists(change => change.Creature == creature);

        bool[][] Blocks() => [.. fights.Select(fight =>
            fight.Blockers.Select(blocker => BlockLegality.CanBlock(blocker, fight.Attacker, effects)).ToArray())];
    }
}
