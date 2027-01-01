using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Targeting;

/// <summary>
/// #4601 (structural step 7.4) — what a description of a set of objects picks
/// out of the game: "creature an opponent controls", "spell with mana value 3 or
/// less", "any target". A selector is data, evaluated against the game as seen
/// by a player (<see cref="SelectorView"/>); it does not hold a game, a player or
/// a card.
///
/// <para>Step 6.2 (#4584) extends it with the kinds the layer engine's affected
/// sets need. There are two things a selector can be evaluated against, and a
/// kind reads one of them:</para>
/// <list type="bullet">
///   <item>the live game as a player sees it (<see cref="Select(SelectorView)"/>):
///   <see cref="Described"/>, <see cref="Objects"/> and
///   <see cref="Custom(Func{SelectorView, IReadOnlyList{object}})"/>, the target
///   pipeline's kinds;</item>
///   <item>the characteristics view the layer engine is building
///   (<see cref="Select(EffectScope)"/>, CR 613.6): <see cref="Source"/>,
///   <see cref="AttachedTo"/>, <see cref="Permanents"/>, <see cref="CardsIn"/>
///   and <see cref="CustomInView"/>. <see cref="ReadsCharacteristicsView"/> is
///   true for these, and a continuous effect's definition takes no other: a
///   selector that read the live game from inside the layers would read
///   characteristics the pass has not computed yet.</item>
/// </list>
/// <para>The game has no characteristics view of its own until its reads
/// switch to the layer engine (structural step 6.10, #4592); from then on the
/// second family is evaluated against the game's view, and
/// <see cref="Described"/> can be given a reading of it
/// (<see cref="ObjectFilter"/>).</para>
///
/// <para>Kinds:</para>
/// <list type="bullet">
///   <item><see cref="Described"/> — the engine's reading of a target phrase
///   (<see cref="TargetCandidateService.GatherCandidates(string?, GameContext, Player, int?)"/>):
///   the category it names and its riders (controller, colour, type, mana value,
///   power or toughness, tapped, attacking, …). The common shapes are built by
///   <see cref="TargetSpec"/>'s builders.</item>
///   <item><see cref="Objects"/> — a fixed set of objects named when the request
///   was made: the choices of a prompt an effect raises as it resolves.</item>
///   <item><see cref="Custom(Func{SelectorView, IReadOnlyList{object}})"/> — the
///   escape hatch: a static function of the view (and of what the card was
///   built with), for a requirement the phrase reader cannot express yet.
///   Counted (<c>TargetSpecInFactoriesGuardTests</c>); the count only falls.</item>
/// </list>
/// </summary>
public abstract record Selector
{
    private protected Selector() { }

    /// <summary>The objects this selector picks out, as <paramref name="view"/>'s
    /// player sees the game. Order is stable (the pool order a prompt shows).</summary>
    public abstract IReadOnlyList<object> Select(SelectorView view);

    /// <summary>The engine's reading of a target phrase (CR 115.1): see
    /// <see cref="TargetCandidateService.Classify"/> for the categories and the
    /// riders it reads.</summary>
    public static Selector Described(string description) => new DescribedSelector(description ?? string.Empty);

    /// <summary>Applies an announced X to a card or permanent's mana value (CR 202.3, 601.2b-c).
    /// Null compares for equality. True means X or greater and false means X or less.</summary>
    public Selector WithAnnouncedManaValue(bool? atLeast = null) =>
        new AnnouncedXSelector(this, new AnnouncedXComparison(XMeasuredBy.ManaValue, atLeast, Strict: false));

    internal virtual bool ReadsAnnouncedX => false;

    /// <summary>The words the filter names the ability's source with (CR 201.5); null when it names none.</summary>
    internal virtual string? SelfWords => null;

    /// <summary>A fixed set of objects: the choices of a prompt raised while an
    /// effect resolves, computed by the effect.</summary>
    public static Selector Objects(IReadOnlyList<object> objects) => new ObjectsSelector(objects ?? Array.Empty<object>());

    /// <summary>"creature defending player controls" (CR 508.5, 802.2a): those
    /// of the defending player of <paramref name="firing"/>, read when the
    /// candidates are asked for; with none it picks nothing.</summary>
    public static Selector CreaturesOfDefendingPlayer(Majik.Core.Abilities.TriggeredAbility firing) =>
        new DefendingPlayerSelector(firing, ZoneType.Battlefield);

