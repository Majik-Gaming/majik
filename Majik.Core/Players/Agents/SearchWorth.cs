using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

internal enum SearchPickPolicy { Default, Qualified, Battlefield, Destination }

/// <summary>The facts of one legal pick, visible to the player who is now searching (CR 701.23a–d).</summary>
internal sealed record LibrarySearchPick(FoundLandsGo Destination, IReadOnlyList<ICard> Found, int Remaining,
    bool MayStop, SearchPickPolicy Policy)
{
    internal static readonly LibrarySearchPick OtherLibrary =
        new(FoundLandsGo.IntoExile, [], 1, true, SearchPickPolicy.Qualified);
}

/// <summary>What a search is worth before looking and which cards to take after looking (CR 401.2, 701.23).</summary>
internal static partial class SearchWorth
{
    internal static bool JudgesDestination(EffectDef.SearchForLands search) => search.To switch
    {
        FoundLandsGo.IntoExile or FoundLandsGo.IntoYourGraveyard => true,
        FoundLandsGo.TopAfterShuffle => search.Count != 1 || search.Amount is not null || search.TopInAnyOrder,
        FoundLandsGo.IntoYourHand => search.Zones == SearchZones.Library && !LandQuality.Is(search.Finds)
            && NamesIn(search.Finds) is null,
        _ => false,
    };

    private static bool SeveralToBattlefield(EffectDef.SearchForLands search) =>
        search is { Searchers: LibrarySearchers.You, Zones: SearchZones.Library, Count: > 1,
            To: FoundLandsGo.OntoTheBattlefield or FoundLandsGo.OntoTheBattlefieldTapped or FoundLandsGo.TappedBattlefieldThenHand };

    internal static SearchPickPolicy PickPolicy(EffectDef.SearchForLands? search, FoundLandsGo destination, SearchZones zones)
    {
        if (search is not null && JudgesDestination(search)) return SearchPickPolicy.Destination;
        if (search is not null && SeveralToBattlefield(search) && !LandQuality.Is(search.Finds))
            return SearchPickPolicy.Battlefield;
        if (zones != SearchZones.Library || destination == FoundLandsGo.TappedBattlefieldThenHand)
            return SearchPickPolicy.Qualified;
        if (search is null || LandQuality.Is(search.Finds)) return SearchPickPolicy.Default;
        return destination switch
        {
            FoundLandsGo.OntoTheBattlefield or FoundLandsGo.OntoTheBattlefieldTapped => SearchPickPolicy.Battlefield,
            FoundLandsGo.IntoYourHand => SearchPickPolicy.Qualified,
            _ => SearchPickPolicy.Default,
        };
    }

    internal static GameContext? PickView(GameContext? game, LibrarySearchPick? pick) =>
        pick is null ? game : game?.ForLibrarySearchPick(pick);

    internal static int Gain(Player player, EffectDef.SearchForLands search, GameContext? game = null,
        ICard? leavingHand = null, bool makingSearch = false)
    {
        if (!makingSearch && search.Searchers == LibrarySearchers.EachOpponent) return 0;
        var zones = LandSearchRider.AvailableZones(player, search.Zones, out var limit);
        var reachable = (zones & SearchZones.Library) == 0 ? 0 : Math.Min(limit ?? int.MaxValue, player.Zones.Library.Count);
        // A copy the searcher can see elsewhere cannot also be in their library (CR 400.1).
        if (reachable > 0 && NamesIn(search.Finds) is { } names) reachable = Math.Min(reachable, SeatLibrary.MostNamed(player, names));
        if ((zones & SearchZones.Graveyard) != 0) reachable += player.Zones.Graveyard.Count;
        if (reachable == 0 || search.Count == 0 && search.Amount is null) return 0;

        if (SeveralToBattlefield(search) && !MayFindCard(player, search.Finds)) return 0;
        var lands = LandQuality.Is(search.Finds);
        if (JudgesDestination(search))
        {
            if (lands && !SeatLibrary.MayHoldLand(player, LandQuality.NamedTypes(search.Finds) ?? [])) return 0;
            if (!lands && search.Zones == SearchZones.Library && search.Finds != ObjectFilter.Any
                && (search.To is FoundLandsGo.IntoYourHand or FoundLandsGo.TopAfterShuffle) && !MayFindCard(player, search.Finds))
                return 0;
        }
        var amount = search.Count == EffectDef.SearchForLands.Unbounded ? 1 : Math.Min(reachable, search.Count);
        return search.To switch
        {
            FoundLandsGo.IntoExile => search.LetsYouStop && lands && WorthExilingLands(player, search, leavingHand)
                ? CreatureSacrificeActivationPolicy.PointsPerCard : 0,
            FoundLandsGo.IntoYourGraveyard => GraveyardGain(player, search, game, amount),
            FoundLandsGo.TopAfterShuffle when JudgesDestination(search) && lands =>
                2 * Math.Min(amount, LandsWorthFinding(player, search, leavingHand)),
            FoundLandsGo.TopAfterShuffle when JudgesDestination(search) => 2 * amount,
            FoundLandsGo.OntoTheBattlefield => 6 * amount,
            FoundLandsGo.OntoTheBattlefieldTapped => 5 * amount,
            _ => CreatureSacrificeActivationPolicy.PointsPerCard * amount,
        };
    }

