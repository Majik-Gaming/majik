using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.Simulation;

namespace Majik.Core.Rules;

/// <summary>
/// What one standing "you may play / cast ... from [a zone]" ability allows
/// (CR 601.3, 305.1). The predicates are read each time the permission is
/// asked, so they must not capture a game: write them <c>static</c>.
/// </summary>
public sealed record ZonePlayPermission
{
    /// <summary><see cref="ZoneType.Library"/> (its top card only, CR 401.5)
    /// or <see cref="ZoneType.Graveyard"/> (the player's own).</summary>
    public required ZoneType From { get; init; }

    /// <summary>Which land cards may be played there; null when none.</summary>
    public Func<ICard, bool>? Lands { get; init; }

    /// <summary>Which nonland cards may be cast from there; null when none.</summary>
    public Func<ICard, bool>? Spells { get; init; }

    /// <summary>A mana-value ceiling on the permitted spell (CR 601.2e, 202.3e).</summary>
    internal int? MaximumSpellManaValue { get; init; }

    internal Definitions.CostSpellFilter.CreaturePower? CreaturePower { get; init; }

    internal bool GrantsCastHaste { get; init; }

    internal bool AllowsSpell(ICard card, Player caster, int x = 0) => (CreaturePower is { } power
        ? power.Matches(card, caster) : Spells?.Invoke(card) == true)
        && (MaximumSpellManaValue is not int limit || SpellManaValue.With(card, x) <= limit);

    /// <summary>"As long as ...": the permission holds only while this does.</summary>
    public Func<Player, bool>? While { get; init; }

    /// <summary>"During your turn".</summary>
    public bool DuringYourTurnOnly { get; init; }

    /// <summary>"Once during each of your turns". Casts from a graveyard only.</summary>
    public bool OnceEachTurn { get; init; }

    /// <summary>CR 401.2, 701.20. Who can see the top card while this grant holds.</summary>
    public LibraryTopVisibility TopVisibility { get; init; }

    /// <summary>Whether the controller may see the top card under this permission.</summary>
    public bool RevealsTop
    {
        get => TopVisibility != LibraryTopVisibility.Hidden;
        init => TopVisibility = value ? LibraryTopVisibility.Controller : LibraryTopVisibility.Hidden;
    }

    /// <summary>CR 118.9 — what a cast made this way pays instead of the mana
    /// cost (Bolas's Citadel). Casts from the library only.</summary>
    public Func<IAlternativeCost>? InsteadOfManaCost { get; init; }

    /// <summary>Life paid in addition to the other costs (Festival of Embers).
    /// Casts from a graveyard only.</summary>
    public int AdditionalLife { get; init; }

    /// <summary>CR 118.8 — a cost paid in addition to the other costs (retrace's
    /// land card). Casts from a graveyard only.</summary>
    public Func<IAdditionalCost>? AdditionalCost { get; init; }

    /// <summary>CR 702.81a — the cards in the player's graveyard that <paramref name="cards"/>
    /// picks have retrace: each may be cast from there by discarding a land card in
    /// addition to paying its other costs. Two such grants cost one land.</summary>
    public static ZonePlayPermission Retrace(Func<ICard, bool> cards) => new()
    {
        From = ZoneType.Graveyard,
        Spells = cards,
        AdditionalCost = static () => DiscardFilteredCost.LandCard(),
    };
}

/// <summary>
/// The game's registry of standing permissions to play or cast cards from the
/// top of a library or from a graveyard. A card registers one with
/// <see cref="WhileOnBattlefield"/>; everything that asks what a player may
/// play from outside their hand reads it through <see cref="PlayPermissions"/>.
/// Permissions about one card ("you may cast that card") are not here: they are
/// stamped on the card (<see cref="Card.RuntimeGraveyardCastCost"/> and its
/// neighbours) and read by the same <see cref="PlayPermissions"/>.
/// </summary>
public static class ZonePlayPermissions
{
    /// <summary>Per-game store: the token-keyed grant list and its lock.</summary>
    public sealed class Store
    {
        internal readonly List<Grant> Grants = new();
        internal readonly object Gate = new();

        /// <summary>#5824 — a copy of the game has the same permissions (CR 601.3).
        /// A grant's once-each-turn use is the one its card's entry holds.</summary>
        internal void CarryInto(Store copy, SimRebinder rebinder)
        {
            lock (Gate)
                foreach (var grant in Grants)
                    copy.Grants.Add(rebinder.Bound(grant));
        }
    }

    /// <summary>The turn a once-each-turn permission was last used on.</summary>
    internal sealed class TurnUse
    {
        public int? OnTurn { get; set; }
    }

