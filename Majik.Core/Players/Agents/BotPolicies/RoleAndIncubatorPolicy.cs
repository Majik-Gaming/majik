using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Values the permanent gained after paying for a Role or an Incubator (CR 303.7a, 701.27).</summary>
internal static class RoleAndIncubatorPolicy
{
    internal static bool Judges(EffectDef effect, object source) =>
        effect is EffectDef.TransformSelf && source is Permanent { IsToken: true } token
        && CurrentCharacteristics.HasSubtype(token, CardSubtype.Incubator);

    internal static int Value(ActivatedAbility ability, Permanent token, GameContext game) =>
        token.IsPresentOnBattlefield && token.UpBackFace is null
        && !SourceActionActivation.IsPending(ability, token, game)
        && !(game.ActivePlayer == game.Self && game.CurrentPhase is StepStateType.Upkeep or StepStateType.Draw)
        && token.Counters.Count(CounterType.PlusOnePlusOne) > token.Counters.Count(CounterType.MinusOneMinusOne)
            ? 1 + token.Counters.Count(CounterType.PlusOnePlusOne) : 0;

    /// <summary>The counters an Incubator that is no creature yet keeps for the creature it becomes (CR 701.27).</summary>
    internal static int WaitingCounters(Permanent token) =>
        token is { IsToken: true, UpBackFace: null } && CurrentCharacteristics.HasSubtype(token, CardSubtype.Incubator)
            ? token.Counters.Count(CounterType.PlusOnePlusOne) : 0;

    /// <summary>Whether a spell or ability of the bot's own on the stack will create a Role attached to
    /// <paramref name="host"/>.</summary>
    internal static bool AwaitsARole(GameContext game, Permanent host)
    {
        foreach (var entry in game.Stack.ObjectsTopFirst)
        {
            if (!ReferenceEquals(entry.Controller, game.Self)) continue;
            var effect = ChosenSourceShieldWorth.EffectOf(entry, game);
            if (effect is EffectDef.CreateRole alone && Names(entry, alone)) return true;
            if (effect is EffectDef.Sequence steps)
                foreach (var step in steps.Steps)
                    if (step is EffectDef.CreateRole role && Names(entry, role)) return true;
        }
        return false;

        bool Names(IStackObject entry, EffectDef.CreateRole role)
        {
            if (role.Host is not Affected.Target target) return false;
            var slots = entry switch
            {
                Spells.Spell spell => spell.AnnouncedTargets,
                TriggeredAbility triggered => triggered.ChosenTargets,
                ActivatedAbility activated => activated.ChosenTargets,
                _ => null,
            };
            return slots is not null && target.Slot < slots.Count && slots[target.Slot].Contains(host);
        }
    }

    internal static int RoleGain(EffectDef.CreateRole role, GameContext game, object target) =>
        (role.InstructionTargetValue(game, target) ?? 0) switch
        {
            >= 100 => 3,
            <= -100 => -3,
            var worth => Math.Clamp(worth, -2, 2),
        };
}