    private static bool MayFindCard(Player player, ObjectFilter finds)
    {
        var names = SeatLibrary.PossibleLibraryNames(player, out var unidentified);
        return unidentified || names.Distinct(StringComparer.OrdinalIgnoreCase).Any(name =>
            PossiblePrint(name) is not { } print || KnownMatch(finds, print) != false);
    }

    private static bool WorthExilingLands(Player player, EffectDef.SearchForLands search, ICard? leavingHand)
    {
        var supply = LandSupply.For(player, leavingHand: leavingHand);
        if (!supply.HasSpare || player.Zones.Library.Count <= 1) return false;
        return MayFindLand(player, search, print => (PrintedLandColors(print) & supply.MissingColors) == ManaTypes.None);
    }

    private static int LandsWorthFinding(Player player, EffectDef.SearchForLands search, ICard? leavingHand)
    {
        var supply = LandSupply.For(player, leavingHand: leavingHand);
        if (supply.Missing > 0 || supply.MissingColors == ManaTypes.None) return supply.Missing;
        return MayFindLand(player, search, print => (PrintedLandColors(print) & supply.MissingColors) != ManaTypes.None) ? 1 : 0;
    }

    private static bool MayFindLand(Player player, EffectDef.SearchForLands search, Func<PrintedFace, bool> basicHelps)
    {
        var names = SeatLibrary.PossibleLibraryNames(player, out var unidentified);
        return unidentified || names.Distinct(StringComparer.OrdinalIgnoreCase).Any(name =>
            PossiblePrint(name) is not { } print || print.Types.Contains(CardType.Land) && KnownMatch(search.Finds, print) != false
                && (!print.Supertypes.Contains(CardSupertype.Basic) || basicHelps(print)));
    }

    private static ManaTypes PrintedLandColors(PrintedFace print)
    {
        var colors = ManaTypes.None;
        foreach (var subtype in print.Subtypes)
            if (BasicLandManaColors.Map.TryGetValue(subtype, out var symbol))
                colors |= ManaCouldProduce.TypesOf(ManaCost.Parse(symbol));
        return colors;
    }

    private static string[]? NamesIn(ObjectFilter finds) => finds switch
    {
        ObjectFilter.HasName one => [one.Name],
        ObjectFilter.Or(ObjectFilter.HasName first, ObjectFilter.HasName second) => [first.Name, second.Name],
        _ => null,
    };