    internal sealed class Grant(
        object token, Player player, ZonePlayPermission permission, TopPlayFilter? filter, TurnUse use,
        Permanent? source)
    {
        public object Token { get; } = token;
        public Player Player { get; } = player;
        public ZonePlayPermission Permission { get; } = permission;

        /// <summary>The filter a <see cref="LibraryTopPlayPermissions"/> grant was made with.</summary>
        public TopPlayFilter? Filter { get; } = filter;

        public TurnUse Use { get; } = use;

        /// <summary>CR 613.1f — whose static ability gave it (<see cref="StandingSource"/>): it gives nothing
        /// while that permanent has lost the ability.</summary>
        public Permanent? Source { get; } = source;
    }

    private static readonly AmbientRegistryStore<Store> _ambient = new();

    /// <summary>Install a fresh per-game store. See <see cref="GameRegistries"/>.</summary>
    public static IDisposable PushScope() => _ambient.Push(new Store());

    /// <summary>Install a game's own store (<see cref="GameRegistries"/>).</summary>
    internal static IDisposable PushScope(Store store) => _ambient.Push(store);

    /// <summary>
    /// CR 611.3a — <paramref name="source"/>'s controller has
    /// <paramref name="permission"/> while it is on the battlefield; the
    /// permission goes with control of it and ends as it leaves. Needs no event
    /// bus, so every way of building the card has it.
    /// </summary>
    public static void WhileOnBattlefield(ICard source, ZonePlayPermission permission)
    {
        ArgumentNullException.ThrowIfNull(source);
        Check(permission);
        var card = (Card)source;
        var restriction = permission.While;
        var active = permission with
        {
            While = player => card.IsPresentOnBattlefield && restriction?.Invoke(player) != false,
        };
        // A once-each-turn use belongs to the object and the player (CR
        // 400.7): it outlives a change of control and back.
        var uses = new Dictionary<(ObjectRef Object, Player Player), TurnUse>();
        card.AddBattlefieldRegistration(() =>
        {
            if ((card.Controller ?? card.Owner) is not { } player) return static () => { };
            var key = (card.Ref, player);
            if (!uses.TryGetValue(key, out var use)) uses[key] = use = new TurnUse();
            var token = new object();
            Add(token, player, active, filter: null, use);
            return () => Remove(token);
        });
    }

    /// <summary>A standing reveal of every library grants visibility without permission to play cards.</summary>
    internal static void RevealEveryLibraryWhileOnBattlefield(Card source)
    {
        var reveal = new ZonePlayPermission { From = ZoneType.Library, TopVisibility = LibraryTopVisibility.Public };
        source.AddBattlefieldRegistration(() =>
        {
            var token = new object();
            var controller = source.Controller ?? source.Owner;
            if (controller?.Game is { } game)
                foreach (var player in game.Players) Add(token, player, reveal);
            else if (controller is not null) Add(token, controller, reveal);
            return () => Remove(token);
        });
    }

    /// <summary>Give <paramref name="player"/> a permission until
    /// <see cref="Remove"/> is called with <paramref name="token"/>.
    /// Idempotent for the same token, player and permission.</summary>
    public static void Add(object token, Player player, ZonePlayPermission permission) =>
        Add(token, player, permission, filter: null);

