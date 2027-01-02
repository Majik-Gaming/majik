using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;

namespace Majik.Core.Zones;

/// <summary>
/// "… search their library for a … land card, put it onto the battlefield
/// [tapped], then shuffle" (CR 701.23, 701.24), and its use after a removal:
/// "Destroy (or exile) target X. Its controller / that player may search …".
/// Every card with that rider resolves through here (#4705):
/// <list type="bullet">
/// <item>the searcher is the target's controller as the effect starts to remove
/// it, whatever the target's card type (CR 608.2h);</item>
/// <item>the search follows the removal even when the permanent was not
/// destroyed (indestructible, regeneration): the text does not say "destroyed
/// this way" (CR 608.2c);</item>
/// <item>the caller checks that the target is still legal; with its only target
/// illegal the spell or ability does nothing (CR 608.2b).</item>
/// </list>
/// </summary>
/// <param name="Finds">Which cards the search can find.</param>
/// <param name="Description">What is searched for, without the article.</param>
public sealed partial record LandSearchRider(Func<ICard, bool> Finds, string Description)
{
    /// <summary>The land enters tapped.</summary>
    public bool EntersTapped { get; init; }

    /// <summary>"May search": the searcher chooses whether to. Without a
    /// search there is no shuffle.</summary>
    public bool Optional { get; init; } = true;

    /// <summary>Something more done to the found land once it is on the battlefield.</summary>
    public Action<Permanent>? OnEntered { get; init; }

    /// <summary>"Reveal it, put it into your hand" (CR 701.20a), in place of the battlefield.</summary>
    public bool IntoHand { get; init; }

    /// <summary>Which zones this one search can look in.</summary>
    public SearchZones Zones { get; init; } = SearchZones.Library;

    /// <summary>Whether to reveal the result. Searches to hand, the top and split destinations reveal by default.</summary>
    public bool? Reveal { get; init; }

    /// <summary>Whether the printed shuffle requires that the library was searched.</summary>
    public bool ConditionalShuffle { get; init; }

    /// <summary>Whether the printed count is a maximum even in a public zone.</summary>
    public bool UpTo { get; init; }

    /// <summary>A stated quality allows failure to find in the library (CR 701.23b, 701.23d).</summary>
    internal bool HasQuality { get; init; } = true;

    internal EffectDef.SearchForLands? Definition { get; init; }

    internal Players.Agents.SearchPickPolicy? LegacyChoice { get; init; }

    private FoundLandsGo PickDestination => IntoHand ? FoundLandsGo.IntoYourHand
        : EntersTapped && Destination == FoundLandsGo.OntoTheBattlefield
            ? FoundLandsGo.OntoTheBattlefieldTapped : Destination;

    internal string? ShuffleReason { get; init; }

    internal FoundLandsGo Destination { get; init; }

    /// <summary>How many cards are looked for across the chosen zones (CR 701.23a,b).</summary>
    public int Count { get; init; } = 1;

    /// <summary>Each card after the first shares a land type with the first (CR 205.3i).</summary>
    public bool ShareALandType { get; init; }

    /// <summary>"A basic land card" (CR 205.4c).</summary>
    public static LandSearchRider BasicLandCard { get; } = new(BasicLand.Is, "basic land card");

    /// <summary>"A land card with a basic land type" (CR 305.6): nonbasic
    /// Plains, Islands, Swamps, Mountains and Forests too.</summary>
    public static LandSearchRider LandCardWithABasicLandType { get; } = new(
        c => CurrentCharacteristics.HasType(c, CardType.Land)
            && BasicLandManaColors.Types.Any(s => CurrentCharacteristics.HasSubtype(c, s)),
        "land card with a basic land type");

    /// <summary>"Destroy target X. Its controller may search …" (CR 701.8).</summary>
    public ValueTask DestroyThenSearchAsync(ResolutionContext ctx, Permanent target, string sourceName) =>
        RemoveThenSearchAsync(ctx, target, sourceName,
            () => Fx.MoveToGraveyardAsync(target, ZoneMoveReason.Destroy, ctx));

    /// <summary>"Exile target X. Its controller may search …" (CR 701.13).</summary>
    public ValueTask ExileThenSearchAsync(ResolutionContext ctx, Permanent target, string sourceName) =>
        RemoveThenSearchAsync(ctx, target, sourceName, () => Fx.MoveToExileAsync(target, ctx));

    private async ValueTask RemoveThenSearchAsync(
        ResolutionContext ctx, Permanent target, string sourceName, Func<ValueTask> remove)
    {
        // Read before the move: off the battlefield it has no controller (CR 109.4).
        var controller = target.Controller ?? target.Owner;
        await remove().ConfigureAwait(false);
        if (controller != null) await SearchAsync(ctx, controller, sourceName).ConfigureAwait(false);
    }

    /// <summary><paramref name="searcher"/> searches their chosen zones, answered
    /// by their own seat (CR 701.23a). Returns the cards found.</summary>
    public async ValueTask<IReadOnlyList<ICard>> SearchAsync(ResolutionContext ctx, Player searcher, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(searcher);

        if (await ChooseAsync(ctx, searcher, sourceName).ConfigureAwait(false) is not { } chosen) return [];
        var (found, searchesLibrary, searchCtx) = chosen;
        RevealFound(searcher, found, sourceName);
        if (Destination == FoundLandsGo.TopAfterShuffle)
            return await PutOnTopAsync(searchCtx, searcher, found, sourceName, searchesLibrary).ConfigureAwait(false);
        var moved = found.Count == 0 ? [] : await MoveFoundAsync(found, searcher, searchCtx).ConfigureAwait(false);
        if (searcher.HasLost) return [];
        foreach (var card in moved)
            if (card is Permanent entered && entered.IsPresentOnBattlefield) OnEntered?.Invoke(entered);

        // CR 701.23b / 701.24a — shuffle whether or not a card was found.
        if (searchesLibrary || !ConditionalShuffle) Shuffle(searcher, sourceName);
        return moved;
    }

    private void Shuffle(Player searcher, string sourceName) =>
        LibraryShuffle.ShuffleLibrary(searcher, ShuffleReason ?? $"search:{sourceName}");

    // "Reveal it / them, put … into your hand": what was found is revealed once the search is over, before it moves
    // (CR 701.20a, 608.2c).
    private void RevealFound(Player searcher, IReadOnlyList<ICard> found, string sourceName)
    {
        if (!(Reveal ?? (IntoHand || Destination is FoundLandsGo.TopAfterShuffle or FoundLandsGo.TappedBattlefieldThenHand)))
            return;
        foreach (var card in found) LibrarySearch.PublishRevealIfRequested(searcher, card, sourceName, card.Zone);
    }
}
