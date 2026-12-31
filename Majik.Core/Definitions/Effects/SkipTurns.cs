using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Replace the controller's next scheduled turns before any of their steps begin (CR 500.11, 614.10a).</summary>
    public sealed record SkipTurns : EffectDef
    {
        public SkipTurns(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
            Count = count;
        }

        public int Count { get; }

        internal override string SourceIn(DefinitionSourceWriter writer) => $"new EffectDef.SkipTurns({DefinitionLiterals.Number(Count)})";

        internal override ValueTask Resolve(EffectContext context)
        {
            var player = ResolvingGame.PlayerFor(context.Resolution, context.Controller);
            player.Game?.Services.ExtraTurns.SkipNextTurn(player, Count);
            return ValueTask.CompletedTask;
        }

        internal override bool HasInstructionValue => true;
        internal override int InstructionValue(GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            SkipTurnWorth.Of(game, Count);
        internal override void ProjectSequenceWorth(ref SequenceWorth sequence) => sequence.Add(this);
    }
}
