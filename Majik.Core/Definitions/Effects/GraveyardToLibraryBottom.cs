using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 401.4, 608.2b. The target player's graveyard moves as one batch to the bottom of their library in a private random order.</summary>
    public sealed record GraveyardToLibraryBottom(int TargetSlot) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Removal;
        internal override bool HasInstructionValue => true;

        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            candidate is Player player ? ShuffleTargetPolicy.RefillGain(game.Self, player, ShuffleSources.Graveyard) : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.GraveyardToLibraryBottom({DefinitionLiterals.Number(TargetSlot)})";

        internal override ValueTask Resolve(EffectContext context) =>
            context.Target(TargetSlot) is Player { IsInGame: true } player
                ? LibraryShuffle.PutGraveyardOnBottomInRandomOrderAsync(player, context.Resolution)
                : ValueTask.CompletedTask;
    }
}
