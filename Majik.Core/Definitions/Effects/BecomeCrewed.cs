using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"This permanent becomes an artifact creature until end of turn", the result of a crew ability
    /// (CR 702.122a): a layer-4 type change and nothing else, so its power and toughness are the printed ones (CR 301.7a)
    /// and an effect that set them keeps applying (CR 613.4b). The permanent must still be the object the ability was
    /// activated from (CR 400.7).</summary>
    public sealed record BecomeCrewed : EffectDef
    {
        internal override Func<GameContext, object, bool>? WouldChangeSource => Keywords.CrewAndSaddle.WouldGainAnAttackOrBlock;

        /// <summary>What the ability's effect reads as on the stack, after the line it prints as.</summary>
        internal static string TextOf(string label) => $"{label}: becomes an artifact creature until end of turn";

        internal override ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (resolution.Source is not { } source || !resolution.SourceIsStillThatPermanent(source)) return ValueTask.CompletedTask;
            if (ResolvingGame.Effects(resolution, source.ActiveEffects) is not { } effects) return ValueTask.CompletedTask;
            effects.Register(TypeEffects.AddType(source, CardType.Artifact, untilEndOfTurn: true));
            effects.Register(TypeEffects.AddType(source, CardType.Creature, untilEndOfTurn: true));
            return ValueTask.CompletedTask;
        }
    }
}
