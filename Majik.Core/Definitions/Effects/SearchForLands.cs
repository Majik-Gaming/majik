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

    /// <summary>"Reveal it, put it into your hand" (CR 701.20a): every printed wording reveals the card first.</summary>
    IntoYourHand,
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
        /// <summary>How many cards are looked for.</summary>
        public int Count { get; init; } = 1;

        /// <summary>"Up to two": the searcher may take fewer even from a public zone (CR 701.23a, 701.23b).</summary>
        public bool UpTo { get; init; }

        /// <summary>"That share a land type": each card after the first shares a land type with the first.</summary>
        public bool ShareALandType { get; init; }

        /// <summary>"Then if …, untap that land": judged after the shuffle, in printed order (CR 608.2c), for the found
        /// land with the searcher as "you".</summary>
        public ConditionDef? UntapFoundIf { get; init; }

        /// <summary>The line says "that card" for what it calls "it" elsewhere.</summary>
        public bool SaysCard { get; init; }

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

        internal override Cards.BotIntent Intent => Zones != SearchZones.Library || LandQuality.Words(Finds) is null
            ? Cards.BotIntent.Tutor : Cards.BotIntent.Ramp;

        internal override bool HasInstructionValue => Zones == SearchZones.Library;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Players.Agents.SearchWorth.Gain(game.Self, this);

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            targets.Count == 0 ? LandSearchEffectFamily.Print(this) : null;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (LandSearchSource.Effect(this, writer) is not { } source) return null;
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.Targeting"]);
            if (Zones != SearchZones.Library) writer.Namespaces.Add("Majik.Core.Zones");
            return source;
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var searcher = context.Controller;
            var scope = context.Scope;
            var filter = Finds;
            var rider = new LandSearchRider(
                card => card is Card found && LiveDefinition.Matches(filter, scope, found),
                QualifiedSearchWords.Quality(Finds) ?? LandQuality.Words(Finds)
                    ?? (LibrarySearchQuality.Words(Finds) is { } quality ? $"{quality} card" : "card"))
            {
                EntersTapped = To == FoundLandsGo.OntoTheBattlefieldTapped,
                IntoHand = To == FoundLandsGo.IntoYourHand,
                Count = Count,
                ShareALandType = ShareALandType,
                Optional = false,
                Zones = Zones,
                Reveal = Reveal,
                ConditionalShuffle = ConditionalShuffle,
                UpTo = UpTo,
                HasQuality = Finds != ObjectFilter.Any,
                JudgesDestination = true,
            };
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

    /// <summary>The filter of the words: "basic" with no type is a basic land card (CR 205.4a, 205.4c), types are read
    /// whatever the card's supertypes (CR 305.6).</summary>
    internal static ObjectFilter Of(bool basic, IReadOnlyList<CardSubtype> types)
    {
        if (types.Count == 0) return basic ? Land & Basic : Land;
        var any = ObjectFilter.Is(types[0]);
        for (var i = 1; i < types.Count; i++) any |= ObjectFilter.Is(types[i]);
        return basic ? Basic & any : any;
    }

    /// <summary>The words of a filter <see cref="Of"/> makes, or null for another filter.</summary>
    internal static string? Words(ObjectFilter filter)
    {
        if (filter == Land) return "land card";
        if (filter == (Land & Basic)) return "basic land card";
        var basic = filter is ObjectFilter.And(var left, _) && left == Basic;
        var types = new List<CardSubtype>();
        if (!Collect(basic ? ((ObjectFilter.And)filter).B : filter, types)
            || types.Distinct().Count() != types.Count || Of(basic, types) != filter) return null;
        var named = types.Count switch
        {
            1 => $"{types[0]}",
            2 => $"{types[0]} or {types[1]}",
            _ => $"{string.Join(", ", types.Take(types.Count - 1))}, or {types[^1]}",
        };
        return $"{(basic ? "basic " : "")}{named} card";
    }

    private static bool Collect(ObjectFilter filter, List<CardSubtype> into)
    {
        if (filter is ObjectFilter.Or(var left, var right)) return Collect(left, into) && Collect(right, into);
        if (filter is not ObjectFilter.HasCardSubtype one || !BasicLandManaColors.IsBasicLandSubtype(one.Subtype)) return false;
        into.Add(one.Subtype);
        return true;
    }
}
