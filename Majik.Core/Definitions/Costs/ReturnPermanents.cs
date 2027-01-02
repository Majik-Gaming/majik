using Majik.Core.Cards;
using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>"Return a land you control to its owner's hand", "Return three lands you control to their owner's hand":
    /// return permanents you control that the noun names, the payer choosing which (CR 118.3, 602.2b, 400.3).
    /// <see cref="Noun"/> is the printed phrase before "you control" ("a land", "three lands").</summary>
    public sealed record ReturnPermanents : CostDef
    {
        public ReturnPermanents(int count, string noun, bool youControl = true)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(noun);
            ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(count, TapPermanents.CountWords.Length);
            if (Named(count, noun) is null
                || !youControl && (count != 1 || noun != "an enchantment"))
                throw new ArgumentException($"'{noun}' does not name {count} permanent(s).", nameof(noun));
            Count = count;
            Noun = noun;
            YouControl = youControl;
        }

        public int Count { get; }

        public string Noun { get; }

        public bool YouControl { get; }

        internal bool ExcludesSource => Noun.StartsWith("another ", StringComparison.Ordinal);

        internal bool Untapped => Noun.StartsWith("an untapped ", StringComparison.Ordinal);

        internal bool OrdinaryPrice => YouControl && !ExcludesSource && !Untapped && !Noun.Contains('-');

        /// <summary>What follows "Return" on the card.</summary>
        internal string Object => $"{Noun}{(YouControl ? " you control" : "")} to {(Count == 1 ? "its" : "their")} owner's hand";

        /// <summary>The permanents <paramref name="noun"/> names when it says <paramref name="count"/> of them ("a land",
        /// "an Elf", "two snow lands"), else null.</summary>
        internal static PermanentNoun? Named(int count, string noun)
        {
            var space = noun.IndexOf(' ', StringComparison.Ordinal);
            if (space < 0) return null;
            var (amount, rest) = (noun[..space], noun[(space + 1)..]);
            var counted = count == 1 ? amount is "a" or "an" or "another" : amount == TapPermanents.CountWords[count - 1];
            if (amount == "an" && rest.StartsWith("untapped ", StringComparison.Ordinal))
                rest = rest["untapped ".Length..];
            return counted && PermanentNoun.Parse(rest) is { } read && read.AgreesWith(count) ? read : null;
        }

        // A land can contribute its mana to a paid reanimation before it is returned (CR 601.2g–h, 602.2b).
        internal override bool BotKeeps(Players.Agents.BotCostQuestion question) => question.TapsOrUntaps
            || !PaysForReanimation(question)
            && !Players.Agents.ObjectCostActivationPolicy.OnlySpentLands(question.Ability, Count, question.Self);

        private bool PaysForReanimation(Players.Agents.BotCostQuestion question) => Count == 1 && Noun == "a land"
            && question.Effect is EffectDef.ReturnFromGraveyard { Who: Affected.Target, To: ReturnTo.Battlefield }
            && question.Ability.Costs.OfType<ManaCostCost>().Any(cost => cost.Cost.CheapestTotal > 0);

        internal override string? RequiredCastWords() => Count == 1 && OrdinaryPrice ? $"return {Object}" : null;

        internal override int KickerPaymentPoints(Players.Player payer, int times) =>
            Count == 1 && AsAdditionalCost() is IChooseCardsCost cost
                ? cost.EligibleCards(payer).OfType<Cards.Permanent>()
                    .Take(times).Sum(Players.Agents.SacrificeTradePolicy.Value)
                : base.KickerPaymentPoints(payer, times);

        internal override IAdditionalCost AsAdditionalCost() => !OrdinaryPrice ? base.AsAdditionalCost() : (Count, Noun) switch
        {
            (1, "a permanent") => new ReturnAPermanentAdditionalCost(),
            (1, _) => new ReturnPermanentYouControlAdditionalCost(Noun, Named(Count, Noun)!.Matches),
            _ => base.AsAdditionalCost(),
        };

        internal override bool ShouldPayToKeep(Permanent entrant, Players.Player payer) =>
            Players.Agents.ReturnPricePolicy.SurvivesEntry(entrant, payer, this);

        internal override (bool Supported, ValueObjects.ManaCost? Mana) ResolutionPrice() => (true, null);

        internal override ICost Bind(CostContext context)
        {
            var kind = Named(Count, Noun)!;
            if (!context.Resolving)
            {
                if (!OrdinaryPrice) throw new NotSupportedException("This return is only supported on resolution (CR 118.12).");
                return new ReturnPermanentYouControlCost(Noun, kind.Matches, Count);
            }
            ObjectRef? excluded = ExcludesSource && !context.SourceHasLeft && context.Card is Permanent source
                ? source.Ref : null;
            return new ReturnPermanentYouControlCost(Noun,
                permanent => (!Untapped || !permanent.IsTapped) && permanent.Ref != excluded && kind.Matches(permanent),
                Count, YouControl, resolving: true);
        }
    }
}
