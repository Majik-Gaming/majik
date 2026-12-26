using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>"Tap an untapped creature you control", "Tap two untapped artifacts you control": tap untapped permanents
    /// you control that the noun names (CR 602.2b, 701.26a). It is not {T}: a creature that has not been under your control
    /// since your turn began can be tapped for it (CR 302.6, 107.5). <see cref="Noun"/> is the printed noun ("artifacts and/or
    /// creatures"); <see cref="ExcludeSource"/> is "another" or "other".</summary>
    public sealed record TapPermanents : CostDef
    {
        /// <summary>The counts a card prints as words, from one.</summary>
        internal static readonly string[] CountWords =
            ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

        public TapPermanents(int count, string noun, bool excludeSource = false)
            : this(FixedCount(count), noun, excludeSource, chosenX: false)
        {
        }

        public static TapPermanents ChosenX(string noun, bool excludeSource = false) => new(0, noun, excludeSource, chosenX: true);

        private static int FixedCount(int count)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(count, CountWords.Length);
            return count;
        }

        private TapPermanents(int count, string noun, bool excludeSource, bool chosenX)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(noun);
            if (PermanentNoun.Parse(noun) is not { } read || !read.AgreesWith(count))
                throw new ArgumentException($"'{noun}' does not name {count} permanent(s).", nameof(noun));
            Count = count;
            ChoosesX = chosenX;
            Noun = noun;
            ExcludeSource = excludeSource;
        }

        public int Count { get; }

        internal bool ChoosesX { get; }

        public string Noun { get; }

        public bool ExcludeSource { get; }

        /// <summary>The source gets counters equal to the tapped creature's power (station, CR 702.184a).</summary>
        internal bool PowerCounts { get; init; }

        /// <summary>What follows "Tap" on the card: "an untapped creature you control", "two other untapped Halflings you control".</summary>
        internal string Object
        {
            get
            {
                var amount = Count == 1
                    ? ExcludeSource ? "another" : "an"
                    : (ChoosesX ? "X" : CountWords[Count - 1]) + (ExcludeSource ? " other" : "");
                return $"{amount} untapped {Noun} you control";
            }
        }

        // A tapped creature neither attacks nor blocks, and a tapped mana source makes no mana.
        internal override bool BotKeeps(Players.Agents.BotCostQuestion question) => (question.BuysAValue || question.TapsOrUntaps || question.CountersCanWait)
            && !Players.Agents.ObjectCostActivationPolicy.BeforeOwnTurn(question.Self, question.Game)
            && !Players.Agents.ObjectCostActivationPolicy.SpareTaps(question.Ability, Count, question.Self);

        internal override (bool Supported, ManaCost? Mana) ResolutionPrice() => (!PowerCounts, null);

        internal override ICost Bind(CostContext context) =>
            BindTap(context, ChoosesX ? TapRequirement.AnyNumber : TapRequirement.Exactly(Count));

        internal TapUntappedPermanentsCost BindTap(CostContext context, TapRequirement requirement) =>
            new(requirement, PermanentNoun.Parse(Noun)!,
                (ExcludeSource || context.TapsSource) && !context.SourceHasLeft ? context.Card as Permanent : null, "tap " + Object)
            {
                Resolving = context.Resolving,
                PowerCountsFor = PowerCounts ? context.Card as Permanent : null,
            };

        internal override IAdditionalCost AsAdditionalCost() => ExcludeSource || ChoosesX
            ? base.AsAdditionalCost()
            : new TapUntappedPermanentsAdditionalCost(Count, Object[..^" you control".Length], PermanentNoun.Parse(Noun)!.Matches);
    }
}