    /// <summary>"card from defending player's graveyard" (CR 508.5, 802.2a), as
    /// <see cref="CreaturesOfDefendingPlayer"/>.</summary>
    public static Selector GraveyardOfDefendingPlayer(Majik.Core.Abilities.TriggeredAbility firing) =>
        new DefendingPlayerSelector(firing, ZoneType.Graveyard);

    /// <summary>
    /// The escape hatch (#4602): a function of the view, with no captured state
    /// (a <c>static</c> lambda or a static method). "You" is
    /// <see cref="SelectorView.Viewer"/>, the spell's card or the ability's
    /// source is <see cref="SelectorView.SourceCard"/>, the game is
    /// <see cref="SelectorView.AsViewer"/>. Because it captures nothing it is
    /// evaluated for whoever controls the spell or ability now, as it is chosen
    /// (CR 601.2c) and again as it resolves (CR 608.2b). Counted
    /// (<c>TargetSpecInFactoriesGuardTests</c>); prefer <see cref="Described"/> through a
    /// <see cref="TargetSpec"/> builder, and teach the phrase reader a rider
    /// rather than add one of these.
    /// </summary>
    public static Selector Custom(Func<SelectorView, IReadOnlyList<object>> select) =>
        new CustomSelector(StaticFunction.Require(select, nameof(select)));

    /// <summary>
    /// <see cref="Custom(Func{SelectorView, IReadOnlyList{object}})"/> for a
    /// filter with a parameter: <paramref name="argument"/> is what the card was
    /// built with (a subtype, a mana value cap, a printed attach restriction),
    /// handed back to the static <paramref name="select"/>. It is never a
    /// player, a card or a game: "you" is <see cref="SelectorView.Viewer"/>,
    /// "this" is <see cref="SelectorView.SourceCard"/> and "that player" is
    /// <see cref="SelectorView.ThatPlayer"/>, so the filter follows a stolen or
    /// copied source (CR 109.5, 707.10).
    /// </summary>
    public static Selector Custom<TArgument>(TArgument argument, Func<SelectorView, TArgument, IReadOnlyList<object>> select)
    {
        var pick = StaticFunction.Require(select, nameof(select));
        if (argument is Player or ICard or GameContext or Majik.Core.Game.Game)
            throw new ArgumentException(
                "A filter's argument is the card's data, not a game object: read it from the SelectorView.", nameof(argument));
        return new CustomSelector(view => pick(view, argument));
    }

    // ---- #4584: the kinds read from a characteristics view (CR 613.6) ----

    /// <summary>True for a selector evaluated with <see cref="Select(EffectScope)"/>:
    /// one a continuous effect's definition may use.</summary>
    public virtual bool ReadsCharacteristicsView => false;

    internal bool CanProjectMana => this switch
    {
        SourceSelector source => source.Filter.CanProjectMana,
        AttachedToSelector attached => attached.Filter.CanProjectMana,
        ZoneSelector zone => zone.Filter.CanProjectMana,
        _ => false,
    };

    /// <summary>The objects this selector picks out of <paramref name="scope"/>'s
    /// view, in board order.</summary>
    /// <exception cref="NotSupportedException">A kind that reads the live game.</exception>
    public virtual IReadOnlyList<ObjectRef> Select(EffectScope scope) =>
        throw new NotSupportedException(
            $"{GetType().Name} reads the live game, not a characteristics view (CR 613.6): a continuous effect's definition cannot use it.");

    /// <summary>The object the effect comes from ("this creature"); nothing once
    /// that object is gone.</summary>
    public static Selector Source { get; } = new SourceSelector(ObjectFilter.Any);

    /// <summary><see cref="Source"/> while it matches <paramref name="filter"/>
    /// ("gets +2/+0 as long as it is attacking").</summary>
    public static Selector SourceMatching(ObjectFilter filter) => new SourceSelector(filter);

    /// <summary>The object the source is attached to ("enchanted creature",
    /// "equipped creature"); nothing while it is attached to none.</summary>
    public static Selector AttachedTo { get; } = new AttachedToSelector(ObjectFilter.Any);

