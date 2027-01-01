using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

/// <summary>
/// CR 613.1f — an ability a layer 6 effect gives: what the view holds
/// (<see cref="Def"/>) and how the ability object on the bearer is made. The
/// object is needed until activation, triggers and static abilities read the
/// view (structural step 9.1); it is made for each bearer, so its source and
/// controller are the bearer and the bearer's controller (CR 113.7, 113.8).
/// </summary>
public sealed record GrantedAbility(AbilityDef Def, Func<Permanent, IReadOnlyList<IAbility>> Build)
{
    /// <summary>The words quoted by the granting instruction, for the bearer's ability list (CR 113.2c).</summary>
    internal string? GrantedText { get; init; }

    /// <summary>CR 702.1, 509.1c, 702.98a, 702.164b — count each grant of a keyword
    /// whose instances work independently and have no associated trigger.</summary>
    internal static bool IsCountedByInstance(string keyword) =>
        KeywordMarkers.IsNumbered(keyword)
        || keyword.Equals(Combat.Flanking.Keyword, StringComparison.OrdinalIgnoreCase)
        || keyword.Equals(Combat.CombatAbilities.AllAbleBlockers, StringComparison.OrdinalIgnoreCase)
        || UnleashReplacement.IsKeyword(keyword);

    /// <summary>CR 702.1, 613.1f � a keyword a layer 6 effect gives as data alone: an engine reader enforces it from the
    /// marker (<see cref="KeywordMarkers.IsReadFromMarker"/>), and it is neither counted by instance nor a triggered
    /// ability, so the bearer needs no ability object of it.</summary>
    internal static bool WorksFromItsMarker(string keyword) =>
        KeywordMarkers.IsReadFromMarker(keyword) && !IsCountedByInstance(keyword) && !KeywordTriggers.Has(keyword);

