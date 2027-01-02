using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>Where the lands a search found go, as printed.</summary>
public enum FoundLandsGo
{
    OntoTheBattlefield,
    OntoTheBattlefieldTapped,

    /// <summary>Put the found cards into the hand, revealing them only when instructed (CR 701.20a).</summary>
    IntoYourHand,

    /// <summary>Set the found card aside and finish the shuffle with it on top (CR 701.24b).</summary>
    TopAfterShuffle,

    /// <summary>Put the first found land onto the battlefield tapped and the second into hand (CR 608.2c).</summary>
    TappedBattlefieldThenHand,

    /// <summary>Put the found card into your graveyard (CR 701.23a).</summary>
    IntoYourGraveyard,

    /// <summary>Exile the found cards before shuffling (CR 701.13a, 701.24a).</summary>
    IntoExile,
}

/// <summary>Who makes a search (CR 101.4, 608.2d).</summary>
public enum LibrarySearchers
{
    /// <summary>"Search your library": the controller.</summary>
    You,

    /// <summary>"Each player may search their library": every player, in turn order (CR 101.4).</summary>
    EachPlayer,

    /// <summary>"Each opponent may search their library".</summary>
    EachOpponent,
}

public abstract partial record EffectDef
{
    /// <summary>
    /// One qualified search and move (CR 701.23, 701.24). The controller chooses which of their zones to search and
    /// applies the same quality and count across them. <see cref="LandSearchRider.SearchAsync"/> also resolves land
    /// searches that look only in the library.
    /// </summary>
    /// <param name="Finds">Which cards the search can find (CR 205.4c, 305.6).</param>
    /// <param name="To">Where they go.</param>
    public sealed record SearchForLands(ObjectFilter Finds, FoundLandsGo To) : EffectDef
    {
        /// <summary>The printed search permits any number of matching cards.</summary>
        public const int Unbounded = int.MaxValue;

        /// <summary>How many cards are looked for, or <see cref="Unbounded"/>.</summary>
        public int Count { get; init; } = 1;

        /// <summary>The announced X used as the number of cards to find (CR 107.3a).</summary>
        public QuantityDef? Amount { get; init; }

        /// <summary>"May search": the searcher chooses whether to; without a search there is no shuffle
        /// (CR 608.2d, 701.23a). Written by a sentence that names the searcher (<see cref="ThenForTargetController"/>);
        /// an ability's own "you may" stays the ability's.</summary>
        public bool May { get; init; }

        /// <summary>"With mana value 2 or less", "with mana value X or less" (CR 202.3, 107.3a): beside
        /// <see cref="Finds"/>, a filter that holds no X, and judged as the search is made (CR 608.2h).</summary>
        public ManaValueBound? ManaValue { get; init; }

        /// <summary>Who searches. With more than the controller, each may (<see cref="May"/>): they choose and pick in turn
        /// order, what all of them found moves at once, and whoever searched shuffles (CR 101.4, 701.23, 701.24).</summary>
        public LibrarySearchers Searchers { get; init; }

        /// <summary>"A basic land card or a Desert card", not "… or Gate card": the second noun has its own article.</summary>
        public bool SecondArticle { get; init; }

        /// <summary>"Up to two": the searcher may take fewer even from a public zone (CR 701.23a, 701.23b).</summary>
        public bool UpTo { get; init; }

        /// <summary>"That share a land type": each card after the first shares a land type with the first.</summary>
        public bool ShareALandType { get; init; }

        /// <summary>"Then if …, untap that land": judged after the shuffle, in printed order (CR 608.2c), for the found
        /// land with the searcher as "you".</summary>
        public ConditionDef? UntapFoundIf { get; init; }

        /// <summary>The line says "that card" for what it calls "it" elsewhere.</summary>
        public bool SaysCard { get; init; }

        /// <summary>The final instruction uses "the card".</summary>
        public bool TheCardOnTop { get; init; }

        /// <summary>The line explicitly puts the selected cards on top in a chosen order.</summary>
        public bool TopInAnyOrder { get; init; }

        /// <summary>Zones available to the searcher (CR 701.23a).</summary>
        public SearchZones Zones { get; init; } = SearchZones.Library;

        /// <summary>Whether to reveal before moving. Existing hand searches reveal by default.</summary>
        public bool? Reveal { get; init; }

        /// <summary>Whether the printed shuffle depends on searching the library (CR 701.24).</summary>
        public bool ConditionalShuffle { get; init; }

        /// <summary>Printed order for a search that can look in both zones.</summary>
        public bool GraveyardFirst { get; init; }