    /// <summary><see cref="AttachedTo"/> while it matches <paramref name="filter"/>
    /// ("as long as enchanted creature is red").</summary>
    public static Selector AttachedToMatching(ObjectFilter filter) => new AttachedToSelector(filter);

    /// <summary>The permanents (objects on the battlefield, CR 109.2) that
    /// match <paramref name="filter"/>; all of them without one.</summary>
    public static Selector Permanents(ObjectFilter? filter = null) =>
        new ZoneSelector(ZoneType.Battlefield, filter ?? ObjectFilter.Any);

    /// <summary>The objects in <paramref name="zone"/>, any player's, that match
    /// <paramref name="filter"/> ("creature cards in graveyards").</summary>
    public static Selector CardsIn(ZoneType zone, ObjectFilter? filter = null) =>
        new ZoneSelector(zone, filter ?? ObjectFilter.Any);

    /// <summary>The spells on the stack, any player's, that match <paramref name="filter"/> (CR 112.1): each read as the spell
    /// it is there, not as its card.</summary>
    public static Selector Spells(ObjectFilter filter) => new SpellSelector(filter);

    /// <summary>The escape hatch for a view selector: a static function of the
    /// scope, with no captured state. Counted; it only falls.</summary>
    public static Selector CustomInView(Func<EffectScope, IReadOnlyList<ObjectRef>> select) =>
        new CustomViewSelector(StaticFunction.Require(select, nameof(select)));
}

/// <summary>A selector read from a characteristics view (#4584).</summary>
internal abstract record ViewSelector : Selector
{
    public sealed override bool ReadsCharacteristicsView => true;

    /// <summary>The characteristics the selector reads from the rows of the view: with every
    /// one of them the same on every row, it picks the same objects. An effect of the same
    /// sublayer that changes none of them cannot change what this selector picks, so
    /// <see cref="LayerEngine"/> need not try it (CR 613.8a). A selector that does not say
    /// which reads all of them.</summary>
    internal abstract CharacteristicSet Reads { get; }

    public abstract override IReadOnlyList<ObjectRef> Select(EffectScope scope);

    public sealed override IReadOnlyList<object> Select(SelectorView view) =>
        throw new NotSupportedException(
            $"{GetType().Name} reads a characteristics view, and the game has none of its own before its reads switch to the layer engine (structural step 6.10, #4592).");
}

internal sealed record SourceSelector(ObjectFilter Filter) : ViewSelector
{
    // Characteristic-defining abilities require the shared source selector.
    [DefinitionConstructor]
    private static SourceSelector FromDefinition(ObjectFilter filter) =>
        filter.Equals(ObjectFilter.Any) ? (SourceSelector)Source : new(filter);

    /// <summary>Whether <paramref name="obj"/> passes the filter; without one no row is read,
    /// so an effect of another object cannot depend on it (CR 613.8a).</summary>
    internal static bool Admits(ObjectFilter filter, EffectScope scope, BoardObject obj) =>
        filter is ObjectFilter.AnyObject || filter.MatchesCurrent(scope, obj, scope.View[obj.Ref]);

    internal override CharacteristicSet Reads => Filter.Reads;

    public override IReadOnlyList<ObjectRef> Select(EffectScope scope) =>
        scope.View.Board.Find(scope.Source) is { } obj && Admits(Filter, scope, obj)
            ? [scope.Source]
            : Array.Empty<ObjectRef>();
}

internal sealed record AttachedToSelector(ObjectFilter Filter) : ViewSelector
{
    /// <summary>What is attached to what is the board's, which no layer changes.</summary>
    internal override CharacteristicSet Reads => Filter.Reads;

    public override IReadOnlyList<ObjectRef> Select(EffectScope scope) =>
        scope.View.Board.Find(scope.Source)?.AttachedTo is { } host && scope.View.Board.Find(host) is { } obj
        && SourceSelector.Admits(Filter, scope, obj)
            ? [host]
            : Array.Empty<ObjectRef>();
}

internal enum GraveyardTargetScope { Any, Single, Across, Opponent, DefendingPlayer, TriggeringPlayer }