    /// <summary>"Has [keyword]", with its number when it has one ("ward {1}"). A
    /// keyword that is a triggered ability (<see cref="KeywordTriggers"/>: melee,
    /// exalted, battle cry, bushido) comes with that ability, the bearer's own (CR 113.8).</summary>
    public static GrantedAbility Keyword(string name, int? value = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Keyword required", nameof(name));
        if (BloodthirstReplacement.IsKeyword(name))
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            return new(new AbilityDef.Keyword(BloodthirstReplacement.Keyword) { Value = value },
                bearer => [BloodthirstReplacement.Marker(bearer, bearer.Controller ?? bearer.Owner!, value, granted: true)]);
        }
        var triggers = KeywordTriggers.Has(name);
        if (triggers) KeywordTriggers.ValidateValue(name, value);
        var numbered = triggers && value.HasValue;
        return new(new AbilityDef.Keyword(name) { Value = value },
            bearer =>
            {
                var you = bearer.Controller ?? bearer.Owner!;
                var marker = new KeywordAbility(name, bearer, you, arg: value) { FromCountedGrant = numbered };
                return triggers ? [marker, KeywordTriggers.Build(name, bearer, you, value)] : [marker];
            });
    }

    /// <summary>"Has protection from [quality]" (CR 702.16).</summary>
    public static GrantedAbility Protection(string quality) =>
        new(new AbilityDef.Other($"protection from {quality}"), _ => [new ProtectionAbility(quality)]);

    internal static GrantedAbility Protection(Rules.ProtectionQuality quality, string text)
    {
        // A definition is shared across games. A quality naming a player or carrying a predicate
        // belongs to the builder so the fork can rebind it along with its other live references.
        AbilityDef definition = Definitions.ProtectionGrantDef.Read(text) is { } parsed && parsed.Quality == quality
            ? parsed
            : new AbilityDef.Other($"protection from {text}");
        if (quality is Rules.ProtectionQuality.AnyColor && text == "each color")
            return new(definition, _ =>
                [.. Rules.ProtectionQuality.IndividualColors(quality, text).Select(pair => new ProtectionAbility(pair.Quality, pair.Text))]);
        return new(definition, _ => [new ProtectionAbility(quality, text)]);
    }

    /// <summary>An activated ability, a mana ability included (CR 602, 605).</summary>
    public static GrantedAbility Activated(string text, Func<Permanent, IAbility> build) =>
        new(new AbilityDef.Activated(text), bearer => [build(bearer)]);

    /// <summary>"Has ward [cost]" (CR 702.21a): the keyword and the triggered
    /// ability it stands for (CR 702.21b), each the bearer's own (CR 113.8): a
    /// ward that is only the keyword counters nothing.</summary>
    public static GrantedAbility Ward(int amount)
    {
        if (amount < 1) throw new ArgumentOutOfRangeException(nameof(amount));
        var price = Majik.Core.ValueObjects.ManaCost.Parse($"{{{amount}}}");
        return new(new AbilityDef.Keyword("Ward") { Value = amount },
            bearer =>
            [
                new KeywordAbility("Ward", bearer, bearer.Controller ?? bearer.Owner!, arg: amount),
                Majik.Core.Keywords.WardTriggerWiring.Build(
                    new Majik.Core.Keywords.WardEffect(bearer, price),
                    bearer.Controller ?? bearer.Owner!),
            ]);
    }

    /// <summary>Several activated abilities one clause gives ("add one mana of any color").</summary>
    public static GrantedAbility ActivatedSet(string text, Func<Permanent, IReadOnlyList<IAbility>> build) =>
        new(new AbilityDef.Activated(text), build);

    /// <summary>A triggered ability (CR 603).</summary>
    public static GrantedAbility Triggered(string text, Func<Permanent, IAbility> build) =>
        new(new AbilityDef.Triggered(text), bearer => [build(bearer)]);

    internal static GrantedAbility Triggered(Definitions.TriggeredAbilityDef frame) => new(frame,
        bearer => [frame.Build(bearer, bearer.Controller ?? bearer.Owner!)]);

    /// <summary>A quoted trigger that names <paramref name="granter"/> (CR 201.5a): each instance takes the object the
    /// granter is as it gives the ability (CR 400.7).</summary>
    internal static GrantedAbility Triggered(Definitions.TriggeredAbilityDef frame, Permanent granter) => new(frame,
        bearer => [frame.Build(bearer, bearer.Controller ?? bearer.Owner!, restored: null, granter: granter.Ref)]);

    /// <summary>An ability object made before the grant (a copy's, CR 707.2; a
    /// resolving effect's), named by <paramref name="text"/>.</summary>
    public static GrantedAbility Of(IAbility ability, string text)
    {
        ArgumentNullException.ThrowIfNull(ability);
        AbilityDef def = ability switch
        {
            KeywordAbility keyword => new AbilityDef.Keyword(keyword.Keyword) { Value = keyword.Arg },
            ITriggeredAbility => new AbilityDef.Triggered(text),
            IActivatedAbility or IManaAbility or LoyaltyAbility => new AbilityDef.Activated(text),
            _ => new AbilityDef.Other(text),
        };
        return new(def, _ => [ability]);
    }

    /// <summary>Any other ability, as it is built.</summary>
    public static GrantedAbility Other(string text, Func<Permanent, IAbility> build) =>
        new(new AbilityDef.Other(text), bearer => [build(bearer)]);
}

/// <summary>
/// The ability objects one grant has put on its bearers (until step 9.1). It
/// holds no layer behaviour: what the grant does to characteristics is the
/// definition of the effect that carries it, and which objects should have the
/// abilities is that definition's selector, asked by
/// <see cref="ContinuousEffectsService.SyncAbilityGrants()"/>.
/// </summary>
internal sealed class AbilityGrant
{
    private sealed record Held(IReadOnlyList<IAbility> Abilities, TriggerManager? RegisteredWith);