        /// <summary>The move to hand follows the reveal with “then” instead of “and”.</summary>
        public bool ThenPutInHand { get; init; }

        /// <summary>A search of the library for something other than a land. The bots judge a land search by its
        /// <see cref="Cards.BotIntent.Ramp"/> and by the mana they lack.</summary>
        private bool Tutors => Zones == SearchZones.Library && !LandQuality.Is(Finds);

        internal override Cards.BotIntent Intent => Zones != SearchZones.Library || Tutors
            ? Cards.BotIntent.Tutor : Cards.BotIntent.Ramp;

        internal override bool HasInstructionValue => Tutors || Players.Agents.SearchWorth.JudgesDestination(this);

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Players.Agents.SearchWorth.Gain(game.Self, this, game, leavingHand: source);

        internal override int? ResolutionTradeValue(EffectContext context) =>
            Players.Agents.SearchWorth.Gain(context.Controller, this, context.Resolution.Game);

        // CR 701.23b–d. Only a search for an exact count without a stated quality must find the cards it can.
        internal bool LetsYouStop => UpTo || Finds != ObjectFilter.Any || ManaValue is not null;

        internal override bool ReadsAnnouncedX => Amount == QuantityDef.AnnouncedX || ManaValue?.Value == QuantityDef.AnnouncedX;

        internal override TriggerOffer EventAmountNeeds =>
            (Amount?.EventAmountOffer ?? TriggerOffer.None) | (ManaValue?.Value.EventAmountOffer ?? TriggerOffer.None);

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            targets.Count == 0 ? LandSearchEffectFamily.Print(this) : null;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (LandSearchSource.Effect(this, writer) is not { } source) return null;
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.Targeting"]);
            if (Zones != SearchZones.Library) writer.Namespaces.Add("Majik.Core.Zones");
            if (ManaValue is { } bound)
            {
                if (bound.SourceIn(writer) is not { } value) return null;
                writer.Namespaces.Add("Majik.Core.Definitions");
                source = LandSearchSource.WithMember(source, $"ManaValue = {value}");
            }
            return source;
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var searcher = context.Controller;
            var scope = context.Scope;
            var filter = Finds;
            var description = LandQuality.Words(filter)
                ?? (Zones == SearchZones.Library && LandSearchEffectFamily.Sought(this) is { } quality
                    ? quality : QualifiedSearchWords.Quality(filter))
                ?? (To == FoundLandsGo.TopAfterShuffle ? "any card" : "card");
            if (ManaValue is { } limit)
            {
                // CR 608.2h: the bound is read once, as the search is made; X is the one announced (CR 107.3a).
                var bound = limit.Value.Evaluate(context);
                var within = limit.AtLeast
                    ? !ObjectFilter.CardManaValueAtMost(bound - 1) : ObjectFilter.CardManaValueAtMost(bound);
                filter &= limit.Exactly ? within & !ObjectFilter.CardManaValueAtMost(bound - 1) : within;
                var comparison = limit.Exactly ? "" : limit.AtLeast ? " or greater" : " or less";
                description = $"{description} with mana value {DefinitionLiterals.Number(bound)}{comparison}";
            }
            var rider = new LandSearchRider(
                card => card is Card found && LiveDefinition.Matches(filter, scope, found), description)
            {
                EntersTapped = To == FoundLandsGo.OntoTheBattlefieldTapped,
                IntoHand = To == FoundLandsGo.IntoYourHand,
                Destination = To,
                Count = Amount?.Evaluate(context) ?? Count,
                ShareALandType = ShareALandType,
                Optional = May,
                Zones = Zones,
                Reveal = Reveal,
                ConditionalShuffle = ConditionalShuffle,
                UpTo = UpTo,
                HasQuality = filter != ObjectFilter.Any,
                Definition = this,
                ShuffleReason = To switch
                {
                    FoundLandsGo.TopAfterShuffle => context.SourceName.ToLowerInvariant().Replace(' ', '-'),
                    FoundLandsGo.TappedBattlefieldThenHand => $"search-two-basics/{context.SourceName}",
                    _ => null,
                },
            };
            if (Searchers != LibrarySearchers.You)
            {
                await rider.SearchEachAsync(context.Resolution, searcher, Searchers == LibrarySearchers.EachOpponent,
                    context.SourceName).ConfigureAwait(false);
                return;
            }
            var found = await rider.SearchAsync(context.Resolution, searcher, context.SourceName).ConfigureAwait(false);
            if (UntapFoundIf is not { } condition) return;
            using (Fx.ChangeTogether(searcher))
                foreach (var card in found)
                    if (card is Permanent { IsPresentOnBattlefield: true, IsTapped: true } land && condition.Holds(land, searcher))
                        Fx.Untap(land);
        }
    }
}