internal sealed record ZoneSelector(ZoneType Zone, ObjectFilter Filter) : ViewSelector
{
    [Definitions.Metadata.DefinitionConstructor]
    private static ZoneSelector FromDefinition(ObjectFilter filter, ZoneType zone = ZoneType.Battlefield,
        GraveyardTargetScope graveyard = GraveyardTargetScope.Any) => new(zone, filter) { Graveyard = graveyard };

    public GraveyardTargetScope Graveyard { get; init; }

    internal bool UsesGraveyardEventPlayer =>
        Graveyard is GraveyardTargetScope.DefendingPlayer or GraveyardTargetScope.TriggeringPlayer;

    /// <summary>Whether the cards must share a graveyard the player picks. "Your graveyard" is one by its filter, and a
    /// copy under another controller may keep targets that are now illegal (CR 707.10c, 115.7d).</summary>
    internal bool UsesOneGraveyard => Zone == ZoneType.Graveyard && Graveyard != GraveyardTargetScope.Across && !IsOwnedGraveyard;

    internal bool IsGraveyard => Zone == ZoneType.Graveyard && (IsOwnedGraveyard || IsCardDescription(Filter));

    internal bool IsOwnedGraveyard => Zone == ZoneType.Graveyard
        && Filter is ObjectFilter.And { A: ObjectFilter.OwnedByTheController, B: var described } && IsCardDescription(described);

    /// <summary>What a card in a graveyard can be described by as a target: its types, colours and mana value.</summary>
    private static bool IsCardDescription(ObjectFilter filter) => filter switch
    {
        ObjectFilter.AnyObject or ObjectFilter.HasColor or ObjectFilter.ColorsCounted or ObjectFilter.CardManaValue or ObjectFilter.HasName => true,
        ObjectFilter.Not(ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype) => true,
        ObjectFilter.And(var a, var b) => IsCardDescription(a) && IsCardDescription(b),
        ObjectFilter.Or(var a, var b) => IsCardDescription(a) && IsCardDescription(b),
        _ => IsCardNoun(filter),
    };

    internal static bool IsCardNoun(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.IsHistoricObject => true,
        ObjectFilter.And(var a, var b) => IsCardNoun(a) && IsCardNoun(b),
        ObjectFilter.Or(var a, var b) => IsCardNoun(a) && IsCardNoun(b),
        _ => false,
    };

    internal override CharacteristicSet Reads => Filter.Reads;

    // CR 108.2b, 704.5d: a token may still be in the zone while state-based actions are pending.
    internal bool IncludesGraveyardCard(EffectScope scope, int index) =>
        scope.View.Board.Objects[index] is { IsToken: false } card
        && SourceSelector.Admits(Filter, scope, card);

    public override IReadOnlyList<ObjectRef> Select(EffectScope scope)
    {
        List<ObjectRef>? picked = null;
        var view = scope.View;
        var objects = view.Board.Objects;
        var filter = Filter;
        // CR 611.3a: a condition on the source is the same for every recipient in this pass.
        if (filter is ObjectFilter.And(ObjectFilter.SourceMatches(var condition), var members))
        {
            if (view.Board.Find(scope.Source) is not { } source || !SourceSelector.Admits(condition, scope, source))
                return Array.Empty<ObjectRef>();
            filter = members;
        }
        if (filter.ReadsModified)
            scope = scope with { ModifiedByAttachment = ObjectFilter.IsModified.ModifiedHosts(view) };
        // Only the objects of the zone are looked at: a board is mostly libraries.
        foreach (var index in view.Board.IndexesIn(Zone))
        {
            var obj = objects[index];
            if (!filter.MatchesCurrent(scope, obj, view.Row(index))) continue;
            (picked ??= new List<ObjectRef>()).Add(obj.Ref);
        }
        return picked ?? (IReadOnlyList<ObjectRef>)Array.Empty<ObjectRef>();
    }
}

[DefinitionRuntimeOnly("An executable view callback.")]
internal sealed record CustomViewSelector(Func<EffectScope, IReadOnlyList<ObjectRef>> Pick) : ViewSelector
{
    /// <summary>A function may read anything.</summary>
    internal override CharacteristicSet Reads => CharacteristicSet.All;

