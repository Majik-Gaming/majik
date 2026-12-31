using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;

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

        public LookRemainder SingleRest { get; init; }
        public bool MayMoveSingleRest { get; init; }
        public bool ThatCardOnMiss { get; init; }
        public bool SnowWithoutNoun { get; init; }
        public EffectDef? OnMiss { get; init; }

        internal override IEnumerable<EffectDef> InnerEffects => Present(OnMiss);
        internal override TriggerOffer EventAmountNeeds => OnMiss?.EventAmountNeeds ?? TriggerOffer.None;
        public override bool TakesLife() => OnMiss?.TakesLife() == true;
        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(0, OnMiss?.LifeChange(probe, player) ?? 0);

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            OnMiss?.CardsTakenFromLibrary(probe, player) ?? 0;

        internal override BotIntent Intent => BotIntent.CardAdvantage | (OnMiss?.Intent ?? BotIntent.None);

        internal override bool HasInstructionValue => true;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Players.Agents.BotPolicies.TopSelection.Gain(game, this);

        private bool IsSingleLook => Count == 1 && !Reveals && !AnyOrder;

        internal LibrarySelection Selection() => new(Count, What, Reveals,
            IsSingleLook ? LookRemainder.Stay
                : Reveals ? LookRemainder.ToGraveyard : AnyOrder ? LookRemainder.ChosenBottom : LookRemainder.RandomBottom,
            OrderAfterTake: !IsSingleLook)
        {
            SingleCard = IsSingleLook,
            SingleRest = SingleRest,
            MayMoveSingleRest = MayMoveSingleRest,
        };

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (CardKindPhrase.SourceIn(What, writer) is not { } what) return null;
            var source = $"new EffectDef.LookAndTakeToHand({DefinitionLiterals.Number(Count)}, {what})";
            var fallback = OnMiss?.SourceIn(writer);
            if (OnMiss is not null && fallback is null) return null;
            string[] spelling =
            [
                .. Reveals ? new[] { "Reveals = true" } : [],
                .. AnyOrder ? new[] { "AnyOrder = true" } : [],
                .. Then ? new[] { "Then = true" } : [],
                .. ThatCard ? new[] { "ThatCard = true" } : [],
                .. SingleRest != LookRemainder.Stay ? new[] { $"SingleRest = EffectDef.LookRemainder.{SingleRest}" } : [],
                .. MayMoveSingleRest ? new[] { "MayMoveSingleRest = true" } : [],
                .. ThatCardOnMiss ? new[] { "ThatCardOnMiss = true" } : [],
                .. SnowWithoutNoun ? new[] { "SnowWithoutNoun = true" } : [],
                .. fallback is not null ? new[] { $"OnMiss = {fallback}" } : [],
            ];
            return spelling.Length == 0 ? source : source + $" {{ {string.Join(", ", spelling)} }}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var result = await Selection().Resolve(context).ConfigureAwait(false);
            if (OnMiss is { } otherwise && context.Controller.IsInGame && !result.PutInHand())
                await otherwise.Resolve(context).ConfigureAwait(false);
        }
    }
}
