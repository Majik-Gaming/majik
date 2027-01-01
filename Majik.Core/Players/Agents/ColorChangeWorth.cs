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
            if (target is Permanent candidate) value += CombatValue(game, candidate, after);
        }
        return value;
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
            .Select(permanent => Best(game, color, [permanent]).Value).DefaultIfEmpty(0).Max();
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

    private static int CombatValue(GameContext game, Permanent candidate, ImmutableHashSet<ManaColor> after)
    {
        if (!candidate.IsEffectivelyCreature()) return 0;
        var effects = candidate.ActiveEffects;
        var combat = game.Combat;
        if (combat is { BlockersDeclared: true } || game.CurrentPhase is not
            (StepStateType.PreCombatMain or StepStateType.BeginningOfCombat or StepStateType.DeclareAttackers)) return 0;
        var declared = combat?.AttackingCreatures();
        var attackers = declared is { Count: > 0 } ? declared
            : game.ActivePlayer.Zones.Battlefield.CardsView.Creatures()
                .Where(p => BlockLegality.CanAttack(p, out _, effects)).ToArray();
        // CR 509.1a: an attack gets through only when nobody is left who can block it, and one block more or less counts once.
        var (through, block, blocksNow, blocksThen) = (0, 0, false, false);
        foreach (var attacker in attackers)
        {
            var own = attacker.Controller == game.Self;
            var best = 0;
            foreach (var player in game.AllPlayers)
            {
                if (!ContextOpponents.AreOpposed(game.ActivePlayer, player) || !own && player != game.Self
                    || combat?.DefendingPlayerOf(attacker) is { } defending && defending != player) continue;
                var (before, then) = (0, 0);
                foreach (var blocker in player.Zones.Battlefield.CardsView.Creatures())
                {
                    var now = BlockLegality.CanBlock(blocker, attacker, effects);
                    var changed = now;
                    if (candidate == blocker || candidate == attacker)
                    {
                        using var projection = new ColorProjection(candidate, after);
                        changed = BlockLegality.CanBlock(blocker, attacker, effects);
                    }
                    if (now) before++;
                    if (changed) then++;
                    if (candidate != blocker || own) continue;
                    blocksNow |= now;
                    blocksThen |= changed;
                    if (now != changed) block = Math.Max(block, Math.Max(1, attacker.GetEffectivePower()));
                }
                if (before > 0 == then > 0 || !own && candidate != attacker) continue;
                var gain = (then == 0 == own ? 1 : -1) * Math.Max(1, attacker.GetEffectivePower());
                if (best == 0 || gain > best) best = gain;
            }
            through += best;
        }
        return through + (blocksNow == blocksThen ? 0 : blocksThen ? block : -block);
    }
}