    internal static int? ClueTrade(Player player, EffectDef.SearchForLands search, IReadOnlyList<Permanent> eligible, int count)
    {
        if (count <= 1 || search.To != FoundLandsGo.IntoYourHand
            || !eligible.Take(count).All(card => card.IsToken && CurrentCharacteristics.HasSubtype(card, CardSubtype.Clue)))
            return null;
        var gain = Gain(player, search);
        if (gain == 0) return 0;
        // CR 111.10f. Preserve the ability to buy draws when still filling out the hand. Once the seat has
        // spells and mana to use them, turning spare Clues into the best card the library holds is worth the trade.
        var supply = LandSupply.For(player);
        var needsDraw = player.Zones.Hand.CardsView.Count(card => !OutsideCardPolicy.IsLand(card)) < 2;
        if ((needsDraw || supply.Missing > 0) && eligible.Count == count)
        {
            var mana = new ManaAvailability(PaymentContext.For(player));
            if (eligible.Any(clue => mana.CanPayWithAnySource(ClueDrawCost,
                ManaSpendContext.ForAbilityCost(clue).Taking([clue])) == ManaAffordability.Payable))
                return 0;
        }
        return Math.Max(gain, 1 + eligible.Take(count).Sum(SacrificeTradePolicy.CostOfGivingUp));
    }

    private static readonly ManaCost ClueDrawCost = ManaCost.Parse("{2}");

    internal static bool TryPick(GameContext? game, IReadOnlyList<ICard> offered, out ICard? picked)
    {
        picked = null;
        if (game?.SearchPick is not { Policy: not SearchPickPolicy.Default } pick) return false;
        if (offered.Count == 0) return true;
        picked = pick.Policy switch
        {
            SearchPickPolicy.Battlefield => PickForEntry(game.Self, offered, pick),
            SearchPickPolicy.Qualified => ModeJudge.PickQualifiedSearch(game.Self, offered),
            _ => PickForDestination(game, offered, pick),
        };
        return true;
    }

    private static ICard? PickForEntry(Player player, IReadOnlyList<ICard> offered, LibrarySearchPick pick)
    {
        // The lands have not moved yet. Count earlier choices when fixing the colours of the hand (CR 701.23h).
        if (offered.All(OutsideCardPolicy.IsLand))
        {
            var missing = LandSupply.For(player, pick.Found).MissingColors;
            if (missing != ManaTypes.None && offered.FirstOrDefault(card => (LandColors(card) & missing) != 0) is { } source)
                return source;
        }
        return pick.Destination == FoundLandsGo.IntoYourHand
            ? ModeJudge.PickQualifiedSearch(player, offered) : HandEntryPolicy.Best(offered, pick.MayStop);
    }

    private static ICard? PickForDestination(GameContext game, IReadOnlyList<ICard> offered, LibrarySearchPick pick)
    {
        var player = game.Self;
        if (pick.Destination == FoundLandsGo.IntoYourGraveyard)
            return PickForGraveyard(game, offered, pick);

        var future = pick.Destination == FoundLandsGo.TopAfterShuffle;
        var lands = LandSupply.For(player, pick.Destination == FoundLandsGo.IntoExile ? [] : pick.Found);
        if (pick.Destination == FoundLandsGo.IntoExile)
        {
            if (pick.MayStop)
                return lands.HasSpare && player.Zones.Library.Count > pick.Found.Count + 1
                    ? offered.FirstOrDefault(card => OutsideCardPolicy.IsLand(card) && ProtectedColors(card) == ManaTypes.None)
                    : null;
            return offered.MinBy(card =>
                (KillsNow(game, card), ProtectedColors(card) != ManaTypes.None, SacrificeTradePolicy.CardValue(card)));
        }

        var (_, colors) = OutsideCardPolicy.ManaFor(player);
        var danger = SacrificeSituation.FacesALethalAttack(player, game.AllPlayers, withoutAttacker: null, extraBlocker: null);
        var canCastSorcery = future || game.IsOwnMainPhase(player) && game.Stack.IsEmpty;
        var best = offered.MaxBy(Rank)!;
        var (tactical, playable, value) = Rank(best);
        // Beyond the first useful spell, leave the seat a chance to draw interaction or new mana. A needed
        // land or a spell above an ordinary draw is worth putting on top again (CR 701.24b).
        if (pick.MayStop && future && (tactical == 0 && (OutsideCardPolicy.IsLand(best)
                || playable < 3 || pick.Found.Count > 0 && value <= CreatureSacrificeActivationPolicy.PointsPerCard)))
            return null;
        return best;

        (int Tactical, int Playable, int Value) Rank(ICard card)
        {
            var value = SacrificeTradePolicy.CardValue(card);
            if (OutsideCardPolicy.IsLand(card))
                return ((LandColors(card) & lands.MissingColors) != 0 ? 3 : lands.Missing > 0 ? 2 : 0, 0, value);
            var playable = OutsideCardPolicy.Rank(player, card, lands.InPlay, colors, nextTurn: future);
            if (playable == 3 && (canCastSorcery || Rules.TimingRules.CanCastAtInstantSpeed(card, player))
                && KillsNow(game, card)) return (5, playable, value);
            if (playable == 3 && danger && StopsLethalAttack(game, card, canCastSorcery))
                return (4, playable, value);
            return (0, playable, value);
        }

        ManaTypes ProtectedColors(ICard card)
        {
            if (!OutsideCardPolicy.IsLand(card)) return ManaTypes.None;
            var protectedColors = LandColors(card) & lands.MissingColors;
            // The last known source of a colour the hand needs stays, even on the last compulsory pick if another
            // legal card is available. Earlier exiles are absent from the offered cards (CR 701.23d).
            if (!pick.MayStop && protectedColors != ManaTypes.None)
                foreach (var other in offered)
                    if (!ReferenceEquals(other, card) && OutsideCardPolicy.IsLand(other))
                        protectedColors &= ~LandColors(other);
            return protectedColors;
        }
    }

