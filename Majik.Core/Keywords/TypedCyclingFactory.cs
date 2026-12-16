using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Definitions;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// Primitive shared builder for the typed-cycling family (CR 702.29e —
/// "typecycling" — Plainscycling / Islandcycling / Swampcycling /
/// Mountaincycling / Forestcycling / Wizardcycling / Slivercycling /
/// Landcycling, etc.).
///
/// <para>
/// CR 702.29e — typecycling searches for a card with the printed quality,
/// reveals it, puts it in hand, then shuffles.
/// Differs from generic <see cref="CyclingFactory"/> in two ways: the
/// resolve body tutors a typed card instead of drawing one, and the
/// keyword surfaces under the typed name (Forestcycling, Slivercycling,
/// etc.) rather than the bare "Cycling" marker — though the engine still
/// treats the activated ability as Cycling for CR 702.29f "Whenever a
/// player cycles" subscribers.
/// </para>
///
/// <para>
/// Cost stack mirrors generic Cycling — caller-supplied cycle cost
/// (typically <see cref="ManaCostCost"/>, but <see cref="PayLifeCost"/>
/// alt-cost is honored) layered with <see cref="DiscardSelfCost"/> for
/// the CR 702.29a hand-zone gate. The predicate
/// (<see cref="Func{ICard,Boolean}"/>) parameterizes the tutor target:
/// <c>c =&gt; c.HasSubtype(CardSubtype.Forest)</c> for Forestcycling,
/// <c>c =&gt; c.HasSubtype(CardSubtype.Sliver)</c> for Slivercycling,
/// <c>c =&gt; c.HasType(CardType.Land)</c> for Landcycling, etc.
/// </para>
///
/// <para>
/// Resolve body posture mirrors every other library-tutor primitive
/// (Stoneforge Mystic / Expedition Map / Sylvan Scrying): filter the
/// controller's library down to predicate matches, consult
/// <see cref="IPlayerAgent.ChooseLibraryPickAsync"/> (deterministic
/// first-match fallback when no agent is registered — CR 701.23b's
/// decline-to-find branch is honored only when the agent explicitly
/// returns null), zone-move the pick Library → Hand, then shuffle via
/// <see cref="LibraryShuffle.ShuffleLibrary"/> (CR 701.24a — the
/// shuffle happens regardless of whether anything was found, because
/// the search occurred).
/// </para>
///
/// <para>
/// Typecycling is cycling (CR 702.29e), so its discard is a cycling
/// discard exactly as in <see cref="CyclingFactory"/>: paying it publishes
/// <see cref="CardCycledEvent"/> as the ability is activated (CR 702.29c).
/// </para>
///
/// <para>
/// This primitive co-exists with the generic
/// <see cref="CyclingFactory"/>. Cards with both generic Cycling and a
/// typed-cycling rider (Krosan Tusker: "Cycling {2}" + on-cycle basic
/// land tutor trigger) should attach generic Cycling via
/// <see cref="CyclingFactory.Build"/> and wire the typed rider as a
/// <see cref="TriggeredAbility"/> over
/// <see cref="EventTriggerCondition{CardCycledEvent}"/>. Cards with
/// ONLY typed cycling (Generous Ent: pure Forestcycling {G}) route
/// through this builder.
/// </para>
/// </summary>
public static class TypedCyclingFactory
{
    /// <summary>
    /// Attach a typed-cycling activated ability + the
    /// <see cref="KeywordAbility"/> typed-name marker (e.g.
    /// "Forestcycling") AND the generic "Cycling" marker — CR 702.29f
    /// stipulates typecycling is a Cycling variant, so both keywords
    /// surface for oracle audits and keyword scans.
    ///
    /// <para>
    /// The activated ability resolves to: search the controller's
    /// library for the first card matching <paramref name="predicate"/>,
    /// reveal it, move it to hand, then shuffle (CR 701.24a).
    /// Paying the discard publishes <see cref="CardCycledEvent"/>
    /// (CR 702.29c).
    /// </para>
    ///
    /// <para>
    /// CR 701.23b — the player can find nothing when searching for a card with a stated quality.
    /// The search still shuffles. Without a decision channel, choose the first match if one exists.
    /// </para>
    /// </summary>
    /// <param name="source">The card the typed-cycling ability lives on.
    /// Must have its <see cref="ICard.Owner"/> already wired — the
    /// resolve body tutors against the owner's library.</param>
    /// <param name="cycleCost">The "[Cost]" half of "[Cost], Discard
    /// this card: Search your library for a [type] card …". Typically a
    /// <see cref="ManaCostCost"/> ({G}, {2}, etc.). Must NOT include the
    /// discard-self half — that's appended automatically.</param>
    /// <param name="predicate">Filter for tutor candidates. The first
    /// card in the controller's library (or the agent's pick) that
    /// satisfies this predicate is tutored to hand. Examples:
    /// <c>c =&gt; c.HasSubtype(CardSubtype.Forest)</c> for Forestcycling,
    /// <c>c =&gt; c.HasType(CardType.Land)</c> for Landcycling.</param>
    /// <param name="typedKeyword">Human-readable typed-cycling keyword
    /// (e.g. "Forestcycling", "Slivercycling", "Landcycling") attached
    /// as a <see cref="KeywordAbility"/> marker alongside the generic
    /// "Cycling" marker.</param>
    /// <param name="kindLabel">Human-readable description of the tutor
    /// target for agent prompt UIs ("Forest card", "Sliver card",
    /// "land card"). Default is <paramref name="typedKeyword"/> minus
    /// the trailing "cycling" — i.e. "Forestcycling" → "Forest card".</param>
    /// <param name="eventBus">Optional bus for <see cref="CardCycledEvent"/>
    /// when the cost is paid without one; null means the owner's game bus.</param>
    /// <returns>The attached <see cref="ActivatedAbility"/>, for callers
    /// that need to wire test assertions or stamp additional metadata.
    /// The ability has already been added to <paramref name="source"/>.</returns>
    public static ActivatedAbility Build(
        ICard source,
        ICost cycleCost,
        Func<ICard, bool> predicate,
        string typedKeyword,
        string? kindLabel = null,
        IEventBus? eventBus = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(cycleCost);
        ArgumentNullException.ThrowIfNull(predicate);
        if (string.IsNullOrWhiteSpace(typedKeyword))
        {
            throw new ArgumentException(
                "TypedCyclingFactory.Build: typedKeyword must be non-empty (e.g. 'Forestcycling').",
                nameof(typedKeyword));
        }
        if (source.Owner is null)
        {
            throw new ArgumentException(
                "TypedCyclingFactory.Build: card.Owner must be set before attaching the typed-cycling ability — the resolve body tutors against the owner's library.",
                nameof(source));
        }

        // CR 702.29f — effects that look for cycling also see typecycling.
        source.AddAbility(new KeywordAbility(typedKeyword, source, source.Owner));
        source.AddAbility(new KeywordAbility("Cycling", source, source.Owner));
        return AddAbility(source, cycleCost, predicate, typedKeyword, kindLabel, label: null, eventBus);
    }