    public override IReadOnlyList<ObjectRef> Select(EffectScope scope) => Pick(scope) ?? Array.Empty<ObjectRef>();
}

/// <summary>
/// The game as one player sees it when a selector is evaluated: the live
/// <see cref="GameContext"/> seen by <paramref name="Viewer"/> (the controller of
/// the spell or ability), and the X announced for the spell, for a "mana value X"
/// rider (CR 601.2b; null reads the X of the spell being cast now).
/// </summary>
public sealed record SelectorView(GameContext Game, Player Viewer, int? X = null)
{
    /// <summary>The game context seen by <see cref="Viewer"/>.</summary>
    public GameContext AsViewer => Game.AsSeenBy(Viewer);

    /// <summary>What the spell or ability comes from, as the target pipeline
    /// knows it (<see cref="TargetChooser.Source"/>): the spell's card, or the
    /// permanent an ability is of. Null where no source is known.</summary>
    public object? Source { get; init; }

    /// <summary>CR 113.7a, 602.2b — the object the ability is of, as named when it
    /// was activated or triggered (<see cref="TargetChooser.SourceObject"/>); null
    /// while none is named yet.</summary>
    public Cards.ObjectRef? SourceObject { get; init; }

    /// <summary>"This creature" as an object (CR 400.7): <see cref="SourceObject"/>,
    /// else what <see cref="SourceCard"/> is now.</summary>
    public Cards.ObjectRef? SourceRef => SourceObject ?? (SourceCard as Cards.Card)?.Ref;

    /// <summary>"That player" of the triggered ability whose targets these are:
    /// the player this firing's event named (CR 603.2, 603.3d,
    /// <see cref="Majik.Core.Abilities.TriggeredAbility.TriggeringPlayer"/>).
    /// Null for anything else.</summary>
    public Player? ThatPlayer { get; init; }

    /// <summary>The defending player of the triggered ability whose targets these are (CR 508.5, 802.2a,
    /// <see cref="Majik.Core.Abilities.TriggeredAbility.DefendingPlayer"/>). Null for anything else.</summary>
    internal Player? DefendingPlayer { get; init; }

    /// <summary>The spell's announced mana value captured by this firing (CR 202.3e, 601.2i).</summary>
    internal int? TriggeringSpellManaValue { get; init; }

    /// <summary>The card <see cref="Source"/> is or belongs to: the spell's
    /// card, or the permanent an ability is of ("this creature").</summary>
    public ICard? SourceCard => Source switch
    {
        ICard card => card,
        Majik.Core.Spells.ISpell spell => spell.Card,
        _ => null,
    };
}

internal sealed record DescribedSelector(string Description) : Selector
{
    [DefinitionDerived("The initializer reads the comparison from Description.")]
    internal AnnouncedXComparison? Comparison { get; } = AnnouncedXComparison.Read(Description);

    internal override bool ReadsAnnouncedX => Comparison.HasValue;

    public override IReadOnlyList<object> Select(SelectorView view) =>
        Comparison is { } bound
            ? bound.Restrict(TargetCandidateService.GatherCandidates(Description, view.AsViewer, view.Viewer), view.X)
            : TargetCandidateService.GatherCandidates(Description, view.AsViewer, view.Viewer, view.X);
}

/// <summary>CR 115.4, 608.2b: any damage target without the excluded current creature type.</summary>
internal sealed record DamageTargetExceptSelector(Cards.Types.CardSubtype Excluded) : Selector
{
    internal string Description => "any target that isn't a " + Cards.Types.SubtypeNames.Printed(Excluded);

    internal bool Matches(object target) => DamageTargeting.IsAnyTarget(target)
        && (target is not Permanent permanent || !CurrentCharacteristics.HasSubtype(permanent, Excluded));

    public override IReadOnlyList<object> Select(SelectorView view) =>
        [.. TargetCandidateService.GatherCandidates("any target", view.AsViewer, view.Viewer).Where(Matches)];
}

[DefinitionRuntimeOnly("Objects of a game that were already selected.")]
internal sealed record ObjectsSelector(IReadOnlyList<object> Fixed) : Selector
{
    public override IReadOnlyList<object> Select(SelectorView view) => Fixed;
}