/// <summary>
/// The quality a land search names, as a filter and as its printed words: "land card", "basic land card", one to five
/// basic land types ("Island or Swamp card"), or those of basic cards ("basic Forest, Plains, or Island card").
/// </summary>
internal static class LandQuality
{
    private static readonly ObjectFilter Land = ObjectFilter.Is(CardType.Land);
    private static readonly ObjectFilter Basic = ObjectFilter.Is(CardSupertype.Basic);
    private static readonly ObjectFilter BasicLand = Land & Basic;

    /// <summary>CR 305.6. A land can have a basic land type without the basic supertype.</summary>
    internal static readonly ObjectFilter WithBasicLandType = Land & Of(false,
        [CardSubtype.Plains, CardSubtype.Island, CardSubtype.Swamp, CardSubtype.Mountain, CardSubtype.Forest]);

    /// <summary>The filter of the words: "basic" with no type is a basic land card (CR 205.4a, 205.4c), types are read
    /// whatever the card's supertypes (CR 305.6).</summary>
    internal static ObjectFilter Of(bool basic, IReadOnlyList<CardSubtype> types)
    {
        if (types.Count == 0) return basic ? BasicLand : Land;
        var any = ObjectFilter.Is(types[0]);
        for (var i = 1; i < types.Count; i++) any |= ObjectFilter.Is(types[i]);
        return basic ? Basic & any : any;
    }

    /// <summary>A land card or one basic land type, without the legacy alternatives joined by "or".</summary>
    internal static bool IsSingleLand(ObjectFilter filter) =>
        filter == Land || filter == BasicLand || SingleSubtype(WithoutBasic(filter)) is not null;

    /// <summary>Whether <see cref="Words"/> names the filter: a land card, or basic land types.</summary>
    internal static bool Is(ObjectFilter filter) =>
        filter == Land || filter == BasicLand || filter == WithBasicLandType || OnlyLandTypes(WithoutBasic(filter));

    /// <summary>The named land types of a search, empty for any land, or null for a nonland search.</summary>
    internal static IReadOnlyList<CardSubtype>? NamedTypes(ObjectFilter filter)
    {
        if (filter == Land || filter == BasicLand) return [];
        var typed = WithoutBasic(filter);
        if (SingleSubtype(typed) is { } one) return [one];
        if (typed is not ObjectFilter.Or) return null;
        var types = new List<CardSubtype>();
        return Collect(typed, types) ? types : null;
    }

    private static bool OnlyLandTypes(ObjectFilter filter) => filter is ObjectFilter.Or(var left, var right)
        ? OnlyLandTypes(left) && OnlyLandTypes(right) : SingleSubtype(filter) is not null;

    private static ObjectFilter WithoutBasic(ObjectFilter filter) =>
        filter is ObjectFilter.And(var left, var right) && left == Basic ? right : filter;

    private static CardSubtype? SingleSubtype(ObjectFilter filter) =>
        filter is ObjectFilter.HasCardSubtype one && BasicLandManaColors.IsBasicLandSubtype(one.Subtype) ? one.Subtype : null;

    /// <summary>The words of a filter <see cref="Of"/> makes, or null for another filter.</summary>
    internal static string? Words(ObjectFilter filter)
    {
        if (filter == Land) return "land card";
        if (filter == BasicLand) return "basic land card";
        if (filter == WithBasicLandType) return "land card with a basic land type";
        var land = WithoutBasic(filter);
        var prefix = ReferenceEquals(land, filter) ? "" : "basic ";
        if (SingleSubtype(land) is { } one) return $"{prefix}{one} card";
        if (land is not ObjectFilter.Or) return null;
        var types = new List<CardSubtype>();
        if (!Collect(land, types)
            || types.Distinct().Count() != types.Count || Of(prefix.Length > 0, types) != filter) return null;
        var named = types.Count == 2 ? $"{types[0]} or {types[1]}"
            : $"{string.Join(", ", types.Take(types.Count - 1))}, or {types[^1]}";
        return $"{prefix}{named} card";
    }

    private static bool Collect(ObjectFilter filter, List<CardSubtype> into)
    {
        if (filter is ObjectFilter.Or(var left, var right)) return Collect(left, into) && Collect(right, into);
        if (SingleSubtype(filter) is not { } one) return false;
        into.Add(one);
        return true;
    }
}
