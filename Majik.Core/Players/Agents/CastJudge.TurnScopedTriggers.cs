using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    internal static TriggerDef.SpellCast? OwnCastWatcher(EffectDef? effect) =>
        effect is EffectDef.RepeatThisTurn { Trigger.When: TriggerDef.SpellCast { Who: TriggerPlayer.You, Nth: null } watch }
            ? watch : null;

    internal static bool PreparesOwnCast(ICard card)
    {
        if (card is not Card { Definition: { } definition }) return false;
        for (var face = 0; face < definition.Faces.Count; face++)
            if (OwnCastWatcher(definition.Faces[face].Spell?.Effect) is not null) return true;
        return false;
    }

    /// <summary>Whether an offered setup is worth playing before the cast the bot has already chosen (CR 603.7a).</summary>
    public static bool SetsUpTurnWatcher(GameContext game, PriorityAction candidate, PriorityAction.CastSpell followUp) =>
        SetsUpEntrantGrowth(game, candidate, followUp)
        || candidate is PriorityAction.CastSpell setup && !ReferenceEquals(setup.Card, followUp.Card) && PreparesOwnCast(setup.Card)
        && AsAnnounced(game, setup, view => view.SpellDefinitions?.Invoke(setup.Card, view.Self)?.Effect is { } effect
            && OwnCastWatcher(effect) is not null
            && TurnWatcherHasAim(view, setup.Card, effect, setup.AlternativeCost, withoutPayingManaCost: false, followUp.Card));

    private static bool TurnWatcherHasAim(GameContext game, ICard card, EffectDef? effect,
        IAlternativeCost? alternative, bool withoutPayingManaCost, ICard? followUp = null)
    {
        if (!withoutPayingManaCost && WaitsForTurnWatcher(game, card)) return false;
        if (effect is EffectDef.RepeatThisTurn { Trigger: var frame } && DestroysIncomingDealers(frame))
            return (withoutPayingManaCost || !DestroysIncomingDealersAlready(game)) && IncomingCombatIsWorthWatching(game);
        if (OwnCastWatcher(effect) is not { } watch || effect is not EffectDef.RepeatThisTurn setup) return true;
        if (game.CurrentPhase == StepStateType.Cleanup) return false;
        var self = game.Self;
        var available = self.Zones.Library.Count;
        var take = setup.Trigger.Effect.CardsTakenFromLibrary(new LibraryTakeProbe(self, card, 0, game, [self]), self);
        if (take > available) return false;

        // CR 603.7a–b. Only a cast made after the setup resolves can be the follow-up.
        var reserved = withoutPayingManaCost ? ManaCost.Zero
            : CostReduction.GetEffectiveCost(card, self, game.AllPlayers, alternative?.AlternativeManaCost,
                activePlayer: game.ActivePlayer);
        var dry = new OfferDryRun(game, self.Game?.Services.Effects);
        var payment = Payments.PaymentContext.For(self).Search;
        foreach (var way in CastOptions.Candidates(self, game))
        {
            if (ReferenceEquals(way.Card, card) || way.Kind == CastOptions.SuspendKind
                || followUp is not null && !ReferenceEquals(way.Card, followUp)
                || dry.Inspect(way) is not { Total: { } total } cast
                || OnlyPreparesACast(cast.Definition.Effect)
                || !reserved.IsZero && !CanFundBoth(payment, self, reserved, total.Match))
                continue;
            if (As(game, way.Card, way.Alternative, way.BackFace == true, way.Additional,
                view => (watch.Spell is null || Triggers.CastMatches(way.Card, watch.Spell))
                    && WorthMaking(view, way.Card, way.Alternative, free: false)))
                return true;
        }
        return false;
    }

    private static bool DestroysIncomingDealers(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectHitsAPlayer { To: TriggerPlayer.You },
        Effect: EffectDef.Instructions
        {
            Steps: [EffectDef.Destroy { Who: Affected.TriggeringPermanent }, EffectDef.CreateCreatureTokens],
        },
    };

    // One watcher answers every hit until the turn ends (CR 603.7b), so a second would only add tokens.
    private static bool DestroysIncomingDealersAlready(GameContext game)
    {
        foreach (var waiting in game.Stack.ObjectsTopFirst)
            if (ReferenceEquals(waiting.Controller, game.Self)
                && waiting is Spell { Program: { } program }
                && program.Origin.Face?.Spell?.Effect is EffectDef.RepeatThisTurn { Trigger: var frame }
                && DestroysIncomingDealers(frame)) return true;
        return game.Self.Game?.Services.Triggers.WaitingOrDelayed.Any(trigger => ReferenceEquals(trigger.Controller, game.Self)
            && trigger is DelayedTriggeredAbility { Program: TriggerProgram.TurnScopedProgram { Frame: var watching } }
            && DestroysIncomingDealers(watching)) == true;
    }

    // CR 510.4, 603.7b. A first-strike firing can kill a double striker before it deals normal damage.
    // The bot has declared its blocks by now, so it knows which damage comes through (CR 509.1h, 510.1c).
    // Cast any earlier, the spell is wasted when the bot then blocks every attacker.
    private static bool IncomingCombatIsWorthWatching(GameContext game)
    {
        if (game.CurrentPhase is not StepStateType.DeclareBlockers || game.Combat is not { } combat) return false;
        var harm = new OpponentThreat.Harm();
        var hitExpected = false;
        var battlefield = game.AllPlayers.SelectMany(seat => seat.Zones.Battlefield.CardsView)
            .OfType<Permanent>().ToDictionary(card => card.Ref);
        ILookup<ObjectRef, Block>? blockers = null;
        foreach (var attack in combat.AttackRecords)
        {
            if (!attack.Target.IsPlayer || attack.Target.DefendingPlayer != game.Self.Id
                || !battlefield.TryGetValue(attack.Attacker, out var attacker)) continue;
            var through = attacker.CombatDamagePower();
            if (combat.WasBlocked(attack.Attacker))
            {
                if (!CombatAbilities.HasTrample(attacker)) continue;
                blockers ??= combat.BlockRecords.ToLookup(block => block.Attacker);
                foreach (var block in blockers[attack.Attacker])
                    if (battlefield.TryGetValue(block.Blocker, out var blocker))
                        through -= CombatDamageAssignment.Lethal(attacker, blocker);
            }
            if (through <= 0) continue;
            var strikes = CombatAbilities.HasDoubleStrike(attacker) && CombatAbilities.HasIndestructible(attacker) ? 2 : 1;
            var dealt = through * strikes;
            if (OpponentThreat.CommanderKills(game.Self, attacker, dealt)) return false;
            var hit = OpponentThreat.HarmOf(attacker, through);
            harm += strikes == 2 ? hit + hit : hit;
            hitExpected = true;
        }
        return hitExpected && !harm.Kills(game.Self);
    }

    private static bool WaitsForTurnWatcher(GameContext game, ICard card)
    {
        foreach (var waiting in game.Stack.ObjectsTopFirst)
        {
            if (!ReferenceEquals(waiting.Controller, game.Self)) break;
            if (waiting is Spell spell && OwnCastWatcher(spell.Program?.Origin.Face?.Spell?.Effect) is { } watch
                && (watch.Spell is null || Triggers.CastMatches(card, watch.Spell))) return true;
        }
        return false;
    }
}