    private readonly Dictionary<Permanent, Held> _bearers = new(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<object> _lastBuiltFrom = [];

    public AbilityGrant(GrantedAbility ability) => Ability = ability ?? throw new ArgumentNullException(nameof(ability));

    public GrantedAbility Ability { get; }

    /// <summary>The permanents a group grant looks at; null for every permanent of the game.</summary>
    public Func<IEnumerable<Permanent>>? Candidates { get; init; }

    /// <summary>Where a granted triggered ability is registered; null for the bearer's game's.</summary>
    public TriggerManager? Triggers { get; init; }

    /// <summary>The objects the abilities are read from ("all activated abilities
    /// of the cards exiled with it", CR 607.2a). A change makes them again.</summary>
    public Func<IReadOnlyList<object>>? BuiltFrom { get; init; }

    /// <summary>A live callback asked of the permanent with the static ability.
    /// Use the selector for conditions that can be read during payment.</summary>
    public Func<Permanent, bool>? While { get; init; }

    /// <summary>The mutations that can change what <see cref="While"/> answers: every one, unless the condition says.</summary>
    internal GrantMutation WhileReads { get; init; } = GrantMutation.All;

    // The candidate provider enumerates battlefield membership and the builder
    // input reads linked zone membership. The selector still decides which
    // permanents receive the grant, including counter and control changes.
    internal bool ZoneMembershipInputs { get; set; }

    internal bool HasOpaquePaymentInputs => While is not null
        || !ZoneMembershipInputs && (BuiltFrom is not null || Candidates is not null);

    /// <summary>The ability is one a copy effect gives (CR 707.2): a copiable
    /// value, which every "loses all abilities" removes, whenever it began.</summary>
    public bool IsCopiedValue { get; init; }

    /// <summary>The ability is printed on its bearer under a symbol (a station symbol, CR 722.2a; max speed, CR
    /// 702.178a; a level symbol, CR 711.2a): the bearer's own, not one an effect added (CR 613.1f).</summary>
    internal bool IsUnderOwnSymbol { get; init; }

    public IReadOnlyCollection<Permanent> Bearers => _bearers.Keys;

    public IReadOnlyList<IAbility> On(Permanent bearer) =>
        _bearers.TryGetValue(bearer, out var held) ? held.Abilities : [];

    // These mutations can be ruled out by a declarative selector. A new selector,
    // custom candidate source or ability builder input takes the conservative path.
    internal GrantMutation Reads(Selector selector) =>
        Candidates is not null || BuiltFrom is not null ? GrantMutation.All
        : While is null ? ReadsSelector(selector) : WhileReads | ReadsSelector(selector);

    internal static GrantMutation ReadsSelector(Selector selector) => selector switch
        {
            ZoneSelector zone => Reads(zone.Filter),
            SourceSelector source => Reads(source.Filter),
            AttachedToSelector attached => Reads(attached.Filter),
            _ => GrantMutation.All,
        };

    private static GrantMutation Reads(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And both => Reads(both.A) | Reads(both.B),
        ObjectFilter.Or either => Reads(either.A) | Reads(either.B),
        ObjectFilter.Not negated => Reads(negated.A),
        ObjectFilter.YouControlOne any => Reads(any.Matching),
        ObjectFilter.YouControlSeveral several => Reads(several.Matching),
        ObjectFilter.WithAttached attached => Reads(attached.Attachment),
        ObjectFilter.SourceMatches source => Reads(source.Condition),
        // A graveyard membership change already invalidates every grant.
        ObjectFilter.GraveyardQuantity count => Reads(count.Condition.Cards.Filter),
        ObjectFilter.SourceCounters or ObjectFilter.WithCounters => GrantMutation.Counters,
        ObjectFilter.WithKeyword => GrantMutation.Keywords,
        ObjectFilter.IsTappedNow => GrantMutation.Tapped,
        ObjectFilter.TurnCountAtLeast { CanProject: true } or ObjectFilter.NoSpellCastByYouThisTurn
            or ObjectFilter.PlayerCount or ObjectFilter.YouHavePoison or ObjectFilter.YouHoldTheBlessing
            or ObjectFilter.YouHoldTheCrown or ObjectFilter.YouCompletedDungeon
            or ObjectFilter.YouHoldInitiative => Majik.Core.Players.Agents.StaticPlayerPolicy.Reads(filter),
        ObjectFilter.NonlandEntriesForYou or ObjectFilter.EnteredThisTurn => GrantMutation.Entries,
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype
            or ObjectFilter.HasCardSupertype or ObjectFilter.IsHistoricObject or ObjectFilter.HasColor or ObjectFilter.ControlledByYou or ObjectFilter.ControlledByAnOpponent
            or ObjectFilter.OwnedByTheController or ObjectFilter.NotTheSource or ObjectFilter.HasName
            or ObjectFilter.SharesTheSourcesName or ObjectFilter.InYourTurn or ObjectFilter.PermanentManaValue or ObjectFilter.CardManaValue
            or ObjectFilter.ColorsCounted => GrantMutation.None,
        _ => GrantMutation.All,
    };

    /// <summary>Makes the bearers exactly <paramref name="desired"/> (CR 611.3a).</summary>
    public void Reconcile(HashSet<Permanent> desired)
    {
        if (_refresh)
        {
            _refresh = false;
            RevokeAll();
        }
        if (BuiltFrom is not null)
        {
            var from = BuiltFrom();
            if (!from.SequenceEqual(_lastBuiltFrom, ReferenceEqualityComparer.Instance))
            {
                RevokeAll();
                _lastBuiltFrom = from.ToList();
            }
        }

        // CR 702.26b,d: keep the grant's existing ability instances on absent bearers.
        // Dictionary supports removing the current entry during enumeration.
        foreach (var bearer in _bearers.Keys)
            if (!desired.Contains(bearer) && !bearer.IsPhasedOut) RevokeFrom(bearer);

        foreach (var bearer in desired)
            if (!_bearers.ContainsKey(bearer)) GiveTo(bearer);
    }

    private bool _refresh;
    internal void RequestRefresh() => _refresh = true;

    public void RevokeAll(bool keepPhasedBearers = false)
    {
        if (_bearers.Count == 0) return;
        foreach (var bearer in _bearers.Keys.ToList())
            if (!keepPhasedBearers || !bearer.IsPhasedOut) RevokeFrom(bearer);
    }

    private void GiveTo(Permanent bearer)
    {
        var abilities = Ability.Build(bearer);
        // CR 113.7, 113.8 — a granted ability is the bearer's. A triggered or
        // mana ability reads "you" off its source as it is used, so any other
        // source would leave it with that object's controller (#5204).
        foreach (var ability in abilities)
        {
            var source = ability switch
            {
                ITriggeredAbility t => t.Source,
                IActivatedAbility a => a.Source,
                IManaAbility m => m.Source,
                _ => bearer,
            };
            if (!ReferenceEquals(source, bearer))
                throw new InvalidOperationException(
                    $"An ability granted to {bearer.Name} must have it as its source: {Ability.Def}");
        }
        MarkCountedGrant(abilities, true);
        _bearers[bearer] = new Held(abilities, Attach(bearer, abilities, Triggers));
    }

    // CR 613.1f. The layer supplies the instance even when the grant uses a prebuilt marker
    // (GrantedAbility.Of). Only exclude that marker from printed values while the grant holds it.
    private void MarkCountedGrant(IReadOnlyList<IAbility> abilities, bool granted)
    {
        if (Ability.Def is not AbilityDef.Keyword keyword || !GrantedAbility.IsCountedByInstance(keyword.Name)) return;
        foreach (var ability in abilities)
            if (ability is KeywordAbility marker && string.Equals(marker.Keyword, keyword.Name, StringComparison.OrdinalIgnoreCase))
                marker.FromCountedGrant = granted;
    }

    internal static TriggerManager? Attach(Permanent bearer, IReadOnlyList<IAbility> abilities, TriggerManager? manager)
    {
        TriggerManager? registeredWith = null;
        foreach (var ability in abilities)
        {
            bearer.AddAbility(ability);
            if (ability is TriggeredAbility given) given.IsGranted = true;
            // CR 603.2 — a granted triggered ability triggers like any other: the
            // bearer changes no zone as it gains it, so the trigger manager's
            // binding by zone never sees it (#4942). Keep registrations on phased-out
            // bearers so the same ability can resume when the bearer phases in.
            if (ability is ITriggeredAbility triggered
                && triggered.ActiveZones.Contains(bearer.Zone)
                && (manager ?? (bearer.Controller ?? bearer.Owner)?.Game?.Services.Triggers ?? TriggerManagerRegistry.Get())
                    is { } triggers)
            {
                triggers.RegisterTriggeredAbility(triggered);
                registeredWith = triggers;
            }
        }
        return registeredWith;
    }

    private void RevokeFrom(Permanent bearer)
    {
        if (!_bearers.Remove(bearer, out var held)) return;
        Detach(bearer, held.Abilities, held.RegisteredWith);
        MarkCountedGrant(held.Abilities, false);
    }

    internal static void Detach(Permanent bearer, IReadOnlyList<IAbility> abilities, TriggerManager? manager)
    {
        foreach (var ability in abilities)
        {
            bearer.RemoveAbility(ability);
            // CR 113.7a, 603.10a. Retirement preserves both earlier pending firings
            // and the matches already recorded on the departing event.
            if (ability is ITriggeredAbility triggered) manager?.RetireTriggeredAbility(triggered);
        }
    }
}
