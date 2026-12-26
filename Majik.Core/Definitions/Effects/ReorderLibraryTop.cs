using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Look at a fixed number of cards from your own library and order them on top (CR 401.4, 701.20e),
    /// optionally shuffling that library afterwards (CR 701.24). Each later paragraph is a separate instruction.</summary>
    public sealed record ReorderLibraryTop(int Count, bool MayShuffle = false) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.LibraryReorder;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ReorderLibraryTop({DefinitionLiterals.Number(Count)}, MayShuffle: {(MayShuffle ? "true" : "false")})";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            if (player.HasLost) return;

            var resolution = context.Resolution;
            var decisions = resolution.Decisions;
            var ordered = await decisions.ReorderTopAsync(player, player, resolution.Game, Count,
                "Put the cards back on top of your library in any order", resolution.Ct, resolution).ConfigureAwait(false);
            if (!MayShuffle || player.HasLost || !decisions.IsSeated(player)) return;

            // Only offer the top card we just looked at to the seat making the choice (CR 701.20e).
            var question = new ChoiceRequest(ChoiceKind.YesNo, "Shuffle your library?", Min: 0, Max: 1,
                Candidates: ordered.Count == 0 ? [] : [ordered[0]], Intent: BotIntent.LibraryReorder, Optional: true);
            var choice = new DeclarativeChoice(player, resolution.ForObject(new DecisionContext(DecisionReason.May, question.Description)
            {
                View = resolution.Game,
                Intent = question.Intent,
            }), question)
            {
                RebuildAfterDeparture = original => player.HasLost ? null : original,
            };
            var answer = await decisions.Ask(choice, resolution.Ct).ConfigureAwait(false);
            resolution.Ct.ThrowIfCancellationRequested();
            if (!player.HasLost && decisions.IsSeated(player) && answer is { Count: > 0 })
                LibraryShuffle.ShuffleLibrary(player, "look-reorder");
        }
    }
}