    internal static void Add(
        object token, Player player, ZonePlayPermission permission, TopPlayFilter? filter, TurnUse? use = null)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(player);
        Check(permission);
        var store = _ambient.Current;
        lock (store.Gate)
        {
            if (store.Grants.Any(g => ReferenceEquals(g.Token, token) && ReferenceEquals(g.Player, player)
                    && (filter is { } f ? g.Filter == f : ReferenceEquals(g.Permission, permission))))
            {
                return;
            }
            store.Grants.Add(new Grant(token, player, permission, filter, use ?? new TurnUse(), StandingSource.Current));
        }
    }

    /// <summary>End every permission given under <paramref name="token"/>.</summary>
    public static void Remove(object token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var store = _ambient.Current;
        lock (store.Gate) store.Grants.RemoveAll(g => ReferenceEquals(g.Token, token));
    }

    /// <summary>Reset the active store. Test-only.</summary>
    public static void Clear()
    {
        var store = _ambient.Current;
        lock (store.Gate) store.Grants.Clear();
    }

    /// <summary>The player's grants for <paramref name="zone"/> whose
    /// "as long as" condition holds, in the order given.</summary>
    internal static IReadOnlyList<Grant> Holding(Player player, ZoneType zone, bool? landOnTheirTurn = null)
    {
        var store = _ambient.Current;
        List<Grant> grants;
        lock (store.Gate)
        {
            if (store.Grants.Count == 0) return [];
            grants = store.Grants.Where(g => ReferenceEquals(g.Player, player) && g.Permission.From == zone
                && (landOnTheirTurn is null || g.Permission.Lands is not null
                    && (landOnTheirTurn == true || !g.Permission.DuringYourTurnOnly))).ToList();
        }
        // Outside the lock: a condition reads the board.
        return grants.Where(g => !StandingSource.IsLost(g.Source) && g.Permission.While?.Invoke(player) != false)
            .ToList();
    }

    internal static LibraryTopVisibility TopVisibility(Player player)
    {
        var visibility = LibraryTopVisibility.Hidden;
        var store = _ambient.Current;
        // A seat observation only needs the strongest active reveal. Avoid
        // materializing Holding's two lists for every look at the same top.
        // As in Holding, evaluate conditions outside the registry lock.
        ZonePlayPermission[]? conditional = null;
        var count = 0;
        lock (store.Gate)
        {
            foreach (var grant in store.Grants)
            {
                var permission = grant.Permission;
                if (permission.TopVisibility <= visibility
                    || !ReferenceEquals(grant.Player, player) || permission.From != ZoneType.Library
                    || StandingSource.IsLost(grant.Source)) continue;
                if (permission.While is null)
                {
                    if (permission.TopVisibility > visibility) visibility = permission.TopVisibility;
                    continue;
                }
                conditional ??= System.Buffers.ArrayPool<ZonePlayPermission>.Shared.Rent(store.Grants.Count);
                conditional[count++] = permission;
            }
        }
        if (conditional is null) return visibility;
        try
        {
            for (var i = 0; i < count; i++)
                if (conditional[i].TopVisibility > visibility && conditional[i].While!(player))
                    visibility = conditional[i].TopVisibility;
            return visibility;
        }
        finally
        {
            System.Buffers.ArrayPool<ZonePlayPermission>.Shared.Return(conditional, clearArray: true);
        }
    }

    internal static bool StillGiven(Grant grant)
    {
        var store = _ambient.Current;
        lock (store.Gate) return store.Grants.Contains(grant) && !StandingSource.IsLost(grant.Source);
    }

    internal static bool AnyFor(Player player, Func<Grant, bool> match)
    {
        var store = _ambient.Current;
        lock (store.Gate)
            return store.Grants.Any(g => ReferenceEquals(g.Player, player) && match(g) && !StandingSource.IsLost(g.Source));
    }

    /// <summary>
    /// CR 514.2 — "you may play / cast that card from your graveyard" until end
    /// of turn (Emry, Yawgmoth's Will): a land is played, any other card cast
    /// for its mana cost. The card that leaves the graveyard is a new object
    /// without it (CR 400.7).
    /// </summary>
    public static void CardFromGraveyardUntilEndOfTurn(
        Card card, Player player, Events.IEventBus? eventBus = null, bool play = true)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(player);
        if (play && (PlayPermissions.IsLand(card, backFace: false) || PlayPermissions.IsLand(card, backFace: true)))
            card.GrantPlayLandFromGraveyard();
        card.GrantRuntimeGraveyardCast();
        var granted = card.Ref;
        ExilePlayPermission.ScheduleRevocation(player, ExilePlayExpiry.EndOfTurn, eventBus, () =>
        {
            if (card.Ref != granted) return;
            if (play) card.ClearPlayLandFromGraveyard();
            card.ClearRuntimeGraveyardCast();
        });
    }

    // A term the offer and the cast do not honour for that zone is refused
    // here, rather than silently allowing more than the card says.
    private static void Check(ZonePlayPermission permission)
    {
        ArgumentNullException.ThrowIfNull(permission);
        var graveyard = permission.From == ZoneType.Graveyard;
        if (!graveyard && permission.From != ZoneType.Library)
            throw new NotSupportedException($"No permission to play from {permission.From} is read (CR 601.3).");
        if (permission.OnceEachTurn && (!graveyard || permission.Lands is not null))
            throw new NotSupportedException("A once-each-turn permission is honoured for casts from a graveyard only.");
        if (permission.AdditionalLife != 0 && !graveyard)
            throw new NotSupportedException("Additional life is honoured for casts from a graveyard only.");
        if (permission.AdditionalCost is not null && !graveyard)
            throw new NotSupportedException("An additional cost is honoured for casts from a graveyard only.");
        if (permission.MaximumSpellManaValue is not null && !graveyard)
            throw new NotSupportedException("A mana-value ceiling is judged with the announced X for casts from a graveyard only.");
        if (permission.InsteadOfManaCost is not null && graveyard)
            throw new NotSupportedException("A replacing cost is honoured for casts from the library only.");
        if ((permission.CreaturePower is not null || permission.GrantsCastHaste)
            && (graveyard || permission.CreaturePower is null || !permission.GrantsCastHaste
                || permission.InsteadOfManaCost is not null || permission.Lands is not null || permission.Spells is not null))
            throw new NotSupportedException("A creature-power library permission casts with haste for the spell's own costs.");
    }
}