// CR 603.3d, 608.2b. The firing identifies the player. Control and type are
// checked afresh for each target, including after a change of control.
internal sealed record TriggeringPlayerPermanentSelector(Cards.Types.CardType Type, Cards.Types.CardSubtype? Subtype = null) : Selector
{
    internal bool Matches(object candidate, Player? player) =>
        player is { HasLost: false } && candidate is Permanent { IsPresentOnBattlefield: true, HasLeftTheGame: false } permanent
        && ReferenceEquals(permanent.Controller, player)
        && CurrentCharacteristics.HasType(permanent, Type)
        && (Subtype is not { } subtype || CurrentCharacteristics.HasSubtype(permanent, subtype));

    public override IReadOnlyList<object> Select(SelectorView view) =>
        ControlledPermanents(view.ThatPlayer);

    internal IReadOnlyList<object> ControlledPermanents(Player? controller) =>
        controller is not { HasLost: false } player ? []
            : [.. player.Zones.Battlefield.GetCards().Where(card => Matches(card, player))];
}

// CR 508.5, 802.2a, 603.3d, 608.2b. The defending player is the firing's (the attack it triggered on), never the current
// combat of whoever chooses. Control and type are checked afresh for each target.
internal sealed record DefendingPlayerPermanentSelector(Cards.Types.CardType Type) : Selector
{
    internal bool Matches(object candidate, Player? defender) =>
        new TriggeringPlayerPermanentSelector(Type).Matches(candidate, defender);

    public override IReadOnlyList<object> Select(SelectorView view) =>
        view.DefendingPlayer is not { HasLost: false } defender ? []
            : [.. defender.Zones.Battlefield.GetCards().Where(card => Matches(card, defender))];
}

// CR 603.3d, 608.2b. The limit belongs to the firing. The permanent's
// characteristics are read again when a target is chosen or checked.
internal sealed record CastManaValuePermanentSelector(ObjectFilter Filter) : Selector
{
    public override IReadOnlyList<object> Select(SelectorView view)
    {
        if (view.TriggeringSpellManaValue is not { } limit || !view.Viewer.IsInGame) return [];
        var scope = Scope(view.Viewer, view.SourceCard, view.SourceObject);
        var candidates = new List<object>();
        foreach (var player in view.Game.AllPlayers)
            foreach (var card in player.Zones.Battlefield.CardsView)
                if (Matches(card, scope, limit)) candidates.Add(card);
        return candidates;
    }

    internal bool Matches(object candidate, TargetChooser chooser) =>
        chooser.TriggeringSpellManaValue is { } limit && chooser.Controller.IsInGame
        && Matches(candidate, Scope(chooser.Controller, chooser.Source, chooser.SourceObject), limit);

    private bool Matches(object candidate, Effects.LiveScope scope, int limit) =>
        candidate is Permanent { IsPresentOnBattlefield: true, HasLeftTheGame: false, Controller: { IsInGame: true } } permanent
        && Effects.LiveDefinition.Matches(Filter, scope, permanent)
        && permanent.GetEffectiveManaValue() <= limit;

    private static Effects.LiveScope Scope(Player controller, object? source, ObjectRef? incarnation) =>
        new(source as Permanent, controller, controller.Game?.Services.Effects) { TargetSource = incarnation };
}

[DefinitionRuntimeOnly("The particular live trigger firing.")]
internal sealed record DefendingPlayerSelector(Majik.Core.Abilities.TriggeredAbility Firing, ZoneType Zone) : Selector
{
    public override IReadOnlyList<object> Select(SelectorView view) => Firing.DefendingPlayer is not { } defender
        ? []
        : Zone == ZoneType.Graveyard
            ? defender.Zones.Graveyard.GetCards().Cast<object>().ToList()
            : defender.Zones.Battlefield.GetCards()
                .Where(static c => c is Permanent permanent && permanent.IsEffectivelyCreature())
                .Cast<object>()
                .ToList();
}

[DefinitionRuntimeOnly("An executable targeting callback.")]
internal sealed record CustomSelector(Func<SelectorView, IReadOnlyList<object>> Pick) : Selector
{
    public override IReadOnlyList<object> Select(SelectorView view) => Pick(view) ?? Array.Empty<object>();
}
