using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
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

    internal static int RoleGain(EffectDef.CreateRole role, GameContext game, object target) =>
        (role.InstructionTargetValue(game, target) ?? 0) switch
        {
            >= 100 => 3,
            <= -100 => -3,
            var worth => Math.Clamp(worth, -2, 2),
        };
}