    private static ManaTypes LandColors(ICard card)
    {
        var colors = ManaTypes.None;
        foreach (var ability in card.Abilities)
            if (ability is IManaAbility mana) colors |= ManaCouldProduce.TypesOf(mana.ManaGenerated);
        return colors & ManaTypes.Colors;
    }

    private readonly record struct LandSupply(int InPlay, int Held, int Needed, ManaTypes MissingColors)
    {
        internal int Missing => Math.Max(0, Needed - InPlay - Held);
        internal bool HasSpare => InPlay >= OutsideCardPolicy.ShortOfLands && Held > 0
            && InPlay + Held > Needed;

        internal static LandSupply For(Player player, IReadOnlyList<ICard>? found = null, ICard? leavingHand = null)
        {
            var inPlay = player.Zones.Battlefield.CardsView.Count(OutsideCardPolicy.IsLand);
            var held = 0;
            var needed = OutsideCardPolicy.ShortOfLands;
            var available = ManaCouldProduce.Of(player, ReflectedLands.YouControl, colorsOnly: true);
            var wanted = ManaTypes.None;
            foreach (var card in player.Zones.Hand.CardsView)
            {
                if (ReferenceEquals(card, leavingHand)) continue;
                if (OutsideCardPolicy.IsLand(card))
                {
                    held++;
                    available |= LandColors(card);
                }
                else if (card is Card spell)
                {
                    needed = Math.Max(needed, spell.ManaCostValue.CheapestTotal);
                    wanted |= ManaCouldProduce.TypesOf(spell.ManaCostValue);
                }
            }
            if (found is not null)
                foreach (var card in found)
                    if (OutsideCardPolicy.IsLand(card))
                    {
                        held++;
                        available |= LandColors(card);
                    }
            return new(inPlay, held, needed, wanted & ManaTypes.Colors & ~available);
        }
    }
}

internal sealed class HoldEmptyLibrarySearch() : CastHold(86, 86)
{
    internal static bool GainsNothing(EffectDef? effect, GameContext game, ICard card)
    {
        // CR 608.2c. A search ban still leaves the discard or life loss. An independent draw can still help.
        if (effect is EffectDef.Instructions joined)
            effect = joined.Steps switch
            {
                [EffectDef.PlayersDiscard { Who: Drawers.You, Amount: DiscardAmount.Hand }, var after] => after,
                [var before, EffectDef.LoseLife { Who: LifeLosers.You }] => before,
                _ => null,
            };
        return effect is EffectDef.SearchForLands { Zones: SearchZones.Library } search
            && SearchWorth.Gain(game.Self, search, game, leavingHand: card) == 0;
    }

    internal override bool Holds(ref CastHoldQuestion cast) => GainsNothing(cast.Definition?.Effect, cast.Game, cast.Card);
}