    /// <summary>
    /// The typecycling ability alone, with no keyword marker: what
    /// <c>KeywordBinder</c> gives every card that prints "[Type]cycling
    /// [cost]" (<see cref="ZoneKeywords"/>), and what <see cref="Build"/>
    /// adds after its markers. <paramref name="label"/> is the keyword as
    /// printed ("Swampcycling {2}").
    /// </summary>
    public static ActivatedAbility AddAbility(
        ICard source,
        ICost cycleCost,
        Func<ICard, bool> predicate,
        string typedKeyword,
        string? kindLabel = null,
        string? label = null,
        IEventBus? eventBus = null)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var ability = CreateAbility(source, cycleCost, typedKeyword, label, eventBus,
            predicate: predicate, kindLabel: kindLabel);
        source.AddAbility(ability);
        return ability;
    }

    internal static ActivatedAbility CreateAbility(
        ICard source, ICost cycleCost, string typedKeyword, string? label, IEventBus? eventBus = null,
        CyclingDef? definition = null, Func<ICard, bool>? predicate = null, string? kindLabel = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(cycleCost);
        var owner = source.Owner
            ?? throw new ArgumentException("A typecycling ability searches its owner's library: set the owner first.", nameof(source));
        var quality = definition?.Quality ?? default;
        var kind = quality.Count > 0 ? CyclingQuality.KindOf(quality)
            : string.IsNullOrWhiteSpace(kindLabel) ? InferKindLabel(typedKeyword) : kindLabel;

        // CR 702.29e–f — this is the same hand permission and tagged discard as plain cycling.
        return new ActivatedAbility(
            source: source,
            controller: owner,
            costs: [cycleCost, new DiscardSelfCost(source, cycling: true, cyclingBus: eventBus)],
            effects: [new SearchEffect(source, owner, kind, quality, predicate)],
            rebindSafe: definition is not null)
        {
            Label = label,
            KeywordName = typedKeyword,
            ActivatedFrom = ZoneType.Hand,
            Definition = definition,
        };
    }

    internal sealed class SearchEffect(ICard source, Player owner, string kind, Seq<CyclingQuality> quality,
        Func<ICard, bool>? predicate) : IEffect
    {
        internal ICard Source => source;
        internal Seq<CyclingQuality> Quality => quality;
        private readonly Func<ICard, bool> _matches = predicate ?? (card => CyclingQuality.Matches(quality, card));
        public string Description => $"{source.Name}: search for a {kind}";

        public async ValueTask ExecuteAsync(ResolutionContext ctx)
        {
            var name = ctx.SourceCard?.Name ?? source.Name;
            await TutorTypedCardAsync(ctx, ctx.YouOf(owner), _matches, kind, name, revealReason: name).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// PLAN 01 (Slice D) — async typed-tutor body. Reads the resolving
    /// player's agent + live game off <paramref name="ctx"/> and genuinely
    /// <c>await</c>s <see cref="IPlayerAgent.ChooseLibraryPickAsync"/> so
    /// every typed-cycling / typed-tutor caller routing through this
    /// primitive prompts for real instead of auto-picking the first match.
    /// Falls back to <see cref="AgentRegistry"/> (then the deterministic
    /// first candidate) only when no agent is available.
    /// </summary>
    /// <param name="revealReason">CR 701.18 / CR 702.29 — typed-cycling and
    /// the typed ETB tutors that share this body print "reveal it". When
    /// non-null AND a card is found, publish a
    /// <see cref="Majik.Core.Events.CardRevealedEvent"/> (via
    /// <see cref="LibrarySearch.PublishRevealIfRequested"/>) for the found
    /// card so the reveal is observable. Defaults to null so any caller that
    /// does NOT reveal stays unchanged.</param>
    public static async ValueTask<ICard?> TutorTypedCardAsync(
        ResolutionContext ctx,
        Player owner,
        Func<ICard, bool> predicate,
        string kindLabel,
        string shuffleReason,
        string? revealReason = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(predicate);

        var cards = owner.Zones.Library.CardsView;
        var library = new List<ICard>(cards.Count);
        var candidates = new List<ICard>();
        foreach (var card in cards)
        {
            library.Add(card);
            if (predicate(card)) candidates.Add(card);
        }

        // CR 701.23b — the player may look through the whole library even if no card qualifies,
        // and may choose to find nothing even if some qualify.
        var decisions = ctx.DecisionsOf(owner);
        var pick = decisions is not null
            ? await decisions.SearchLibraryAsync(owner, ctx.Game, library, candidates, kindLabel, ctx.Ct).ConfigureAwait(false)
            : candidates.FirstOrDefault();

        if (pick is not null)
        {
            LibrarySearch.PublishRevealIfRequested(owner, pick, revealReason);
            if ((ResolvingGame.Zones(ctx, null) ?? ZoneServiceRegistry.Get(owner)) is { } zones)
                await zones.MoveCardToAsync(pick, ZoneType.Hand, ctx, owner).ConfigureAwait(false);
            else
                ZoneService.MoveNonbattlefieldCards([pick], ZoneType.Hand);
        }

        // CR 701.24a — shuffle after the search resolves.
        LibraryShuffle.ShuffleLibrary(owner, shuffleReason);
        return pick;
    }

    /// <summary>
    /// Heuristic: derive a tutor-prompt kind label from the typed
    /// keyword. "Forestcycling" → "Forest card"; "Wizardcycling" →
    /// "Wizard card"; "Landcycling" → "Land card". Callers with a
    /// non-standard mapping pass <c>kindLabel</c> explicitly.
    /// </summary>
    private static string InferKindLabel(string typedKeyword)
    {
        const string suffix = "cycling";
        if (typedKeyword.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            && typedKeyword.Length > suffix.Length)
        {
            return $"{typedKeyword.Substring(0, typedKeyword.Length - suffix.Length)} card";
        }
        return $"{typedKeyword} card";
    }
}
