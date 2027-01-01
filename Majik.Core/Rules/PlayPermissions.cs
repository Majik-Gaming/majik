using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Rules;

/// <summary>One way a permission lets a player cast a card that is not in
/// their hand. <see cref="Cost"/> is what the cast announces (CR 601.2b); null
/// when the card is cast as it would be from the hand.</summary>
/// <param name="Id">Names the way; unique among the card's ways and the same
/// in a replay.</param>
public sealed record PermittedCast(ICard Card, ZoneType Zone, string Id, IAlternativeCost? Cost)
{
    internal Definitions.CastWayDef? PrintedWay { get; init; }
    internal bool GrantsCastHaste { get; init; }
    internal bool SpendAsAnyColor { get; init; }
    internal bool SpendAsAnyType { get; init; }
    internal GraveyardCastAlternativeCost? GraveyardTerms { get; init; }

    /// <summary>CR 601.2f, 709.3, 716.3a — the price this permission names for
    /// the card as it reads now, so for whichever spell of it is being cast.
    /// Null when the permission names no price of its own
    /// (<see cref="Cost"/> null).</summary>
    internal Func<IAlternativeCost>? PriceNow { get; init; }

    /// <summary>CR 716.3d — the permission of an Adventure's own exile: the card
    /// can't be cast as that Adventure again.</summary>
    internal bool NotItsInset { get; init; }
}

/// <summary>
/// The one reading of what a player may play or cast from outside their hand
/// because an effect lets them (CR 601.3, 305.1): standing permissions
/// (<see cref="ZonePlayPermissions"/>) and permissions stamped on a card. The
/// priority offer is built from it, so a permission it does not read is one no
/// player can use. (Keywords of the card itself, such as flashback and escape,
/// are ways of casting the offer reads from the card.) Timing, the land drop,
/// costs, targets and "can't" effects are checked by the caller as for any
/// play: a permission changes where from, not when (CR 307.1).
/// </summary>
public static class PlayPermissions
{
    /// <summary>The way id of a library-top cast that pays the card's own costs.</summary>
    public const string TopWayId = "normal";
    internal const string TopHasteWaySuffix = "-library-haste";
    public const string TopInsteadWayId = "library-life";
    public const string GraveyardWayId = "graveyard";
    public const string GraveyardGrantedWayId = "graveyard-granted";
    /// <summary>The way id of the card's own "cast this card from your
    /// graveyard by …".</summary>
    public const string GraveyardPrintedWayId = "graveyard-printed";
    public const string ExileWayId = "exile";
    /// <summary>The way id of a commander cast from the command zone, which
    /// pays the card's own costs.</summary>
    public const string CommandWayId = "normal";

    /// <summary>CR 305.1 — the lands outside their hand <paramref name="player"/>
    /// may play.</summary>
    public static IEnumerable<ICard> Lands(
        Player player, IReadOnlyList<Player> players, Player activePlayer, bool backFace = false)
    {
        ArgumentNullException.ThrowIfNull(player);
        var onTheirTurn = ReferenceEquals(player, activePlayer);

        if (TopOfLibrary(player) is { } top && IsLand(top, backFace)
            && AllowsLand(LandGrants(player, ZoneType.Library, onTheirTurn), top, player, backFace))
        {
            yield return top;
        }

        var fromGraveyard = LandGrants(player, ZoneType.Graveyard, onTheirTurn);
        foreach (var card in player.Zones.Graveyard.CardsView)
        {
            if (IsLand(card, backFace)
                && (card is Card { MayPlayFromGraveyard: true } || AllowsLand(fromGraveyard, card, player, backFace)))
                yield return card;
        }

        foreach (var land in ExilePlayPermission.PlayableLandsFromExile(player, players, backFace))
            yield return land;
    }

    /// <summary>Check one proposed land without re-enumerating every other land in the same zone.</summary>
    internal static bool AllowsLand(Player player, ICard card, IReadOnlyList<Player> players, Player activePlayer, bool backFace)
    {
        var onTheirTurn = ReferenceEquals(player, activePlayer);
        return card.Zone switch
        {
            ZoneType.Library => ReferenceEquals(TopOfLibrary(player), card)
                && AllowsLand(LandGrants(player, ZoneType.Library, onTheirTurn), card, player, backFace),
            ZoneType.Graveyard => (card is Card concrete
                    ? ReferenceEquals(concrete.HeldBy, player.Zones.Graveyard)
                    : player.Zones.Graveyard.ContainsCard(card))
                && (card is Card { MayPlayFromGraveyard: true }
                    || AllowsLand(LandGrants(player, ZoneType.Graveyard, onTheirTurn), card, player, backFace)),
            ZoneType.Exile => ExilePlayPermission.PlayableLandsFromExile(player, players, backFace)
                .Any(land => ReferenceEquals(land, card)),
            _ => false,
        };
    }

