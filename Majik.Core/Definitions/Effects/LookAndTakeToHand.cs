using Majik.Core.CardText;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Take one eligible card from a fixed library prefix, optionally declining (CR 401.4, 608.2c, 701.20).
    /// This is not a draw (CR 121.1). A short library gives as many cards as it has (CR 609.3).</summary>
    public sealed record LookAndTakeToHand(int Count, CostSpellFilter What) : EffectDef
    {
        /// <summary>Show the whole prefix to all players and put the rest in the graveyard.</summary>
        public bool Reveals { get; init; }

        /// <summary>The controller chooses the bottom order.</summary>
        public bool AnyOrder { get; init; }

        public bool Then { get; init; }

        public bool ThatCard { get; init; }

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override bool HasInstructionValue => true;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Players.Agents.BotPolicies.TopSelection.Gain(game, this);

        internal LibrarySelection Selection() => new(Count, What, Reveals,
            Reveals ? LookRemainder.ToGraveyard : AnyOrder ? LookRemainder.ChosenBottom : LookRemainder.RandomBottom,
            OrderAfterTake: true);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (CardKindPhrase.SourceIn(What, writer) is not { } what) return null;
            var source = $"new EffectDef.LookAndTakeToHand({DefinitionLiterals.Number(Count)}, {what})";
            string[] spelling =
            [
                .. Reveals ? new[] { "Reveals = true" } : [],
                .. AnyOrder ? new[] { "AnyOrder = true" } : [],
                .. Then ? new[] { "Then = true" } : [],
                .. ThatCard ? new[] { "ThatCard = true" } : [],
            ];
            return spelling.Length == 0 ? source : source + $" {{ {string.Join(", ", spelling)} }}";
        }

        internal override async ValueTask Resolve(EffectContext context) =>
            _ = await Selection().Resolve(context).ConfigureAwait(false);
    }
}