    private static IReadOnlyList<ZonePlayPermissions.Grant> LandGrants(Player player, ZoneType zone, bool onTheirTurn) =>
        ZonePlayPermissions.Holding(player, zone, landOnTheirTurn: onTheirTurn);

    internal static bool IsLand(ICard card, bool backFace) => backFace
        ? card is Card { MdfcState: { CanCastEitherFace: true, CastableBackFace.IsLand: true } }
        : IsLand(card);

    // CR 712.9 — any restriction on the land is read on the face being played.
    private static bool AllowsLand(IReadOnlyList<ZonePlayPermissions.Grant> grants, ICard card, Player player, bool backFace)
    {
        if (grants.Count == 0) return false;
        using var chosen = backFace && card is Card modal ? modal.ReadAsFace(CastFaces.BackFace(card, player)) : null;
        for (var i = 0; i < grants.Count; i++)
            if (grants[i].Permission.Lands?.Invoke(card) == true) return true;
        return false;
    }

    /// <summary>CR 601.3 — each way a permission lets <paramref name="player"/>
    /// cast a card outside their hand, on this turn.</summary>
    /// <param name="asCast">CR 601.3e — false (the offer): a card is listed when
    /// any face it could be cast as meets a permission's filter
    /// (<see cref="CastFaces.AnyFaceMeets"/>). True (the judge, <c>CastFrom</c>
    /// and <c>CastCosts</c>): the card is already read as the face proposed, and
    /// only that face is judged, so one permission's filter never lends its
    /// price to a face only another permission covers.</param>
    public static IEnumerable<PermittedCast> Casts(
        Player player, IReadOnlyList<Player> players, Player activePlayer, int turnNumber, bool asCast = false)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(players);
        var onTheirTurn = ReferenceEquals(player, activePlayer);
        return FromLibraryTop(player, onTheirTurn, asCast)
            .Concat(FromOwnGraveyard(player, onTheirTurn, turnNumber, asCast))
            .Concat(FromAnyGraveyard(player, players))
            .Concat(FromAnyExile(player, players))
            .Concat(FromCommandZone(player))
            .ToList();
    }

    /// <summary>CR 903.8 — whether <paramref name="player"/> may cast
    /// <paramref name="card"/>, in a command zone: it is their commander. The
    /// tax is part of the cost (<see cref="Majik.Core.Game.CommanderState.TaxOn"/>).</summary>
    public static bool MayCastFromCommandZone(ICard card, Player player)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(player);
        return player.Game?.Commanders.Of(card) is { } commander && commander.Owner == player.Id;
    }

    private static IEnumerable<PermittedCast> FromCommandZone(Player player)
    {
        foreach (var card in player.Zones.Command.GetCards().ToList())
        {
            if (!CanBeSpell(card) || !MayCastFromCommandZone(card, player)) continue;
            yield return new PermittedCast(card, ZoneType.Command, CommandWayId, Cost: null);
        }
    }

    private static IEnumerable<PermittedCast> FromLibraryTop(Player player, bool onTheirTurn, bool asCast)
    {
        if (TopOfLibrary(player) is not { } top || !CanBeSomeSpell(top)) yield break;
        var covering = Holding(player, ZoneType.Library, onTheirTurn)
            .Where(g => asCast
                ? g.Permission.AllowsSpell(top, player)
                // CR 305.9 — the land itself is no spell a permission could cover.
                : CastFaces.AnyFaceMeets(top, player, face => !IsLand(face) && g.Permission.AllowsSpell(face, player)))
            .ToList();
        // The player chooses which permission to cast under (CR 601.2b).
        if (covering.Any(g => g.Permission.InsteadOfManaCost is null && !g.Permission.GrantsCastHaste))
        {
            yield return new PermittedCast(top, ZoneType.Library, TopWayId, Cost: null);
        }
        if (covering.Any(g => g.Permission.GrantsCastHaste))
        {
            yield return new PermittedCast(top, ZoneType.Library, TopWayId + TopHasteWaySuffix, Cost: null)
            { GrantsCastHaste = true };
        }
        if (covering.Select(g => g.Permission.InsteadOfManaCost).FirstOrDefault(c => c is not null) is { } instead)
        {
            yield return Priced(top, ZoneType.Library, TopInsteadWayId, instead);
        }
    }

    private static IEnumerable<PermittedCast> FromOwnGraveyard(Player player, bool onTheirTurn, int turnNumber, bool asCast)
    {
        var standing = Holding(player, ZoneType.Graveyard, onTheirTurn)
            .Where(g => !g.Permission.OnceEachTurn || g.Use.OnTurn != turnNumber)
            .ToList();
        foreach (var card in player.Zones.Graveyard.GetCards().ToList())
        {
            if (card is not Card concrete || !CanBeSomeSpell(concrete)) continue;

            if (concrete.PrintedMayhem is { } mayhem && concrete.WasDiscardedForMayhemOn(turnNumber))
                yield return new PermittedCast(card, ZoneType.Graveyard, "mayhem", mayhem);

            // CR 601.3, 702.152a, 702.185a — "using its blitz (warp) ability": that price and no other.
            if (concrete.PrintedGraveyardKeyword is { } keyword && concrete.PrintedTurnPrice is { } spec
                && spec.Keyword == keyword && TurnCastPrice.Of(keyword) is { } row)
                yield return Priced(card, ZoneType.Graveyard, $"{GraveyardWayId}-{row.Id}", () => PrintedAlternativeCost.For(spec));

            List<PermittedCast>? ways = null;
            if (concrete.RuntimeGraveyardCastCost is not null)
            {
                (ways ??= []).Add(new PermittedCast(card, ZoneType.Graveyard, GraveyardWayId, Cost: null));
            }
            else if (concrete.Abilities.Any(a => a is Definitions.GraveyardCastPermissionDef.GraveyardCastPermission))
            {
                (ways ??= []).Add(new PermittedCast(card, ZoneType.Graveyard, GraveyardWayId, Cost: null)
                {
                    GraveyardTerms = new GraveyardCastAlternativeCost($"Cast {card.Name} from your graveyard",
                        concrete.ManaCostValue, new PrintedPermissionUse()),
                });
            }
            if (OwnPrintedGraveyardWay(concrete) is { } printed) (ways ??= []).Add(printed);
            foreach (var grant in standing)
            {
                if (!(asCast ? grant.Permission.AllowsSpell(card, player)
                    : CastFaces.AnyFaceMeets(card, player, face => grant.Permission.AllowsSpell(face, player)))) continue;
                var life = grant.Permission.AdditionalLife;
                var added = grant.Permission.AdditionalCost;
                var id = GraveyardWayId + (life > 0 ? $"-life{life}" : "") + (added is not null ? "-cost" : "")
                    + (grant.Permission.OnceEachTurn ? "-once" : "");
                if (ways?.Any(w => w.Id == id) == true) continue;
                (ways ??= []).Add(new PermittedCast(card, ZoneType.Graveyard, id, Cost: null)
                {
                    GraveyardTerms = new GraveyardCastAlternativeCost($"Cast {card.Name} from your graveyard",
                        concrete.ManaCostValue, new StandingPermissionUse(grant, turnNumber), life) { AdditionalCost = added },
                });
            }
            // A way with no life and no limit makes the limited ones pointless, but
            // not one that discards a card: the player may want it in the graveyard.
            if (ways is null) continue;
            var free = ways.Any(w => w.Id == GraveyardWayId);
            foreach (var way in ways)
            {
                if (!free || way.Id is GraveyardWayId or GraveyardPrintedWayId || way.GraveyardTerms?.AdditionalCost is not null)
                    yield return way;
            }

        }
    }

    // CR 601.3. Added prices accompany the player's choice of mana or an alternative cost.
    internal static PermittedCast? OwnPrintedGraveyardWay(Card card)
    {
        if (card.PrintedGraveyardCastCost is null) return null;
        var way = Definitions.CastWayDef.GraveyardOf(card);
        var instead = way?.InsteadOfMana;
        var price = new GraveyardCastAlternativeCost(
            $"Cast {card.Name} from your graveyard", instead is null ? card.ManaCostValue : ValueObjects.ManaCost.Parse(instead))
        { PaysPrintedCost = true, ReplacesManaCost = instead is not null };
        return new(card, ZoneType.Graveyard, GraveyardPrintedWayId, Cost: instead is null ? null : price)
        {
            GraveyardTerms = instead is null ? price : null,
            PrintedWay = way,
        };
    }

    // "You may cast that card" names a player, not a zone owner (Tinybones).
    private static IEnumerable<PermittedCast> FromAnyGraveyard(Player player, IReadOnlyList<Player> players)
    {
        foreach (var card in players.SelectMany(p => p.Zones.Graveyard.GetCards()).ToList())
        {
            if (card is not Card concrete || !CanBeSomeSpell(concrete)) continue;
            if (!ReferenceEquals(concrete.RuntimeGraveyardNonOwnerCastAllowedCaster, player)) continue;
            if (concrete.RuntimeGraveyardNonOwnerCastCost is null) continue;
            yield return new PermittedCast(card, ZoneType.Graveyard, GraveyardGrantedWayId, Cost: null)
            { SpendAsAnyType = concrete.RuntimeGraveyardNonOwnerCastAnyTypeMana };
        }
    }

    // An impulse draw, Ragavan, an adventurer card. The card
    // may be another player's, in their exile (#4940). Lands are played.
    private static IEnumerable<PermittedCast> FromAnyExile(Player player, IReadOnlyList<Player> players)
    {
        foreach (var card in players.SelectMany(p => p.Zones.Exile.GetCards()).ToList())
        {
            if (card is not Card concrete || !ReferenceEquals(concrete.RuntimeExileCastAllowedCaster, player)
                || !CanBeSomeSpell(concrete)) continue;
            if (ExileWay(concrete, player) is { } way) yield return way;
        }
    }

    /// <summary>The permission stamped on a card in exile that lets
    /// <paramref name="player"/> cast it, or null.</summary>
    internal static PermittedCast? ExileWay(Card card, Player player)
    {
        if (!ReferenceEquals(card.RuntimeExileCastAllowedCaster, player) || !card.RuntimeExileCastHasBegun) return null;
        if (card.RuntimeExileCastCost is not { } stamped) return null;
        var way = card.RuntimeExileCastChargesItsManaCost
            ? new PermittedCast(card, ZoneType.Exile, ExileWayId, Cost: null)
            : Priced(card, ZoneType.Exile, ExileWayId, () => new ExileCastAlternativeCost($"Cast {card.Name} from exile", stamped));
        return way with
        {
            NotItsInset = card.RuntimeExileCastNotAsInset,
            SpendAsAnyColor = card.RuntimeExileCastSpendAsAnyColor,
        };
    }

    private static PermittedCast Priced(ICard card, ZoneType zone, string id, Func<IAlternativeCost> price) =>
        new(card, zone, id, price()) { PriceNow = price };

    private static IEnumerable<ZonePlayPermissions.Grant> Holding(Player player, ZoneType zone, bool onTheirTurn) =>
        ZonePlayPermissions.Holding(player, zone).Where(g => onTheirTurn || !g.Permission.DuringYourTurnOnly);

    private static ICard? TopOfLibrary(Player player) =>
        player.Zones.Library.CardsView is { Count: > 0 } cards ? cards[0] : null;

    private static bool IsLand(ICard card) => CurrentCharacteristics.HasType(card, CardType.Land);

    // CR 305.9 — a land is never cast as itself, but it is cast face down (CR 708.4).
    private static bool CanBeSpell(ICard card) => !IsLand(card) || FaceDownCastCost.Of(card) is not null;

    // CR 709.3, 712.6, 716.3 — a land card may still be cast as another of its faces.
    private static bool CanBeSomeSpell(ICard card) =>
        CanBeSpellForItsOwnCosts(card)
        || card is Card { MdfcState: { CanCastEitherFace: true, CastableBackFace.IsLand: false } };

    // CR 716.3 — a permission also casts a land's inset.
    private static bool CanBeSpellForItsOwnCosts(ICard card) =>
        CanBeSpell(card) || card is Card { AdventureSpec: not null };

    private sealed class PrintedPermissionUse : IGraveyardCastGate
    {
        public bool CanCast(ICard card, Player caster) => ReferenceEquals(card.Owner, caster)
            && card.Abilities.Any(a => a is Definitions.GraveyardCastPermissionDef.GraveyardCastPermission);

        public void NotePerformed(ICard card, Player caster) { }
    }

    /// <summary>A cast made under a standing graveyard permission: legal while
    /// it is still given, and it uses up a once-each-turn one (CR 601.2h).</summary>
    private sealed class StandingPermissionUse(ZonePlayPermissions.Grant grant, int turnNumber) : IGraveyardCastGate
    {
        // The permission's own test of the card is asked again here: a limit
        // on the mana value judges the spell with the X announced (CR 601.2e).
        public bool CanCast(ICard card, Player caster) => CanCast(card, caster, 0);

        public bool CanCast(ICard card, Player caster, int x) =>
            ZonePlayPermissions.StillGiven(grant)
            && grant.Permission.While?.Invoke(caster) != false
            && grant.Permission.AllowsSpell(card, caster, x)
            && (!grant.Permission.OnceEachTurn || grant.Use.OnTurn != turnNumber);

        public void NotePerformed(ICard card, Player caster) => grant.Use.OnTurn = turnNumber;
    }
}
