using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// Base card implementation.
/// Encapsulates card state and uses value objects.
/// </summary>
public partial class Card : ICard
{
    private ZoneType _zone;

    // CR 400.7 — everything that belongs to the object this card is now and
    // not to the card. Zone changes and the reorder of a revealed library
    // card (CR 701.20d) replace it through ObjectState.CarryOver.
    private ObjectState? _object;

    private protected ObjectState CurrentObject => _object ??= new ObjectState();
    internal PermanentState? ExistingPermanentState => _object?.Permanent;
    /// <summary>Whether nothing tells this object from a new one of its kind (<see cref="ObjectState.IsUnmarked"/>).</summary>
    internal bool HasUnmarkedObject => _object?.IsUnmarked != false && Intensity == 0 && DefaultChosenColor is null && !IsCardCopy;
    private CastStamps CastWrite => CurrentObject.Cast ??= new CastStamps();
    private SpellStamps SpellWrite => CurrentObject.Spell ??= new SpellStamps();
    private CastPermissions PermissionWrite => CurrentObject.Permissions ??= new CastPermissions();
    private ExileStatus ExileWrite => CurrentObject.Exile ??= new ExileStatus();

    /// <summary>The card's definition, when it was built from one
    /// (<see cref="Majik.Core.Definitions.DefinitionBuild.Build"/>): the shared immutable
    /// instance, never a copy. Null for a card an old route built; the old routes refuse a
    /// card that has one.</summary>
    public Majik.Core.Definitions.CardDefinition? Definition => PrintedBuild as Majik.Core.Definitions.CardDefinition;

    /// <summary>The immutable physical print on every construction route.</summary>
    public Majik.Core.Definitions.CardDefinition? PrintedDefinition
    {
        get => _legacyPrint ?? Definition;
        internal set => _legacyPrint = value;
    }
    private Majik.Core.Definitions.CardDefinition? _legacyPrint;

    internal sealed record DiscardCastPrices(ManaCost? Madness, MayhemAlternativeCost? Mayhem);
    internal DiscardCastPrices? PrintedDiscardCast { get; private set; }
    internal ManaCost? PrintedMadnessCost => PrintedDiscardCast?.Madness;
    internal MayhemAlternativeCost? PrintedMayhem => PrintedDiscardCast?.Mayhem;

    internal void SetPrintedMadness(ManaCost cost) => PrintedDiscardCast = new(cost, PrintedMayhem);
    internal void SetPrintedMayhem(ManaCost cost) => PrintedDiscardCast = new(PrintedMadnessCost, new MayhemAlternativeCost(cost));

    // CR 400.7, 702.187b: only this object remembers the discard that made it.
    private static readonly AbilityUseKey MayhemDiscard = new("Mayhem discard");
    internal bool WasDiscardedForMayhemOn(int turn) => TimesActivatedOnTurn(MayhemDiscard, turn) != 0;
    internal void NoteMayhemDiscard(int turn) => CurrentObject.NoteUsedOnTurn(MayhemDiscard, turn);

    internal Majik.Core.CardData.IPrintedCardBuild? PrintedBuild { get; set; }

    /// <summary>What the spell reads of its payment (CR 601.2h), for a card that a hand-written factory builds. A card
    /// with a definition says it there.</summary>
    internal Payments.PaymentPreference? PaymentWish { get; set; }

    /// <summary>CR 614.12 — what this object chose as it entered; null when it
    /// has chosen nothing.</summary>
    internal ChoiceSlots? ChoicesMade => _object?.Choices;

    /// <summary>CR 614.12 — where a choice made as this object enters is
    /// written.</summary>
    internal ChoiceSlots ChoicesToWrite => CurrentObject.Choices ??= new ChoiceSlots();

    internal List<HiddenZoneReveals.Grant>? Reveals => _object?.Reveals;
    internal List<HiddenZoneReveals.Grant> RevealsToWrite => CurrentObject.Reveals ??= [];

    /// <summary>CR 602.5b — how often this object's ability printed as
    /// <paramref name="ability"/> was activated on turn
    /// <paramref name="turn"/> (also a <see cref="CardData.TurnFlag"/> of the
    /// object).</summary>
    internal int TimesActivatedOnTurn(AbilityUseKey ability, int turn) =>
        _object?.TimesUsedOnTurn(ability, turn) ?? 0;

    internal void NoteActivatedOnTurn(AbilityUseKey ability, int turn) =>
        CurrentObject.NoteUsedOnTurn(ability, turn);

    /// <summary>The ledger of the object the card is now, kept by a trigger that
    /// is matched before its source moves and counted after (CR 603.10a).</summary>
    internal ObjectState TurnLedger => CurrentObject;

    /// <summary>CR 400.7k — the object this one was when its madness ability put
    /// it here, or null.</summary>
    internal ObjectRef? ReachedByMadnessFrom => _object?.ReachedByMadnessFrom;

    internal void NoteReachedByMadness(ObjectRef exiled) => CurrentObject.ReachedByMadnessFrom = exiled;

    /// <summary>CR 508.1k — this object was declared as an attacker on turn
    /// <paramref name="turn"/>. One put onto the battlefield attacking never
    /// attacked (CR 508.4), and a new object has not (CR 400.7).</summary>
    internal bool AttackedOnTurn(int turn) => _object?.AttackedOnTurn == turn;

    internal void NoteAttackedOnTurn(int turn) => CurrentObject.AttackedOnTurn = turn;

    internal TargetingTurn? TargetsOnTurn(int turn) =>
        _object?.Targeted is { } targeting && targeting.Turn == turn ? targeting : null;

    internal void NoteTargetedOnTurn(int turn, Guid actor)
    {
        var targeting = TargetsOnTurn(turn);
        if (targeting is null) CurrentObject.Targeted = new(turn, [actor]);
        else if (!targeting.Actors.Contains(actor)) CurrentObject.Targeted = targeting with { Actors = targeting.Actors.Add(actor) };
    }

    /// <summary>CR 122.1 — this card is in exile with a void counter on it
    /// (Dauthi Voidwalker).</summary>
    internal bool HasVoidCounter => _object?.Exile?.VoidCounter ?? false;

    /// <summary>Put a void counter on this card, which is in exile.</summary>
    internal void PutVoidCounter() => ExileWrite.VoidCounter = true;

    /// <summary>The color this card has chosen when no player was asked; null
    /// for a card with no "as this enters, choose a color"
    /// (<see cref="CardData.ColorChoice"/>). Printed data, not the
    /// object's.</summary>
    internal ManaColor? DefaultChosenColor { get; set; }

    /// <summary>CR 400.7d — how this object was cast. Read only; an ability or
    /// effect that can ask after the object has gone reads it from an
    /// <see cref="IObjectView"/>.</summary>
    internal CastStamps CastOfThisObject => _object?.Cast ?? new CastStamps();

    internal Guid? CasterSeatId => _object?.Cast?.CasterSeatId;

    // CR 601.2i, 400.7d. The cast belongs to the object and survives as it resolves into a permanent.
    internal void StampCast(Guid casterSeatId, bool duringOwnMainPhase)
    {
        var cast = CastWrite;
        cast.WasCast = true;
        cast.CasterSeatId = casterSeatId;
        cast.WasCastDuringOwnMainPhase = duringOwnMainPhase;
    }

    // CR 109.5, 400.7, 601.2i. Read the cast of this stack object for its resolving controller.
    internal bool WasCastInOwnMainBy(ObjectRef? spell, Player controller) =>
        Zone == ZoneType.Stack && spell == Ref
        && _object?.Cast is { WasCastDuringOwnMainPhase: true, CasterSeatId: { } caster }
        && caster == controller.Id;

    internal void SetPermanentGiftRecipient(Guid recipient) => CastWrite.PermanentGiftRecipientId = recipient;

    // CR 400.7d, 608.2h. The choice belongs to the named permanent, including after a later reentry.
    internal Guid? PermanentGiftRecipientOn(ObjectRef? reference) =>
        reference is not { } named || named.CardId != Ref.CardId ? null
        : named == Ref ? _object?.Cast?.PermanentGiftRecipientId
        : Memory?.Of(named) is IObjectView departed ? departed.Cast.PermanentGiftRecipientId : null;

    /// <summary>The last known information of this card's game
    /// (<see cref="Players.Player.Memory"/>); null for a card nobody owns.</summary>
    internal LastKnownStore? Memory => (Owner ?? Controller)?.Memory;

    private ExileLinks? Links => (Owner ?? Controller)?.ExileLinks;

    /// <summary>
    /// CR 607.2a / 608.2h: the object of this card that a resolution about
    /// <paramref name="named"/> means by it ("exiled with this", damage dealt by
    /// this). A reference to no object of this card means the permanent it is, or
    /// the one that left the battlefield last.
    /// </summary>
    internal ObjectRef ObjectMeant(ObjectRef? named)
    {
        if (named is { } reference && reference.CardId == Ref.CardId) return reference;
        return Zone == ZoneType.Battlefield ? Ref : Memory?.LatestPermanent(Ref.CardId)?.Ref ?? Ref;
    }

    /// <summary>The cards exiled with <paramref name="self"/>, an object of
    /// this card, that are still there.</summary>
    internal IReadOnlyList<ICard> ExiledBy(ObjectRef self, bool imprintedOnly = false, Layers.Timestamp? copyEffect = null) =>
        Links?.Of(self, imprintedOnly, copyEffect) ?? System.Array.Empty<ICard>();

    internal bool HasAnyExileLink(ObjectRef self) => Links?.Any(self) == true;

    internal bool HasCardsExiledBy(ObjectRef self, Layers.Timestamp copyEffect) =>
        Links?.HasCards(self, copyEffect) == true;

    /// <summary>CR 607.2a — <paramref name="self"/>, an object of this card,
    /// exiled <paramref name="exiled"/>.</summary>
    internal void RecordExiledBy(ObjectRef self, ICard exiled, bool imprinted = false, Layers.Timestamp copyEffect = default,
        bool looksFollowControl = false)
    {
        var links = Links ?? throw new System.InvalidOperationException(
            $"{Name} has no owner, so it is in no game that could remember what it exiled.");
        links.Add(self, exiled, imprinted, copyEffect, looksFollowControl);
        // A static ability may read the card (CR 607.2a), and the move to exile came first.
        InvalidateCharacteristics();
    }

    /// <summary>CR 702.75a — this permanent changed controller: the new controller may look at the cards it
    /// exiled face down with hideaway.</summary>
    internal void ControllerMayLookAtItsHiddenCards(Player controller) => Links?.ControlChanged(Ref, controller);

    /// <summary>Take <paramref name="exiled"/> off what <paramref name="self"/>
    /// has exiled.</summary>
    internal void ForgetExiledBy(ObjectRef self, ICard exiled, Layers.Timestamp copyEffect = default)
    {
        Links?.Remove(self, exiled, copyEffect);
        InvalidateCharacteristics();
    }

    private void InvalidateCharacteristics() =>
        ((this as Permanent)?.ActiveEffects ?? Owner?.Game?.Services.Effects)?.BumpGeneration();

    private void BecomeNewObject(ZoneType from, ZoneType to)
    {
        _object = _object is { } old ? ObjectState.CarryOver(old, from, to, this as Permanent) : null;
    }

    /// <summary>CR 701.20d–e. A reordered reveal or look ends the whole object, including all
    /// its sight grants. It never entered another zone, so there is no move, entry stamp or trigger.</summary>
    internal void ReorderRevealedLibraryCard()
    {
        ZoneChangeCount++;
        BecomeNewObject(ZoneType.Library, ZoneType.Library);
        ((this as Permanent)?.ActiveEffects ?? Owner?.Game?.Services.Effects)?.BumpGeneration();
    }

    /// <summary>CR 603.10a / 608.2h — keep the object that has just left the
    /// battlefield or the stack, or was exiled from a graveyard for its copiable values, under its own <see cref="ObjectRef"/>.</summary>
    private void Remember(ObjectRef departed, ZoneType from, ZoneType to, PermanentState? status, CastStamps? cast,
        ChoiceSlots? choices, Effects.CopyEffects.Snapshot? copiable, ObjectNames names, Effects.DamageKeywords damageKeywords,
        Effects.DamageSourceCharacteristics? damageCharacteristics, StackPowerSnapshot? castSpell)
    {
        if ((from is not (ZoneType.Battlefield or ZoneType.Stack) && copiable is null) || Memory is not { } memory) return;
        if (status?.PhaseOutSnapshot is { } phased)
        {
            // CR 610.3, 702.26n. A resolving ability may have exiled cards with the
            // source after it phased out. Return the live object's holds.
            phased.Status.ReturnsOnDeparture = status.ReturnsOnDeparture;
            memory.Record(phased.WithDestination(to));
            return;
        }
        memory.Record(new ObjectSnapshot(departed, this, from, to, status, cast?.Copy(), choices?.Copy(),
            Controller, copiable, names, damageKeywords, damageCharacteristics, castSpell));
    }
    private Player? _controller;
    private readonly List<CardType> _cardTypes = new();
    private readonly List<CardSupertype> _supertypes = new();
    private readonly List<CardSubtype> _subtypes = new();
    private readonly List<IAbility> _abilities = new();
    private readonly List<ZoneType> _restrictedCastZones = new();

    // CR 601.3 — a SELF-imposed cast-timing restriction baked onto the card
    // ("Cast this spell only before the combat damage step." — Berserk). The
    // predicate returns true when the card MAY be cast during the supplied live
    // step (GameContext.CurrentPhase). Null for the overwhelming majority of
    // cards (no self timing restriction); populated only by named-card factories
    // that print one. Distinct from the OPPONENT-imposed static cast
    // restrictions in CastingRestrictions (Meddling Mage / Teferi) — those are
    // keyed by player/name; this one is keyed by the card itself + the live
    // step. Definition data — set once at construction, never mutated — so the
    // simulation copy-ctor shares it by reference.
    private Func<StepStateType, bool>? _castTimingRestriction;

    // CR 604.3 — off-battlefield characteristic-defining ability. Null for the
    // overwhelming majority of cards; populated only by named-card factories
    // whose CDA grants extra types / a body ONLY while the card is not on the
    // battlefield (e.g. Grist, the Hunger Tide). Kept null-by-default so the
    // hot HasType / HasSubtype path is unaffected for normal cards. These are
    // definition data — set once at construction, never mutated afterwards —
    // so the simulation copy-ctor shares them by reference.
    private HashSet<CardType>? _offBattlefieldTypes;
    private HashSet<CardSubtype>? _offBattlefieldSubtypes;

    // PLAN 08 — per-game deterministic id (portal's `cardId`). Reseeded from
    // the ambient DeterministicIdSource when a game scope is installed; falls
    // back to Guid.NewGuid() for scope-less direct construction (unit tests).
    public Guid InstanceId { get; private set; }
    /// <summary>The card's name. While the card is a spell cast as one of
    /// its faces (a split card's half, a fused split card, an adventure), the
    /// face's name (CR 709.3a, 716.3b); a transforming card has the name of
    /// the face that is up (CR 712.6c-d, <see cref="UpBackFace"/>); a split
    /// card elsewhere has both halves' names, "Wear // Tear"
    /// (CR 709.4a); otherwise <see cref="PrintedName"/>.</summary>
    internal IReadOnlyList<CardType> TypesForPrintInspection => _cardTypes;
    internal IReadOnlyList<CardSubtype> SubtypesForPrintInspection => _subtypes;
    internal IReadOnlyList<CardSupertype> SupertypesForPrintInspection => _supertypes;
    internal string ManaCostForPrintInspection => _printedManaCost;
    internal int ManaValueForPrintInspection => (_splitCombinedCost?.Value ?? _printedManaCostValue).TotalValue;

    internal Definitions.SelectedFaces? SelectedPrint => HasFaceDownCastFace || ShowsFaceDown ? null : Definitions.SelectedFaces.Multi(this);
    public string Name => ShowsFaceDown ? ManifestedCreature.FaceDownName : SelectedPrint is { } faces ? faces.ActiveNames.Display
        : FaceBeingCast?.Name ?? TransformingFaceName ?? SplitSpec?.Name ?? PrintedName;

    /// <summary>The name this card object was built with, whatever face it is
    /// being cast as: the key for card data and definition lookups. A split
    /// card is built as its left half ("Fire" for Fire // Ice).</summary>
    public string PrintedName { get; }

    /// <summary>The mana cost. While cast as a face, the face's (CR 709.3a,
    /// 716.3b); off the stack, a split card's is both halves' combined
    /// (CR 709.4b); back face up, one carrying only the front face's mana
    /// value (CR 712.6d); otherwise the printed cost.</summary>
    public string ManaCost => ShowsFaceDown ? string.Empty : SelectedPrint?.Cost ?? FaceBeingCast?.ManaCostText ?? BackFaceUpCost?.Text ?? _splitCombinedCost?.Text ?? _printedManaCost;

    /// <summary>The mana cost as a client shows it. Off the stack a split card
    /// shows both halves' costs, "{1}{R} // {W}" (CR 709.4a); the cost the
    /// rules use (<see cref="ManaCost"/>) is their total (CR 709.4b).</summary>
    public string DisplayManaCost => SelectedPrint is { } selected ? selected.DisplayCost :
        FaceBeingCast is null && UpBackFace is not null ? "" // a back face prints no mana cost
        : FaceBeingCast is null && SplitSpec is { } split
            ? $"{split.Left.Cost.ToBraceString()} // {split.Right.Cost.ToBraceString()}"
            : ManaCost;

    private string _printedManaCost;
    private ValueObjects.ManaCost _printedManaCostValue;

    // CR 709.3a / 709.4d / 716.3b — the face this card is being cast as, set
    // by SpellCastFlow when the cast begins; part of the spell, so it is gone
    // when the card leaves the stack. Null for every other card.
    private SpellFace? FaceBeingCast
    {
        get => _projectedFace is { ProjectsCastFace: true } projection ? projection.Face : _object?.Spell?.CastFace;
        set
        {
            if (value is not null || _object?.Spell is not null) SpellWrite.CastFace = value;
        }
    }

    // CR 709.4b — a split card's combined mana cost, for every zone but the
    // stack (where the half cast has only its own). Set once at build time
    // (SetSplitCard); null for every other card.
    private (string Text, ValueObjects.ManaCost Value)? _splitCombinedCost;

    /// <summary>The split card this card is (CR 709), when it was built as one;
    /// see <see cref="SetSplitCard"/>.</summary>
    public Majik.Core.Game.SplitCardSpec? SplitSpec { get; private set; }

    /// <summary>
    /// CR 709.4b — mark this card as the split card <paramref name="spec"/>:
    /// off the stack its mana cost (and so its mana value and colours) is both
    /// halves' combined. Its name is both halves' (CR 709.4a); <see cref="PrintedName"/> stays the
    /// name it was built with, the key for data lookups.
    /// </summary>
    public void SetSplitCard(Majik.Core.Game.SplitCardSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        SplitSpec = spec;
        var combined = spec.FusedCost;
        _splitCombinedCost = (combined.ToBraceString(), combined);
    }

    /// <summary>
    /// The face this card is being cast as (CR 709.3a, 709.4d, 716.3b), or
    /// null. While set, <see cref="Name"/>, <see cref="ManaCost"/>,
    /// <see cref="ManaCostValue"/>, <see cref="CardTypes"/>,
    /// <see cref="Subtypes"/>, <see cref="Supertypes"/> and the colours
    /// (<see cref="CardColors.GetColors"/>) are the face's only.
    /// </summary>
    public SpellFace? CastFace => FaceBeingCast;

    /// <summary>Begin a cast of this card as <paramref name="face"/> (null:
    /// its printed self). Cleared when the card leaves the stack.</summary>
    internal void SetCastFace(SpellFace? face) => FaceBeingCast = face;

    /// <summary>
    /// Read this card as <paramref name="face"/> until the returned scope is
    /// disposed (the previous face is restored): lets a cost or legality
    /// check see the spell a cast option would put on the stack (CR 601.2f
    /// applies cost changes to that spell).
    /// </summary>
    [NotCopied(CopyRule.Transient, "A synchronous calculation's view of the proposed face or colors.")]
    private FaceScope? _projectedFace;

    internal bool HasFaceDownCastFace => ReferenceEquals(CastFace, SpellFace.FaceDown);

    internal bool HasFaceDownState => _object?.Permanent?.IsFaceDown == true;

    /// <summary>CR 708.2, 708.2a: a face-down permanent is a creature with no name, mana cost, colour, subtypes or
    /// supertypes, whatever the card it is. Its own values are the <c>ForPrintInspection</c> ones.</summary>
    internal bool ShowsFaceDown => _zone == ZoneType.Battlefield && HasFaceDownState;

    private static readonly IReadOnlyList<CardType> FaceDownTypes = System.Array.AsReadOnly(new[] { CardType.Creature });

    public IDisposable ReadAsFace(SpellFace? face) => ProjectFace(face, IsInspectingExiledFaceForPlay);

    // Rule 406.3a: judge the face that will be played while retaining the
    // face-down exile record for viewers and for the eventual zone move.
    internal IDisposable ReadExiledFaceForPlay() => ProjectFace(null, inspectExiledFace: true, projectsCastFace: false);

    internal bool IsInspectingExiledFaceForPlay => _projectedFace?.InspectExiledFace == true;

    internal bool IsProjectingCastFace => _projectedFace?.ProjectsCastFace == true;

    private IDisposable ProjectFace(SpellFace? face, bool inspectExiledFace, bool projectsCastFace = true)
    {
        var scope = new FaceScope(this, face, inspectExiledFace, projectsCastFace, _projectedFace);
        _projectedFace = scope;
        return scope;
    }

    internal IReadOnlySet<ManaColor>? ProjectedColors => _projectedFace?.Colors;

    // Forecast a color change with the same scoped reads used for a proposed cast face.
    internal IDisposable ReadAsColors(IReadOnlySet<ManaColor> colors)
    {
        var scope = new ColorScope(this, colors, _projectedFace);
        _projectedFace = scope;
        return scope;
    }

    private sealed class ColorScope(Card card, IReadOnlySet<ManaColor> colors, FaceScope? previous)
        : FaceScope(card, previous?.Face, previous?.InspectExiledFace == true, previous?.ProjectsCastFace == true, previous)
    {
        public override IReadOnlySet<ManaColor> Colors => colors;
    }

    private class FaceScope(Card card, SpellFace? face, bool inspectExiledFace, bool projectsCastFace, FaceScope? previous) : IDisposable
    {
        private readonly ContinuousEffectsService.ReadCaches? _caches =
            ((card as Permanent)?.ActiveEffects ?? card.Owner?.Game?.Services.Effects)?.IsolateReadCaches();
        private bool _done;
        public SpellFace? Face { get; } = face;
        public bool InspectExiledFace { get; } = inspectExiledFace;
        public bool ProjectsCastFace { get; } = projectsCastFace;
        public virtual IReadOnlySet<ManaColor>? Colors => previous?.Colors;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            card._projectedFace = previous;
            _caches?.Dispose();
        }
    }

    /// <summary>
    /// See <see cref="ICard.IsVanillaShell"/>. Stamped by
    /// <see cref="Majik.Core.CardData.ScryfallCardFactory.Create"/> after
    /// the binder chain runs, when the card carries printed oracle text
    /// but the engine produced no abilities to enforce it. Mutated through
    /// <see cref="MarkAsVanillaShell"/> so the factory has a public seam
    /// without exposing the setter for general use.
    /// </summary>
    public bool IsVanillaShell { get; private set; }

    /// <summary>
    /// Flip this card to the vanilla-shell state. Called by
    /// <see cref="Majik.Core.CardData.ScryfallCardFactory.Create"/> once it
    /// has run the full binder chain and observed that no abilities were
    /// attached for a card whose oracle text demanded them. Idempotent;
    /// re-flipping is a no-op.
    /// </summary>
    public void MarkAsVanillaShell()
    {
        IsVanillaShell = true;
    }
    
    /// <summary>
    /// The mana cost as a value object.
    /// </summary>
    public ValueObjects.ManaCost ManaCostValue => ShowsFaceDown ? ValueObjects.ManaCost.Zero : SelectedPrint is { } selected ? ValueObjects.ManaCost.Parse(IsCopyOfABackFace(selected) ? "" : selected.ManaValueBasis) :
        FaceBeingCast?.ManaCost ?? BackFaceUpCost?.Value ?? _splitCombinedCost?.Value ?? _printedManaCostValue;

    // CR 202.3b, 712.6d — a double-faced token with its back face up is a copy of a back face:
    // mana value 0, though a transforming card counts its front face's cost.
    private bool IsCopyOfABackFace(Definitions.SelectedFaces selected) =>
        this is Permanent { IsToken: true }
        && selected is { Selection: Definitions.FaceSelection.Back, Definition.Layout: Definitions.Layout.Transform };

    // Cached AsReadOnly wrappers — ReadOnlyCollection is a LIVE view over the
    // backing list (later mutations remain visible through it), but each
    // AsReadOnly() call allocates a fresh wrapper. These properties are read
    // on per-iteration bot-search paths (ability scans, type checks), so the
    // wrapper is created once per card and reused. Behaviour is identical.
    [NotCopied(CopyRule.Remade, "A lazy view of this card's own types.", ReadBy = "PrintedCardTypes")]
    private System.Collections.ObjectModel.ReadOnlyCollection<CardType>? _cardTypesView;
    [NotCopied(CopyRule.Remade, "A lazy view of this card's own supertypes.", ReadBy = nameof(Supertypes))]
    private System.Collections.ObjectModel.ReadOnlyCollection<CardSupertype>? _supertypesView;
    [NotCopied(CopyRule.Remade, "A lazy view of this card's own subtypes.", ReadBy = "PrintedSubtypes")]
    private System.Collections.ObjectModel.ReadOnlyCollection<CardSubtype>? _subtypesView;

    /// <summary>
    /// The card types (cards can have multiple types).
    /// </summary>
    public IReadOnlyList<CardType> CardTypes => ShowsFaceDown ? FaceDownTypes : SelectedPrint is { } print ? print.TypeLine.SelectMany(p => p.Types).Distinct().ToArray() : FaceBeingCast?.CardTypes ?? UpBackFace?.Types ?? EffectiveCardTypes();

    /// <summary>
    /// The card supertypes.
    /// </summary>
    public IReadOnlyList<CardSupertype> Supertypes => ShowsFaceDown ? Array.Empty<CardSupertype>() : SelectedPrint is { } print ? print.TypeLine.SelectMany(p => p.Supertypes).Distinct().ToArray() : FaceBeingCast != null ? Array.Empty<CardSupertype>() : UpBackFace?.Supertypes ?? (_supertypesView ??= _supertypes.AsReadOnly());

    /// <summary>
    /// The card subtypes.
    /// </summary>
    public IReadOnlyList<CardSubtype> Subtypes => ShowsFaceDown ? Array.Empty<CardSubtype>() : SelectedPrint is { } print ? print.TypeLine.SelectMany(p => p.Subtypes).Distinct().ToArray() : FaceBeingCast?.Subtypes ?? UpBackFace?.Subtypes ?? EffectiveSubtypes();
    
    public Player? Owner { get; internal set; }

    public Player? Controller
    {
        get => _controller;
        internal set => TakeControl(value);
    }

    /// <summary>
    /// The one place a card's controller changes (CR 110.2). A permanent that
    /// is on the battlefield also goes to its new controller's
    /// <see cref="Zones.ZoneManager.Battlefield"/>, so that list is always the
    /// answer to "the permanents this player controls" (CR 109.5, 508.1a). A
    /// card on its way into a zone is not changing control on the battlefield:
    /// no battlefield list holds it yet.
    /// </summary>
    private void TakeControl(Player? controller)
    {
        var previous = _controller;
        // CR 800.4b — an object that would change to the control of a player
        // who has left the game does not.
        if (controller is { HasLost: true } && Zone == ZoneType.Battlefield
            && !ReferenceEquals(previous, controller))
        {
            return;
        }
        // CR 613.1b, 702.131d. Rebinding a static ability temporarily removes
        // its old effect. Only the fully rebound board can grant the blessing.
        using var change = !ReferenceEquals(previous, controller) && Zone == ZoneType.Battlefield
            ? Primitives.Fx.ChangeTogether(this) : null;
        _controller = controller;
        FinishControl(previous, handedOver: false);
    }

    internal Player? StageBattlefieldControl(Player controller)
    {
        var previous = _controller;
        if (previous is null || controller.HasLost || ReferenceEquals(previous, controller)) return null;
        _controller = controller;
        return previous;
    }

    internal void FinishControl(Player? previous, bool handedOver)
    {
        var controller = _controller;
        if (!ReferenceEquals(previous, controller))
        {
            if (previous is not null && controller is not null
                && this is Permanent permanent && HeldBy is Zones.Zone { Type: ZoneType.Battlefield } held)
            {
                permanent.ChangedControlOnBattlefield(held, previous, controller, handedOver);
            }
            // CR 108.4 — registrations that read the controller are redone.
            _battlefieldRegistrations?.OnControllerChanged(this);
        }
        // CR 613 — control-scoped lords/anthems ("creatures you control")
        // re-evaluate when control changes; invalidate the shared cache.
        if (this is Permanent { ActiveEffects: { } effects } p)
        {
            effects.BumpGeneration();
            if (!ReferenceEquals(previous, controller))
            {
                effects.NoteControlChange(p);
                effects.SyncSelfAbilityGrants(p);
                effects.EndFailedDurations();
            }
        }
    }

    /// <summary>
    /// #4148 — simulation pass 2d: this copy gets its own abilities (and the
    /// costs, effects and closures inside them), bound to the copy's cards
    /// and players, so paying a cost or resolving an effect in a simulated
    /// game acts on the simulated game only. Every field of the copy, at every
    /// level of the card hierarchy and in every factory's card subclass, is
    /// rebound (<see cref="Majik.Core.Simulation.SimRebinder"/>): the copy
    /// constructors share definition objects and ability lists' contents with
    /// the live card, and a field added later is covered without being listed.
    /// Fields are set directly (no <see cref="AddAbility"/> side effects).
    /// </summary>
    internal void RebindBehaviour(Majik.Core.Simulation.SimRebinder rebinder)
    {
        _pendingBehaviour = null;
        foreach (var f in Majik.Core.Simulation.SimRebinder.Fields(GetType()))
        {
            var v = f.GetValue(this);
            if (v is null) continue;
            var r = rebinder.Rebind(v);
            if (!ReferenceEquals(r, v) || f.FieldType.IsValueType) f.SetValue(this, r);
        }
    }

    /// <summary>
    /// #4148 — a copied card in a library gets its own behaviour when it is
    /// first needed rather than when the game is copied: most of a copy's
    /// cards are in libraries, and a simulation draws few of them. Until then
    /// its behaviour fields still hold the live card's objects, so it is bound
    /// before anything can reach them: when it leaves the library
    /// (<see cref="Zone"/>), when its abilities are read or changed
    /// (<see cref="Abilities"/>, <see cref="AddAbility"/>,
    /// <see cref="RemoveAbility"/>), and before it is copied again
    /// (<see cref="Majik.Core.Simulation.GameStateCloner"/>). The rebinder is
    /// the copy's own, so the card is bound exactly as it would have been.
    /// </summary>
    [NotCopied(CopyRule.Transient, "A library card materializes its behavior before the next copy (#4148).")]
    private Majik.Core.Simulation.SimRebinder? _pendingBehaviour;

    /// <summary>Bind this copy's behaviour later (#4148; see <see cref="_pendingBehaviour"/>).</summary>
    internal void RebindBehaviourWhenNeeded(Majik.Core.Simulation.SimRebinder rebinder) => _pendingBehaviour = rebinder;

    /// <summary>Bind this copy's behaviour now if it was deferred (#4148).</summary>
    internal void MaterializeBehaviour()
    {
        if (_pendingBehaviour is not { } rebinder) return;
        // RelinkReferences already gave this copy its own grants. A look or reveal
        // may also have started here before the first read of the card's abilities.
        // Its live scope must still be able to identify and dispose those grants.
        var grants = Reveals;
        RebindBehaviour(rebinder);
        if (grants is not null) CurrentObject.Reveals = grants;
    }

    /// <summary>
    /// Simulation pass-2c: re-link reference fields (Owner, Controller, and
    /// runtime cast-grant caster pointers) through the remap tables produced by
    /// <see cref="GameStateCloner"/>. Called on every cloned card after all cards
    /// have been cloned into zones so both maps are fully populated. Overridden
    /// by <see cref="Permanent"/> to also re-link attachment references.
    /// </summary>
    internal virtual void RelinkReferences(
        Card src,
        IReadOnlyDictionary<Guid, ICard> cards,
        IReadOnlyDictionary<Player, Player> players)
    {
        if (src.Owner is { } o && players.TryGetValue(o, out var co))
            Owner = co;
        if (src.Controller is { } c && players.TryGetValue(c, out var cc))
            Controller = cc;   // internal setter — ActiveEffects is null on clones, so no cache bump

        // CR 701.20. A fork has its own grants naming its own seats.
        if (src.Reveals is { Count: > 0 } grants)
            lock (grants)
                foreach (var grant in grants)
                    if (grant.Live(src)) RevealsToWrite.Add(grant.ForCopy(players));

        // CR 406.3 — who may look at a face-down exiled card, as cloned players.
        if (src.Lookers.Length > 0)
            ExileWrite.FaceDownLookers = System.Array.ConvertAll(src.Lookers,
                p => players.TryGetValue(p, out var cp) ? cp : p);

        // CR 614.12 — a chosen player, as the cloned player.
        if (src.ChoicesMade?.Player is { } chosen && players.TryGetValue(chosen, out var cloned))
            ChoicesToWrite.Player = cloned;

        // Relink the exile-cast, land-play and non-owner graveyard-cast grants:
        // the copy-ctor copies each whole grant, naming the original player, so
        // only the player is remapped (ReferenceEquals checks then succeed
        // against the cloned player). Calling a Grant method again would reset
        // any member that method does not take (#4666).
        if (src.RuntimeExileCastAllowedCaster is { } exA && players.TryGetValue(exA, out var cExA))
            RuntimeExileCastAllowedCaster = cExA;

        if (src.RuntimeExileLandPlayAllowedPlayer is { } lpA && players.TryGetValue(lpA, out var cLpA))
            RuntimeExileLandPlayAllowedPlayer = cLpA;

        if (src.RuntimeGraveyardNonOwnerCastAllowedCaster is { } gyA && players.TryGetValue(gyA, out var cGyA))
            RuntimeGraveyardNonOwnerCastAllowedCaster = cGyA;

        if (src._object?.Spell?.CastPowerCaster is { } castPowerCaster)
            SpellWrite.CastPowerCaster = players.GetValueOrDefault(castPowerCaster);
    }

    internal void TrackCastSpellPower(Player caster) => SpellWrite.CastPowerCaster = caster;

    // CR 601.2i: a committed spell can need its live keywords when it is shown on the stack.
    internal bool HasCommittedKeywordGrant => _object?.Spell?.HasCommittedKeywordGrant == true;

    internal void NoteCommittedKeywordGrant() => SpellWrite.HasCommittedKeywordGrant = true;

    /// <summary>The colors an effect gave the spell this card is now (CR 105.3). They belong to that object, so they are
    /// there until its card leaves the stack, also once the spell has been countered, and never after (CR 400.7).</summary>
    internal IReadOnlySet<ManaColor>? ChangedSpellColors =>
        _zone == ZoneType.Stack ? _object?.Spell?.ChangedColors : null;

    internal void NoteSpellColors(ImmutableHashSet<ManaColor>? colors) => SpellWrite.ChangedColors = colors;

    // Capture before any member of the move changes zones or turns a face up (CR 608.2h).
    internal sealed record StackPowerSnapshot(int? Power, ImmutableHashSet<ManaColor> Colors);

    internal StackPowerSnapshot? CaptureStackPower() => _object?.Spell?.CastPowerCaster is { } caster
        ? new((this as Permanent)?.PowerAsSpell(caster), CurrentCharacteristics.Colors(this).ToImmutableHashSet()) : null;

    /// <summary>
    /// CR 406.3 — this card is in exile face down (Bomat Courier, Vivien,
    /// Champion of the Wilds −2, Necropotence). Set by the exiling effect via
    /// <see cref="Majik.Core.Services.ZoneService.ExileFaceDown"/>; gone when
    /// the card leaves exile (CR 400.7: a new object, face up in its new zone).
    /// </summary>
    public bool IsExiledFaceDown => _object?.Exile?.ExiledFaceDown == true && _zone == ZoneType.Exile;

    private Player[] Lookers => _object?.Exile?.FaceDownLookers ?? System.Array.Empty<Player>();

    /// <summary>CR 406.3 — the players an effect allows to look at this
    /// face-down exiled card (Vivien's controller, who may cast it). Empty for
    /// "you can't look at it" (Bomat Courier) and when face up.</summary>
    public IReadOnlyList<Player> FaceDownExileLookers => IsExiledFaceDown ? Lookers : System.Array.Empty<Player>();

    /// <summary>CR 406.3 — may <paramref name="viewer"/> see this card's face?
    /// True for a face-up card, for an allowed looker, and for the null
    /// (all-revealed spectator/debug) viewer.</summary>
    public bool MayLookAtFaceDownExile(Player? viewer) =>
        !IsExiledFaceDown || viewer is null || System.Array.IndexOf(Lookers, viewer) >= 0;

    /// <summary>
    /// CR 708.2 / 708.5 / 406.3 — the id this face-down object is known by to a
    /// player who may not look at it; null for a face-up card. A card keeps
    /// <see cref="InstanceId"/> in every zone, so showing that id would say
    /// which card this is. The id here is made as the object turns face down
    /// and lasts as long as it stays face down (a face-down spell and the
    /// permanent it becomes share it). Only for the views players are given;
    /// the rules go by <see cref="InstanceId"/>.
    /// </summary>
    internal Guid? FaceDownId =>
        IsExiledFaceDown && !HasFaceDownCastFace ? _object!.Exile!.FaceDownId : _object?.Permanent?.FaceDownId;

    /// <summary>CR 406.3, 702.75a — <paramref name="viewer"/> may look at this card from now on, for as long as it
    /// stays face down in exile. A no-op for a card that is not.</summary>
    internal void GrantFaceDownLook(Player viewer)
    {
        if (!IsExiledFaceDown || System.Array.IndexOf(Lookers, viewer) >= 0) return;
        ExileWrite.FaceDownLookers = [.. Lookers, viewer];
    }

    /// <summary>Stamp the face-down state on a card just put into exile.</summary>
    internal void MarkExiledFaceDown(IEnumerable<Player> mayLook)
    {
        ExileWrite.ExiledFaceDown = true;
        ExileWrite.FaceDownId ??= Majik.Core.Game.DeterministicIdScope.NewId();
        ExileWrite.FaceDownLookers = mayLook.Distinct().ToArray();
    }

    /// <summary>
    /// CR 400.7, 701.20d — this card's incarnation. It advances on a zone change
    /// and when a revealed library card is reordered. An object that
    /// moves from one zone to another becomes a new object with no memory of
    /// its previous existence, so a spell or ability that captured the count
    /// when it targeted the card can tell that a card back in the same zone
    /// (flickered) is no longer its target. Only compared, never shown.
    /// </summary>
    public int ZoneChangeCount { get; private set; }

    /// <summary>
    /// CR 400.7 — this object: the card as the incarnation it is now. A
    /// reference held past a zone change resolves to null through
    /// <see cref="Majik.Core.Game.Game.TryGet(ObjectRef)"/>. A face-down
    /// permanent is named by the card it represents, so the reference still
    /// holds once it is turned face up (CR 708.8).
    /// </summary>
    public ObjectRef Ref => new(Identity.InstanceId, Identity.ZoneChangeCount);

    // Host recovery identifies even unattached delayed triggers within the physical source.
    private int _nextTriggerSlot;
    internal int NextReplayTriggerSlot() => Identity._nextTriggerSlot++;

    /// <summary>The card whose <see cref="Ref"/> and replay slots this object uses.</summary>
    internal Card NamedBy => Identity;

    /// <summary>This object's own count of moves, which <see cref="Ref"/> does not give for a card that is
    /// named by another. For a rename only.</summary>
    internal int OwnMoves => ZoneChangeCount;

    /// <summary>What this object is called in a copy of a game that renames its identities
    /// (<see cref="Simulation.SeatCanonicalForm"/>): its id, its count of moves, when it entered and the
    /// next replay slot it gives. Not a move.</summary>
    internal void Rename(Guid id, int incarnation, Majik.Core.Layers.Timestamp stamp, int nextTriggerSlot) =>
        (InstanceId, ZoneChangeCount, Timestamp, _nextTriggerSlot) = (id, incarnation, stamp, nextTriggerSlot);

    /// <summary>
    /// CR 613.7 — this object's timestamp, given by the game's
    /// <see cref="Majik.Core.Game.TimestampAuthority"/>: when it entered the zone
    /// it is in (CR 613.7d) or, for a permanent, when it last became attached
    /// (CR 613.7e), was turned face up or face down (CR 613.7f) or transformed
    /// (CR 613.7g). A card that changes zones is a new object with a new stamp
    /// (CR 400.7). A card of a deck starts the game in its library without entering
    /// it, so the game stamps it as it is set up (<see cref="StampAsSetUp"/>); a
    /// card in no game has no stamp. That, the Zone setter and the permanent's own
    /// status changes are the only writers.
    /// </summary>
    public Majik.Core.Layers.Timestamp Timestamp { get; private set; }

    /// <summary>The authority gives this object <paramref name="stamp"/>: its
    /// place among objects that entered at once (CR 613.7m). Called by
    /// <see cref="Majik.Core.Game.TimestampAuthority"/> only.</summary>
    internal void TakeStamp(Majik.Core.Layers.Timestamp stamp) => Timestamp = stamp;

    /// <summary>CR 613.7d — this card is in the zone it starts the game in: a
    /// card is made as a library card, so the Zone setter saw no entry.
    /// <paramref name="by"/>, its game's authority, stamps it. For the set-up of
    /// a game and of a starting position only.</summary>
    internal void StampAsSetUp(Majik.Core.Game.TimestampAuthority by) => Timestamp = by.ForAnObjectEntering(this);

    /// <summary>CR 613.7e-g — this permanent is stamped again.</summary>
    private protected void StampAgain(Majik.Core.Layers.Timestamp stamp) => Timestamp = stamp;

    /// <summary>The card whose object this is: itself, except for a face-down
    /// permanent (<see cref="ManifestedCreature"/>).</summary>
    private protected virtual Card Identity => this;

    /// <summary>CR 702.26b,d. Whether the rules see this object on the battlefield.</summary>
    public bool IsPresentOnBattlefield
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _zone == ZoneType.Battlefield && this is not Permanent { IsPhasedOut: true };
    }

    public ZoneType Zone
    {
        get => _zone;
        internal set => ChangeZone(value, null);
    }

    internal void ChangeZone(ZoneType value, object? enchant, bool deferEntryNotification = false, bool entersFlipped = false,
        StackPowerSnapshot? stackPower = null, bool recordsBattlefieldEntry = false)
    {
        var previousZone = _zone;
        if (previousZone != value && Services.ZoneService.BlocksUnownedZoneWrite(this)) return;
        if (_pendingBehaviour is not null && previousZone != value) MaterializeBehaviour();
        if (previousZone != value && _commitDepth == 0 && Owner is { } liveOwner
            && Services.ZoneServiceRegistry.Get(liveOwner) is { } live)
        {
            // #3929 / #3933 — in a live game a move into a graveyard,
            // exile, the battlefield or a library is made by the zone service (Zones.Zone): the
            // card's zone is where the list holding it is. A caller's own
            // "its zone is now X" is not a zone change: set before the
            // add, the add makes the move; set after a replacement sent
            // the card elsewhere (or while another zone's list still
            // holds it), it would pull the card out of the zone it is in.
            // Only a list of that zone placing the card sets it here.
            if (Zones.Zone.IsFunnelled(value, this) && HeldBy?.Type != value) return;
            live.NoteZoneChangeOutsideCommit(this, previousZone, value);
        }
        // CR 603.10a — a permanent's power and toughness as it last existed
        // are read before it is anywhere else.
        var leaving = !_keepsIdentity && previousZone == ZoneType.Battlefield && value != ZoneType.Battlefield
            ? this as Permanent
            : null;
        var asItLeaves = leaving?.TakeAsItLeaves();
        var exiledFromGraveyard = previousZone == ZoneType.Graveyard && value == ZoneType.Exile ? this as Permanent : null;
        var copiable = asItLeaves?.Copiable ?? (exiledFromGraveyard is not null ? Effects.CopyEffects.CopiableValuesOf(exiledFromGraveyard) : null);
        // CR 608.2h, 702.97a. Scavenge reads the card as it left the graveyard. A characteristic-defining size can change afterward.
        var graveyardBody = exiledFromGraveyard?.CharacteristicPowerToughness is not null
            ? exiledFromGraveyard.CardPowerAndToughness() : null;
        var body = asItLeaves?.Body ?? default;
        var names = asItLeaves?.Names ?? (previousZone == ZoneType.Stack || copiable is not null
            ? CardNames.Current(this) : default);
        var damageKeywords = asItLeaves?.DamageKeywords ?? ((previousZone == ZoneType.Stack && value != previousZone) || copiable is not null
            ? Effects.DamageKeywords.Of(this) : default);
        var castSpell = previousZone == ZoneType.Stack && value != previousZone && !_keepsIdentity
            ? stackPower ?? CaptureStackPower() : null;
        _zone = value;
        // CR 400.7 — an object that changes zones is a new object. This is
        // the one place that ends the old one: every move funnels through
        // here (ZoneService.CommitMove, the binder/factory direct-move
        // paths, sacrifice costs, fetch effects, …). A card's first
        // placement (a new card, or a board being set up) is not a change
        // from an earlier object. The simulation copy constructor assigns
        // the backing field, so a copy keeps its state.
        if (previousZone != value && !_keepsIdentity)
        {
            var departed = Ref;
            ZoneChangeCount++;
            // CR 613.7d — an object receives a timestamp as it enters a
            // zone: here, so no move can enter one without it.
            Timestamp = Majik.Core.Game.TimestampAuthority.For(this).ForAnObjectEntering(this);
            if (ZoneChangeCount > 1)
            {
                var was = _object?.Permanent;
                var cast = _object?.Cast;
                var choices = _object?.Choices;
                BecomeNewObject(previousZone, value);
                var gone = (this as Permanent)?.OnBecameNewObject(previousZone, value, was, body.Power, body.Toughness, asItLeaves?.Links);
                if (graveyardBody is { } size)
                    gone = new PermanentState(owner: null) { Power = size.Power, Toughness = size.Toughness };
                Remember(departed, previousZone, value, gone, cast, choices, copiable, names, damageKeywords,
                    asItLeaves?.DamageCharacteristics, castSpell);
            }
            // A new object's first zone (a token): it may have been created attached.
            else
            {
                // A permanent spell copy gets its physical token here. Its announced face ends with the spell.
                if (previousZone == ZoneType.Stack) SetCastFace(null);
                (this as Permanent)?.NameAgainOnItsHost();
            }
        }
        if (leaving is { IsToken: true }) Effects.CopyGifts.RestoreTokenText(leaving);
        // CR 400.7 / 120.6 — a permanent that enters the battlefield is a
        // new object with no damage marked on it, including a card set up
        // with damage before its first placement.
        if (!_keepsIdentity && this is Permanent entering
            && previousZone != ZoneType.Battlefield
            && value == ZoneType.Battlefield)
        {
            if (Controller is { Game.TracksUpkeepControl: true } controller)
                entering.LiveState.RecordControlAcquisition(controller);
            // CR 400.7, 611.3c. A committed entry records this incarnation before characteristic reads or observers.
            if (recordsBattlefieldEntry)
                (Controller ?? Owner)?.Game?.Services.TurnState.RecordPermanentEnteredBattlefield(entering);
            if (entersFlipped) entering.LiveState.IsFlipped = true;
            entering.ClearMarkedDamage();
            // Put there outside a zone-service move (a board built by
            // hand, no game): it still has its printed loyalty (CR 306.5b).
            if (_commitDepth == 0) Services.EntryCounters.PlaceOnSetUpBoard(entering);
        }
        // CR 613 — a permanent's battlefield presence is an input to the
        // layer system: lords/anthems/CDAs scoped to "permanents you
        // control" change as ANY permanent enters/leaves play, and an
        // effect's own IsActive() battlefield gate keys off its source's
        // zone. Because the continuous-effects service is shared across
        // every permanent in a game, bumping its generation here
        // invalidates the whole memoization cache on any zone change.
        if (enchant is not null && this is Permanent aura) aura.AttachAura(enchant);
        var layers = (this as Permanent)?.ActiveEffects ?? Owner?.Game?.Services.Effects;
        if (layers is not null)
        {
            if (value == ZoneType.Battlefield && previousZone != value && layers.NeedsAscendMarker && HasRawAscendMarker)
                layers.NotePossibleAscend();
            layers.BumpGeneration();
        }
        // CR 113.6b, 611.3a, 400.7 — registrations follow the zone where the ability functions.
        if (!deferEntryNotification && previousZone != value) NotifyZoneChange(previousZone, value);
        if (previousZone != value && (previousZone == ZoneType.Battlefield || value == ZoneType.Battlefield))
            (this as Permanent)?.ActiveEffects?.EndFailedDurations();
    }

    internal void NotifyZoneChange(ZoneType from, ZoneType to)
    {
        SyncSelfGrants();
        _battlefieldRegistrations?.OnZoneChanged(this, from, to, BattlefieldFaceOrdinal);
        ZoneChanged?.Invoke(from, to);
    }

    // CR 704.5d: ceasing to exist ends a token's zone registrations without performing a zone move.
    internal void EndZoneRegistrations()
    {
        if (_selfGrants is { Count: > 0 } && this is Permanent permanent && SelfGrantService(permanent) is { } effects)
            foreach (var grant in _selfGrants) effects.UpdateSelfGrant(permanent, grant, removing: true);
        _battlefieldRegistrations?.OnZoneChanged(this, _zone, ZoneType.None, BattlefieldFaceOrdinal);
    }

    [NotCopied(CopyRule.ItsOwn, "Registrations and their undo hooks are installed against the copy (#4441, #5604, #5605).")]
    private BattlefieldRegistrations? _battlefieldRegistrations;

    [NotCopied(CopyRule.Transient, "Only set during a zone move (#3929).")]
    private int _commitDepth;

    /// <summary>#3929 — the zone list that holds this card (set as a list
    /// places it, cleared as that list removes it); null while it is in no
    /// list (taken out by a caller, on the stack, a new object).</summary>
    [field: NotCopied(CopyRule.ItsOwn, "Placement in a copied zone provides its own holder (#3929).")]
    internal Zones.IZone? HeldBy
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            (field as Zones.Zone)?.ForgetRuleKeywordCandidate(this);
            field = value;
            (field as Zones.Zone)?.RefreshRuleKeywordCandidate(this);
        }
    }

    internal Keywords.RuleKeyword IntrinsicRuleKeywords()
    {
        var possible = Keywords.RuleKeyword.None;
        foreach (var ability in _abilities)
            possible |= Keywords.RuleKeywords.Of(KeywordAbility.NameOf(ability));
        if (MdfcState?.BackFaceCharacteristics is { } back)
            foreach (var keyword in back.Keywords)
                possible |= Keywords.RuleKeywords.Of(keyword);
        return possible;
    }

    // Rule 303.4g. A direct add can follow a list removal before the move is offered.
    [field: NotCopied(CopyRule.Transient, "Read only within the direct move that removed the card; an object in no zone can keep a stale one (#3929).")]
    internal (Zones.Zone Zone, int Index)? RemovedFrom { get; set; }

    /// <summary>
    /// CR 712.6a — the double-faced card this object is the back face of; null
    /// for every other card. A back-face cast or land play is made with an
    /// object built for that face, which stands in for the card on the stack
    /// and the battlefield (and in hand while the cast is proposed). A move to
    /// any other zone moves this card instead
    /// (<see cref="Services.ZoneService.StandInFace"/>). Not copied to token or
    /// spell copies: a copy stands for no card.
    /// </summary>
    internal Card? BackFaceOf { get; set; }

    /// <summary>Take this card out of its zone list while another object
    /// stands in for it (<see cref="BackFaceOf"/>): it is in no zone. Not a
    /// zone change, so nothing about the card is reset and
    /// <see cref="ReturnFromAside"/> restores it exactly.</summary>
    internal void ContinueIncarnation(Card previous) => ZoneChangeCount = previous.Ref.Incarnation;

    internal void SetAside()
    {
        HeldBy?.RemoveCard(this);
        _zone = Zones.ZoneType.None;
    }

    /// <summary>Undo <see cref="SetAside"/>: back into
    /// <paramref name="zone"/> at <paramref name="index"/>.</summary>
    internal void ReturnFromAside(Zones.Zone zone, int index)
    {
        _zone = zone.Type;
        zone.Place(this, index);
    }

    /// <summary>CR 734.1 — what a reversed attempt to cast or play the card
    /// gives back.</summary>
    internal sealed record BeforeCast(
        CastPermissions? Permissions, ExileStatus? Exile, ObjectSnapshot? LatestCast, ObjectRef Object,
        Majik.Core.Layers.Timestamp Stamp, bool IsFaceDown, Guid? PermanentAlias);

    /// <summary>What the card has before an attempt to cast it begins.</summary>
    internal BeforeCast RememberBeforeCast() =>
        new(_object?.Permissions?.Copy(), _object?.Exile?.Copy(), Memory?.LatestCast(InstanceId), Ref, Timestamp,
            _object?.Permanent?.IsFaceDown == true, _object?.Permanent?.FaceDownId);

    /// <summary>
    /// CR 734.1 — the attempt is reversed: nothing it announced or paid stays on
    /// the card (X, targets, kicker, the colours spent, madness, "can't be
    /// countered"), and the card, back where it was, is the object it was
    /// there, with the permissions and the exile status it had: what refers to
    /// it, such as the permanent it was exiled with (CR 607.2a), still does.
    /// </summary>
    internal void ForgetReversedCast(BeforeCast before)
    {
        // A cast from a back-face object is reversed onto the card it stood
        // for (CR 712.6a), which is another object.
        if (before.Object.CardId == InstanceId)
        {
            ZoneChangeCount = before.Object.Incarnation;
            // CR 613.7d — the object it was there entered when that one did.
            Timestamp = before.Stamp;
            Memory?.ForgetFrom(before.Object);
        }

        Memory?.RestoreLatestCast(InstanceId, before.LatestCast);
        if (_object is null && before.Permissions is null && before.Exile is null) return;
        ForgetCastAttempt();
        CurrentObject.Permissions = before.Permissions?.Copy();
        CurrentObject.Exile = before.Exile?.Copy();
        if (CurrentObject.Permanent is { } permanent)
        {
            permanent.IsFaceDown = before.IsFaceDown;
            permanent.FaceDownId = before.PermanentAlias;
        }
    }

    internal void ForgetCastAttempt()
    {
        if (_object is not { } current) return;
        current.Cast = null;
        current.Spell = null;
    }

    /// <summary>CR 734.1 — this object as it is now, to become again when what is done next
    /// is undone (<see cref="Majik.Core.Game.Proposals.PaidCosts"/>).</summary>
    internal sealed record ObjectBefore(
        Card Card, ObjectState? State, ObjectRef Object, Majik.Core.Layers.Timestamp Stamp, ZoneType Zone,
        Player? Controller, Card? BackFaceOf, ObjectSnapshot? LatestCast);

    /// <summary>What <see cref="BecomeAgain"/> needs. The state of a permanent changes in
    /// place, so it is copied; another card's is replaced when it moves.</summary>
    internal ObjectBefore RememberObject() => new(this,
        Zone == ZoneType.Battlefield ? _object?.CopyInPlace(this as Permanent) : _object,
        new(InstanceId, ZoneChangeCount), Timestamp, Zone, _controller, BackFaceOf, Memory?.LatestCast(InstanceId));

    /// <summary>It is the object <paramref name="before"/> was again, with everything that
    /// belonged to it. Not a move: nothing is announced (CR 734.1). The caller has put it back
    /// in its zone list and tells what it registered.</summary>
    internal void BecomeAgain(ObjectBefore before)
    {
        if (ZoneChangeCount != before.Object.Incarnation)
        {
            Memory?.ForgetFrom(before.Object);
            Memory?.RestoreLatestCast(InstanceId, before.LatestCast);
        }
        _object = before.State;
        ZoneChangeCount = before.Object.Incarnation;
        Timestamp = before.Stamp;
        BackFaceOf = before.BackFaceOf;
        _controller = before.Controller;
        _zone = before.Zone;
        HasLeftTheGame = false;
        (this as Permanent)?.ActiveEffects?.BumpGeneration();
    }

    /// <summary>
    /// CR 800.4a — this object has left the game with its owner: it is in no
    /// zone and never comes back (CR 800.4d: an object that would be owned by
    /// a player who has left is not created in any zone). Set only by
    /// <see cref="Services.ZoneService.RemoveFromGame"/>.
    /// </summary>
    public bool HasLeftTheGame { get; private set; }

    /// <summary>CR 800.4a — the commit of leaving the game: out of the list
    /// that holds it and into no zone, which ends the object like any other
    /// zone change (CR 400.7), so whatever tracks it stops applying.</summary>
    internal void LeaveTheGame(StackPowerSnapshot? stackPower = null)
    {
        HeldBy?.RemoveCard(this);
        HasLeftTheGame = true;
        ChangeZone(ZoneType.None, enchant: null, stackPower: stackPower);
    }

    /// <summary>True while <see cref="Services.ZoneService"/> is committing a
    /// move of this card: the zone change it makes is the announced one.</summary>
    internal bool IsCommitting => _commitDepth > 0;

    internal void BeginCommit() => _commitDepth++;

    [NotCopied(CopyRule.Transient, "Only set while a reversed action takes back what it made (CR 734.1).")]
    private bool _keepsIdentity;

    /// <summary>Runs <paramref name="change"/> as part of a commit whose zone change is not a new object: a reversed
    /// action takes back an object it made (CR 734.1), so no zone-change count is bumped and no leave reset runs.</summary>
    internal void KeepIdentityWhile(Action change)
    {
        BeginCommit();
        _keepsIdentity = true;
        try { change(); }
        finally
        {
            _keepsIdentity = false;
            EndCommit();
        }
    }

    internal void EndCommit() => _commitDepth--;

    /// <summary>#3933 — a new object (a token, a face-down wrapper, a copy)
    /// that is being made and is in no list starts in <paramref name="zone"/>
    /// (<see cref="Zones.ZoneType.None"/> for a token, CR 111.1-2): the zone
    /// its move onto the battlefield is from. It is not a zone change; the
    /// object has had none yet. Used by <see cref="Services.ZoneService"/> only.</summary>
    internal void StartAsNewObjectIn(Zones.ZoneType zone)
    {
        if (HeldBy is not null || ZoneChangeCount > 0)
            throw new InvalidOperationException($"{Name} is not a new object: it is already in a zone");
        _zone = zone;
    }

    /// <summary>Raised after every zone change (from, to). The one funnel every
    /// move goes through; services that track a card by zone listen here.</summary>
    [field: NotCopied(CopyRule.LiveOnly, "Live zone-change subscribers belong to the original game (#3929).")]
    internal event Action<ZoneType, ZoneType>? ZoneChanged;

    /// <summary>
    /// Register something with the game only while this card is on the
    /// battlefield. <paramref name="register"/> runs as the card enters (now,
    /// when it is already there) and returns the action that undoes it, which
    /// runs as the card leaves or before a re-run on a control change. See
    /// <see cref="BattlefieldRegistrations"/>; a factory reaches this through
    /// <c>CardBuildContext.WhileOnBattlefield</c>. A registration is the card's own
    /// printed ability, so it is not made while the permanent is face down (CR 708.2a);
    /// <paramref name="given"/> is for one a resolved effect gave it (CR 611.2).
    /// </summary>
    internal void AddBattlefieldRegistration(Func<Action> register, int? faceOrdinal = null, bool given = false)
    {
        ArgumentNullException.ThrowIfNull(register);
        InstallBattlefieldRegistration(new BattlefieldRegistrations.Entry(register, faceOrdinal) { Given = given });
    }

    internal void InstallBattlefieldRegistration(BattlefieldRegistrations.Entry entry) =>
        (_battlefieldRegistrations ??= new BattlefieldRegistrations()).Add(this, entry, _zone, BattlefieldFaceOrdinal);

    internal void ImportBattlefieldRegistration(BattlefieldRegistrations.Entry entry) =>
        (_battlefieldRegistrations ??= new BattlefieldRegistrations()).Import(entry);

    /// <summary>The registrations this card made while on the battlefield, as they were handed in (CR 707.2: a copy of it makes the same).</summary>
    internal IReadOnlyList<BattlefieldRegistrations.Entry> BattlefieldRegistrationsMade =>
        _battlefieldRegistrations?.Made ?? [];

    /// <summary>Undo and forget one registration (<see cref="AddBattlefieldRegistration"/>): a copy that ends takes its own away.</summary>
    internal void RemoveBattlefieldRegistration(BattlefieldRegistrations.Entry entry)
    {
        // The copy effect holds the exact undo for this registration. A simulated game can have
        // carried its replacement before the entry itself is installed on the simulated card.
        entry.Deactivate();
        _battlefieldRegistrations?.Remove(entry);
    }

    /// <summary>Registrations made right now (guard tests).</summary>
    internal int ActiveBattlefieldRegistrations => _battlefieldRegistrations?.ActiveCount ?? 0;

    /// <summary>Registrations declared (guard tests).</summary>
    internal int BattlefieldRegistrationCount => _battlefieldRegistrations?.Count ?? 0;

    /// <summary>
    /// CR 110.2 — change the controller of this card. Public seam for
    /// external code (effects, commands) instead of touching the setter.
    /// </summary>
    public void ChangeController(Player? newController) => TakeControl(newController);

    /// <summary>
    /// Set the owner of this card. Typically called once at card creation
    /// (CR 108.3); ownership only changes via specific effects.
    /// </summary>
    public void ChangeOwner(Player? newOwner)
    {
        Owner = newOwner;
    }

    /// <summary>
    /// The mana of a flashback an effect gave this card ("target … gains
    /// flashback until end of turn"), priced for the spell of the card as it
    /// reads now, so for whichever face is being cast (CR 709.3, 716.3a):
    /// its mana cost, or nothing for a free one. Null without a grant.
    /// </summary>
    public ValueObjects.ManaCost? RuntimeFlashbackCost =>
        RuntimeFlashbackChargesItsManaCost ? ManaCostValue
        : RuntimeFreeFlashback ? ValueObjects.ManaCost.Zero : null;

    /// <summary>
    /// Whether this card was given a flashback "equal to its mana cost"
    /// (<see cref="Costs.PermittedCastPrice.ItsManaCost"/>), so that a card with
    /// no mana cost can't be cast for it (CR 118.6).
    /// </summary>
    public bool RuntimeFlashbackChargesItsManaCost
    {
        get => _object?.Permissions is { } permissions && (permissions.RuntimeFlashbackChargesItsManaCost
            || StillBeforeCleanup(permissions.OwnManaFlashbackUntilCleanup));
        private set => PermissionWrite.RuntimeFlashbackChargesItsManaCost = value;
    }

    /// <summary>
    /// Whether this card was given a flashback "without paying its mana cost"
    /// (<see cref="Costs.PermittedCastPrice.WithoutPayingItsManaCost"/>). With a
    /// flashback at its mana cost as well, the card has both, and its caster
    /// chooses which to use (CR 702.34, 601.2b).
    /// </summary>
    public bool RuntimeFreeFlashback
    {
        get => _object?.Permissions is { } permissions && (permissions.RuntimeFreeFlashback
            || StillBeforeCleanup(permissions.FreeFlashbackUntilCleanup));
        private set => PermissionWrite.RuntimeFreeFlashback = value;
    }

    /// <summary>
    /// Give this card a flashback (Snapcaster Mage and other "gains flashback
    /// until end of turn" effects). Only the kind is kept: the cost is read
    /// from the card as it is cast (CR 118.6, 118.9). Each grant is a flashback
    /// ability, and the caster chooses which to cast with (CR 702.34, 601.2b).
    /// Cleared at EOT by the granting effect's own bookkeeping.
    /// </summary>
    public void GrantRuntimeFlashback(Costs.PermittedCastPrice price)
    {
        switch (price)
        {
            case Costs.PermittedCastPrice.ItsManaCost:
                RuntimeFlashbackChargesItsManaCost = true;
                break;
            case Costs.PermittedCastPrice.WithoutPayingItsManaCost:
                RuntimeFreeFlashback = true;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(price), price, null);
        }
    }

    /// <summary>Price on this object until the next cleanup action (CR 400.7, 514.2).
    /// Grants at an identical price and with the same expiry give one cast option.</summary>
    internal void GrantRuntimeFlashback(Costs.PermittedCastPrice price, CleanupLifetime untilCleanup)
    {
        switch (price)
        {
            case Costs.PermittedCastPrice.ItsManaCost:
                PermissionWrite.OwnManaFlashbackUntilCleanup = untilCleanup;
                break;
            case Costs.PermittedCastPrice.WithoutPayingItsManaCost:
                PermissionWrite.FreeFlashbackUntilCleanup = untilCleanup;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(price), price, null);
        }
    }

    private bool StillBeforeCleanup(CleanupLifetime? lifetime) =>
        lifetime is { } end && Owner?.Game?.Services.TurnState.UntilCleanup == end;

    /// <summary>Whether <paramref name="cost"/> is a flashback cost this card
    /// was given (CR 702.34a), for the spell of it being cast.</summary>
    public bool IsGrantedFlashbackCost(ValueObjects.ManaCost? cost) =>
        cost is not null
        && RuntimeFlashbackCost is { } given
        && (cost.Equals(given) || (RuntimeFreeFlashback && cost.Equals(ValueObjects.ManaCost.Zero)));

    /// <summary>Clear the unscoped grants tracked by legacy granting effects.</summary>
    public void ClearRuntimeFlashback()
    {
        RuntimeFlashbackChargesItsManaCost = false;
        RuntimeFreeFlashback = false;
    }

    /// <summary>
    /// CR 702.34a — the card's printed flashback cost (mana plus any
    /// "sacrifice a [basic land type]" rider), parsed from its oracle text
    /// when a deck card is built. Null for a card without flashback. Lets a
    /// cast from the graveyard be offered without per-card wiring.
    /// </summary>
    public Majik.Core.CardData.FlashbackDescriptor? PrintedFlashback { get; private set; }

    /// <summary>CR 702.180a — the card's printed harmonize cost; null for a
    /// card without harmonize.</summary>
    public Majik.Core.ValueObjects.ManaCost? PrintedHarmonize { get; internal set; }

    /// <summary>
    /// CR 601.3, 118.8 — the cost of the printed "You may cast this card from
    /// your graveyard by … in addition to paying its other costs", worded as an
    /// additional cost; null for a card without the line. Read by
    /// <see cref="Majik.Core.Rules.PlayPermissions"/> and the cast-costs judge.
    /// </summary>
    public string? PrintedGraveyardCastCost { get; internal set; }

    /// <summary>CR 707.12 — this object is a copy of a card, made to be cast:
    /// it ceases to exist anywhere but the stack and the battlefield
    /// (CR 704.5e). Not per-object state: like <see cref="Permanent.IsToken"/>
    /// it holds through every zone change, so that the copy that has left the
    /// stack is still known to be one.</summary>
    public bool IsCardCopy { get; internal set; }

    /// <summary>Record the card's printed flashback cost (deck build time).</summary>
    public void SetPrintedFlashback(Majik.Core.CardData.FlashbackDescriptor? flashback)
    {
        PrintedFlashback = flashback;
    }

    /// <summary>
    /// CR 702.62a — the card's printed "Suspend N—[cost]", parsed from its
    /// oracle text when a deck card is built. Null for a card without suspend.
    /// Lets suspending it from hand be offered without per-card wiring.
    /// </summary>
    public Majik.Core.Costs.SuspendAlternativeCost? PrintedSuspend { get; private set; }

    /// <summary>Record the card's printed suspend cost (deck build time).</summary>
    public void SetPrintedSuspend(Majik.Core.Costs.SuspendAlternativeCost? suspend)
    {
        PrintedSuspend = suspend;
    }

    /// <summary>
    /// CR 122.2, 702.62b — the time counters on this exile object, or null
    /// when it has none. Reincarnation clears the old object's counters.
    /// </summary>
    public int? SuspendTimeCounters
    {
        get => _object?.Exile?.SuspendTimeCounters;
        private set => ExileWrite.SuspendTimeCounters = value;
    }

    /// <summary>True while the card is suspended (CR 702.62b).</summary>
    public bool IsSuspended => PrintedSuspend is not null && Zone == ZoneType.Exile
        && !IsExiledFaceDown && SuspendTimeCounters is > 0;

    /// <summary>Initialize the counters on an exile object (CR 702.62a).</summary>
    internal void SetSuspendTimeCounters(int? counters)
    {
        if (Zone == ZoneType.Exile)
            SuspendTimeCounters = counters is > 0 ? counters : null;
    }

    /// <summary>Put time counters on this exile object (CR 122.1).</summary>
    public void AddExileTimeCounters(int amount)
    {
        if (Zone == ZoneType.Exile && !HasLeftTheGame && amount > 0)
            SuspendTimeCounters = checked((SuspendTimeCounters ?? 0) + amount);
    }

    /// <summary>Remove up to this many time counters from this exile object (CR 122.1, 702.62a).</summary>
    public async ValueTask<int> RemoveExileTimeCountersAsync(int amount, ResolutionContext context)
    {
        if (Zone != ZoneType.Exile || HasLeftTheGame || amount <= 0
            || SuspendTimeCounters is not { } before || before <= 0) return 0;
        var named = Ref;
        amount = Math.Min(amount, before);
        if (Owner?.Replacements is { } replacements && replacements.Has<ExileTimeCounterRemoval>())
        {
            var removal = await replacements.ApplyAsync(new ExileTimeCounterRemoval(this, named, amount), context)
                .ConfigureAwait(false);
            if (removal is null || removal.Card != this || removal.Object != named) return 0;
            amount = removal.Amount;
        }

        // CR 400.7, 614.6. A replacement may have moved this card as a side effect.
        if (Zone != ZoneType.Exile || Ref != named || HasLeftTheGame || SuspendTimeCounters is not > 0) return 0;
        var remaining = SuspendTimeCounters.Value;
        var removed = Math.Min(remaining, Math.Max(0, amount));
        if (removed == 0) return 0;
        SuspendTimeCounters = removed == remaining ? null : remaining - removed;
        if (SuspendTimeCounters is null && Owner is { } owner)
            owner.Bus?.Publish(new SuspendCounterDrainedEvent(this, owner, named));
        return removed;
    }

    /// <summary>
    /// CR 702.33a — the card's printed kicker mana cost, read from its oracle
    /// text when a deck card is built. Null for a card without (a plain mana)
    /// kicker. Lets a kicked cast be offered without per-card wiring.
    /// </summary>
    public ValueObjects.ManaCost? PrintedKickerCost =>
        PrintedKickers is [{ Repeatable: false, Mana: { } mana }] ? mana : null;

    internal ImmutableArray<Definitions.KickerDef> PrintedKickers { get; private set; } = [];

    internal void AddPrintedKicker(Definitions.KickerDef kicker) => PrintedKickers = PrintedKickers.Add(kicker);

    internal void SetPrintedKickerCost(ValueObjects.ManaCost kicker) =>
        PrintedKickers = [new Definitions.KickerDef(kicker.ToBraceString() is { Length: > 0 } text ? text : "{0}")];

    internal ImmutableArray<SquadInstance> PrintedSquad { get; private set; } = [];
    internal string? UnreadSquadCost { get; set; }

    internal void AddPrintedSquad(ManaCost price, int ordinal)
    {
        var instance = new SquadInstance(PrintedName, ordinal, price);
        if (!PrintedSquad.Contains(instance)) PrintedSquad = PrintedSquad.Add(instance);
    }

    internal ImmutableArray<OffspringPayment> PrintedOffspring { get; private set; } = [];

    internal void AddPrintedOffspring(OffspringPayment payment) => PrintedOffspring = PrintedOffspring.Add(payment);

    /// <summary>
    /// CR 702.137a — the card's printed spectacle cost, read from its oracle
    /// text when a deck card is built. Null for a card without spectacle.
    /// </summary>
    public ValueObjects.ManaCost? PrintedSpectacleCost =>
        PrintedTurnPrice is { Keyword: AlternativePriceKeyword.Spectacle } spectacle ? spectacle.Mana : null;

    internal Costs.PrintedAlternativeCostSpec? PrintedTurnPrice { get; private set; }

    /// <summary>
    /// CR 118.9 — the printed "As long as you've discarded a card this turn, you
    /// may pay [cost] to cast this spell": that cost as written ("{B/R}"), or
    /// null for a card without the text. Set by the card's definition; read by
    /// <see cref="Majik.Core.Players.Agents.DiscardedThisTurnAltCostProbe"/>.
    /// </summary>
    public string? PrintedDiscardedThisTurnCost { get; private set; }

    public void SetPrintedDiscardedThisTurnCost(string? cost) => PrintedDiscardedThisTurnCost = cost;

    /// <summary>CR 702.47a — the card's own "splice onto Arcane", or null. Set
    /// by the card's definition; read as an Arcane spell is cast (601.2b).</summary>
    public Majik.Core.Costs.PrintedSplice? PrintedSplice { get; private set; }

    public void SetPrintedSplice(Majik.Core.Costs.PrintedSplice? splice) => PrintedSplice = splice;

    /// <summary>
    /// CR 118.9 — the card's printed "You may [cost] rather than pay this
    /// spell's mana cost", read from its oracle text when a deck card is
    /// built. Null for a card without one (or with one the engine does not
    /// read whole). Read through <see cref="Majik.Core.Costs.PrintedCastCosts.Alternative"/>.
    /// </summary>
    public Majik.Core.Costs.PrintedAlternativeCostSpec? PrintedAlternativeCost { get; private set; }

    /// <summary>
    /// The card's printed alternative-cost line when the engine does not read
    /// it whole (a Trap's condition, a cost that taps permanents): the cost is
    /// never offered, so <see cref="Majik.Core.CardData.CardImplementation"/>
    /// refuses the card. Null otherwise.
    /// </summary>
    public string? UnreadAlternativeCost { get; private set; }

    /// <summary>Record the printed alternative cost (deck build time): the
    /// cost read from the text, or the line that could not be read.</summary>
    public void SetPrintedAlternativeCost(Majik.Core.Costs.PrintedAlternativeCostSpec? cost, string? unreadLine = null)
    {
        PrintedAlternativeCost = cost;
        UnreadAlternativeCost = cost is null ? unreadLine : null;
    }

    /// <summary>
    /// CR 702.138a — the card's printed escape cost, read from its oracle text
    /// when a deck card is built. Null for a card without escape. The cast
    /// options offer it from the graveyard.
    /// </summary>
    public Majik.Core.CardData.EscapeDescriptor? PrintedEscape { get; private set; }

    /// <summary>A definition card's printed escape, which its definition records (CR 702.138a).</summary>
    internal void SetPrintedEscape(Majik.Core.CardData.EscapeDescriptor escape) => PrintedEscape = escape;

    /// <summary>The keyword whose price alone this card may be cast for from its owner's graveyard, or null
    /// (<see cref="Definitions.GraveyardKeywordCastDef"/>).</summary>
    internal AlternativePriceKeyword? PrintedGraveyardKeyword { get; set; }

    internal void SetPrintedTurnPrice(Costs.PrintedAlternativeCostSpec? price) => PrintedTurnPrice = price;

    /// <summary>Record the card's printed kicker, spectacle and escape costs (deck build time).</summary>
    public void SetPrintedCastCosts(
        ValueObjects.ManaCost? kicker, ValueObjects.ManaCost? spectacle = null,
        Majik.Core.CardData.EscapeDescriptor? escape = null)
    {
        PrintedEscape = escape;
        if (spectacle is not null) SetPrintedTurnPrice(Costs.TurnCastPrice.Of(AlternativePriceKeyword.Spectacle)!.Price(spectacle));
        if (PrintedKickers.IsEmpty && kicker is not null) SetPrintedKickerCost(kicker);
    }

    /// <summary>
    /// CR 702.94 — the printed Miracle cost of this card, set at construction
    /// by the card factory (e.g. Terminus = <c>{W}</c>, Bonfire of the Damned
    /// = <c>{X}{R}</c>). Null for cards without Miracle. This is the STATIC
    /// printed value the draw hook reads to decide what runtime grant to
    /// stamp; it is distinct from <see cref="RuntimeMiracleCost"/> (the
    /// transient "the window is open right now" grant). Survives zone changes.
    /// </summary>
    public ValueObjects.ManaCost? MiracleCost { get; private set; }

    /// <summary>
    /// Stamp this card's printed Miracle cost (CR 702.94). Called once at
    /// construction by the miracle card's factory. Idempotent.
    /// </summary>
    public void SetMiracleCost(ValueObjects.ManaCost cost)
    {
        if (cost == null) throw new ArgumentNullException(nameof(cost));
        MiracleCost = cost;
    }

    /// <summary>
    /// Temporary miracle cost for a card revealed on the first draw of the turn
    /// (CR 702.94). A non-null value lets the player cast it from hand via a
    /// <see cref="Majik.Core.Costs.MiracleAlternativeCost"/> built from this
    /// cost. Stamped by the draw hook (<see cref="Majik.Core.Game.TurnDriver"/>)
    /// when the card is the first card its controller drew this turn, and
    /// cleared either by the cast (<see cref="Majik.Core.Costs.MiracleAlternativeCost.OnResolved"/>)
    /// or by end-of-turn cleanup if the window lapses unused.
    /// </summary>
    public ValueObjects.ManaCost? RuntimeMiracleCost
    {
        get => _object?.Permissions?.RuntimeMiracleCost;
        private set => PermissionWrite.RuntimeMiracleCost = value;
    }

    /// <summary>
    /// Open the one-shot Miracle window on this card (CR 702.94b). Idempotent —
    /// a later grant overwrites an earlier one.
    /// </summary>
    public void GrantRuntimeMiracle(ValueObjects.ManaCost cost)
    {
        if (cost == null) throw new ArgumentNullException(nameof(cost));
        RuntimeMiracleCost = cost;
    }

    /// <summary>Clear any open Miracle window on this card.</summary>
    public void ClearRuntimeMiracle()
    {
        RuntimeMiracleCost = null;
    }

    /// <summary>
    /// CR 118.9 — runtime "may cast from graveyard" grant. Used by static
    /// abilities such as Lurrus of the Dream-Den that allow casting a
    /// permanent card from the graveyard for its printed mana cost. When
    /// non-null, the card may be cast from the graveyard via a
    /// <see cref="Majik.Core.Costs.GraveyardCastAlternativeCost"/> built
    /// from this cost. Unlike <see cref="RuntimeFlashbackCost"/>, the
    /// resolved card returns to its default destination (battlefield for
    /// permanents) — there is no post-resolution exile.
    /// </summary>
    public ValueObjects.ManaCost? RuntimeGraveyardCastCost
    {
        get => _object?.Permissions?.RuntimeGraveyardCastCost;
        private set => PermissionWrite.RuntimeGraveyardCastCost = value;
    }

    /// <summary>
    /// Stamp a "you may cast that card" grant on this card while it is in its
    /// owner's graveyard (Emry, Yawgmoth's Will). It is cast for its mana cost
    /// (CR 601.3, 601.2f), so a card with none can't be (CR 118.6).
    /// </summary>
    public void GrantRuntimeGraveyardCast() => RuntimeGraveyardCastCost = ManaCostValue;

    /// <summary>Clear any runtime graveyard-cast grant on this card.</summary>
    public void ClearRuntimeGraveyardCast()
    {
        RuntimeGraveyardCastCost = null;
    }

    /// <summary>
    /// CR 118.9 — runtime "you may cast this card from exile until end of
    /// turn" grant. Stamped by effects such as Ragavan, Nimble Pilferer's
    /// combat-damage trigger ("Until end of turn, you may cast that card").
    /// When non-null, the named player may cast the card from the Exile
    /// zone via a <see cref="Majik.Core.Costs.ExileCastAlternativeCost"/>
    /// built from the printed mana cost; unlike Suspend / Cascade, the
    /// allowed caster is NOT the card's owner (Ragavan exiles from the
    /// damaged player's library — the granted permission lets the
    /// Ragavan controller cast the opponent's card). Cleared at end of
    /// turn by the granting effect's bus subscription.
    /// </summary>
    public Player? RuntimeExileCastAllowedCaster
    {
        get => _object?.Permissions?.RuntimeExileCastAllowedCaster;
        private set => PermissionWrite.RuntimeExileCastAllowedCaster = value;
    }

    /// <summary>
    /// The mana cost the <see cref="RuntimeExileCastAllowedCaster"/> pays
    /// to cast this card from exile under the runtime grant. Typically the
    /// card's printed mana cost (per Ragavan's "you may cast that card").
    /// </summary>
    public ValueObjects.ManaCost? RuntimeExileCastCost
    {
        get => _object?.Permissions?.RuntimeExileCastCost;
        private set => PermissionWrite.RuntimeExileCastCost = value;
    }

    /// <summary>
    /// CR 609.4b — whether the runtime exile-cast grant also carries a "you may
    /// spend mana as though it were mana of any color to cast that spell"
    /// permission (Robber of the Rich). When <c>true</c>, the cast paying
    /// <see cref="RuntimeExileCastCost"/> under this grant relaxes its colored
    /// pips so any mana of any color (or generic) qualifies — the cost's mana
    /// value is unchanged, only the color requirement is widened (CR 106.6).
    /// Default <c>false</c> (Ragavan / Brazen Borrower etc. grant only the
    /// cast permission, not the color substitution).
    /// </summary>
    public bool RuntimeExileCastSpendAsAnyColor
    {
        get => _object?.Permissions?.RuntimeExileCastSpendAsAnyColor ?? false;
        private set => PermissionWrite.RuntimeExileCastSpendAsAnyColor = value;
    }

    /// <summary>
    /// Whether the exile-cast grant charges this card's mana cost
    /// (<see cref="Costs.PermittedCastPrice.ItsManaCost"/>), so that a card with no
    /// mana cost can't be cast under it (CR 118.6).
    /// </summary>
    public bool RuntimeExileCastChargesItsManaCost
    {
        get => _object?.Permissions?.RuntimeExileCastChargesItsManaCost ?? false;
        private set => PermissionWrite.RuntimeExileCastChargesItsManaCost = value;
    }

    /// <summary>
    /// Stamp an exile-cast grant on this card. <paramref name="allowedCaster"/>
    /// is the player who may cast (need not be the owner); <paramref name="price"/>
    /// is what they pay: this card's mana cost, or nothing (CR 118.6, 118.9).
    /// <paramref name="spendAsAnyColor"/> (CR 609.4b) additionally permits the
    /// allowed caster to pay as though the mana were any color (Robber of the
    /// Rich). Idempotent — later grants overwrite earlier ones. Cleared at EOT by
    /// the granting effect's bookkeeping.
    /// </summary>
    public void GrantRuntimeExileCast(
        Player allowedCaster, Costs.PermittedCastPrice price, bool spendAsAnyColor = false)
    {
        var (cost, itsManaCost) = Priced(price);
        StampExileCast(allowedCaster, cost, itsManaCost, spendAsAnyColor);
    }

    // CR 601.2f / 118.6 — the number a grant charges, and whether it is the
    // card's mana cost.
    private (ValueObjects.ManaCost Cost, bool ItsManaCost) Priced(Costs.PermittedCastPrice price) => price switch
    {
        Costs.PermittedCastPrice.ItsManaCost => (ManaCostValue, true),
        Costs.PermittedCastPrice.WithoutPayingItsManaCost => (ValueObjects.ManaCost.Zero, false),
        _ => throw new ArgumentOutOfRangeException(nameof(price), price, null),
    };

    /// <summary>CR 702.185a — the owner may cast the card from exile for its own costs once the turn
    /// <paramref name="turn"/> has ended, for as long as it stays there.</summary>
    internal void GrantRuntimeExileCastAfter(Player allowedCaster, int turn)
    {
        GrantRuntimeExileCast(allowedCaster, Costs.PermittedCastPrice.ItsManaCost);
        PermissionWrite.RuntimeExileCastAfterTurn = turn;
    }

    /// <summary>Whether the permission of <see cref="RuntimeExileCastAllowedCaster"/> has begun.</summary>
    internal bool RuntimeExileCastHasBegun => _object?.Permissions?.RuntimeExileCastAfterTurn is not { } turn
        || RuntimeExileCastAllowedCaster?.Game is { } game && game.TurnNumber > turn;

    private void StampExileCast(
        Player allowedCaster, ValueObjects.ManaCost cost, bool itsManaCost, bool spendAsAnyColor)
    {
        if (allowedCaster == null) throw new ArgumentNullException(nameof(allowedCaster));
        if (cost == null) throw new ArgumentNullException(nameof(cost));
        RuntimeExileCastAllowedCaster = allowedCaster;
        RuntimeExileCastCost = cost;
        RuntimeExileCastChargesItsManaCost = itsManaCost;
        RuntimeExileCastSpendAsAnyColor = spendAsAnyColor;
        RuntimeExileCastNotAsInset = false;
        PermissionWrite.RuntimeExileCastAfterTurn = null;
        PermissionWrite.RuntimeExilePlayWindows = [];
    }

    /// <summary>
    /// CR 716.3d — <paramref name="allowedCaster"/> may cast this card once the
    /// spell it is now has put it into exile: the permission belongs to that
    /// exiled object, not to the spell (CR 400.7).
    /// </summary>
    internal void GrantExileCastOnceExiled(Player allowedCaster)
    {
        // CR 716.4 — the card in exile has its own characteristics again: it is
        // cast for its own mana cost, not that of the face it is being cast as.
        ValueObjects.ManaCost itsOwn;
        // CR 716.3d — the permission is to play it: a land is played (CR 305.9).
        bool isLand;
        using (ReadAsFace(null))
        {
            itsOwn = ManaCostValue;
            isLand = CurrentCharacteristics.HasType(this, CardType.Land);
        }
        SpellWrite.PermissionOnceExiled = new CastPermissions
        {
            RuntimeExileCastAllowedCaster = allowedCaster,
            RuntimeExileCastCost = itsOwn,
            RuntimeExileCastChargesItsManaCost = true,
            RuntimeExileCastNotAsInset = true,
            RuntimeExileLandPlayAllowedPlayer = isLand ? allowedCaster : null,
        };
    }

    /// <summary>CR 716.3d — the permission is the one an Adventure's own exile
    /// gives: the card can't be cast as that Adventure under it.</summary>
    internal bool RuntimeExileCastNotAsInset
    {
        get => _object?.Permissions?.RuntimeExileCastNotAsInset ?? false;
        private set => PermissionWrite.RuntimeExileCastNotAsInset = value;
    }

    internal Keywords.ExilePlayWindow? RuntimeExilePlayWindow
    {
        get
        {
            var windows = _object?.Permissions?.RuntimeExilePlayWindows ?? default;
            if (windows.IsDefaultOrEmpty) return null;
            var latest = windows[0];
            for (var i = 1; i < windows.Length; i++)
                if (windows[i].Priority > latest.Priority) latest = windows[i];
            return latest;
        }
    }

    internal int AddExilePlayWindow(Keywords.ExilePlayExpiry expiry, bool finalTurn)
    {
        var permissions = PermissionWrite;
        var id = ++permissions.NextExilePlayWindow;
        var window = new Keywords.ExilePlayWindow(id, expiry, finalTurn);
        permissions.RuntimeExilePlayWindows = [.. permissions.RuntimeExilePlayWindows, window];
        return id;
    }

    internal void StartFinalExilePlayTurn(int id)
    {
        var windows = PermissionWrite.RuntimeExilePlayWindows;
        if (windows.IsDefaultOrEmpty) return;
        for (var i = 0; i < windows.Length; i++)
        {
            if (windows[i].Id != id || windows[i].FinalTurn) continue;
            PermissionWrite.RuntimeExilePlayWindows = windows.SetItem(i, windows[i] with { FinalTurn = true });
            return;
        }
    }

    internal bool RemoveExilePlayWindow(int id)
    {
        var windows = PermissionWrite.RuntimeExilePlayWindows;
        if (windows.IsDefaultOrEmpty) return false;
        for (var i = 0; i < windows.Length; i++)
        {
            if (windows[i].Id != id) continue;
            PermissionWrite.RuntimeExilePlayWindows = windows.RemoveAt(i);
            return windows.Length == 1;
        }
        return false;
    }

    /// <summary>CR 712.6a — the object standing in for a double-faced card while
    /// its back face is cast or played is that card: the permissions to cast it
    /// are its too.</summary>
    internal void TakePermissionsOf(Card card)
    {
        if (card._object?.Permissions is { } permissions) CurrentObject.Permissions = permissions.Copy();
    }

    /// <summary>Clear any runtime exile-cast grant on this card.</summary>
    public void ClearRuntimeExileCast()
    {
        RuntimeExileCastAllowedCaster = null;
        RuntimeExileCastCost = null;
        RuntimeExileCastChargesItsManaCost = false;
        RuntimeExileCastSpendAsAnyColor = false;
        RuntimeExileCastNotAsInset = false;
        PermissionWrite.RuntimeExileCastAfterTurn = null;
        PermissionWrite.RuntimeExilePlayWindows = [];
    }

    /// <summary>
    /// CR 702.35c. Whether the permanent's madness cost was paid, for its enters trigger.
    /// </summary>
    public bool WasCastForMadnessCost
    {
        get => _object?.Cast?.WasCastForMadnessCost ?? false;
        private set => CastWrite.WasCastForMadnessCost = value;
    }

    public void MarkCastForMadness() => WasCastForMadnessCost = true;

    public void ClearCastForMadness() => WasCastForMadnessCost = false;

    /// <summary>
    /// CR 305.2 / CR 118.9 — runtime "you may PLAY this exiled LAND" grant. The
    /// land-play half of the same temporary "you may play those cards this
    /// turn" permission that <see cref="RuntimeExileCastAllowedCaster"/> covers
    /// for the spell-CAST half (Harnfel, Horn of Bounty: "Exile the top two
    /// cards of your library. You may play those cards this turn." — a card in
    /// that exile pile that is a LAND is PLAYED, not cast, CR 305.2 / 601.1).
    ///
    /// <para>
    /// When non-null, the named player may play this card as a land from the
    /// Exile zone, still consuming their normal land drop (CR 305.2 — the
    /// per-turn cap is enforced by <see cref="Majik.Core.Game.LandDropTracker"/>
    /// on the play path). Mirrors <see cref="RuntimeExileCastAllowedCaster"/>,
    /// the cast analogue; the granted player need not be the owner. Cleared at
    /// end of turn by the granting effect's bus subscription (the SAME
    /// <see cref="Keywords.ExilePlayPermission"/> revocation that clears the
    /// cast grant).
    /// </para>
    /// </summary>
    public Player? RuntimeExileLandPlayAllowedPlayer
    {
        get => _object?.Permissions?.RuntimeExileLandPlayAllowedPlayer;
        private set => PermissionWrite.RuntimeExileLandPlayAllowedPlayer = value;
    }

    /// <summary>
    /// Stamp an exile land-play grant on this card (CR 305.2).
    /// <paramref name="allowedPlayer"/> is the player who may play it as a land
    /// (need not be the owner). Idempotent — later grants overwrite earlier
    /// ones. Cleared at EOT by the granting effect's bookkeeping. Distinct from
    /// <see cref="GrantRuntimeExileCast"/> (the spell-cast half): a LAND in an
    /// impulse-style "you may play those cards this turn" exile pile is PLAYED,
    /// not cast (CR 601.1), so it needs this land-play permission rather than a
    /// cast permission.
    /// </summary>
    public void GrantRuntimeExileLandPlay(Player allowedPlayer)
    {
        ArgumentNullException.ThrowIfNull(allowedPlayer);
        RuntimeExileLandPlayAllowedPlayer = allowedPlayer;
    }

    /// <summary>Clear any runtime exile land-play grant on this card.</summary>
    public void ClearRuntimeExileLandPlay()
    {
        RuntimeExileLandPlayAllowedPlayer = null;
    }

    /// <summary>
    /// CR 601.3e — runtime "you may cast this card from a graveyard you don't
    /// own" grant. When non-null, the named player may cast the card while it
    /// is in a Graveyard zone via a
    /// <see cref="Majik.Core.Costs.GraveyardNonOwnerCastAlternativeCost"/>;
    /// unlike Flashback / Escape / Lurrus, the allowed caster is NOT the
    /// card's owner — the card stays in its owner's graveyard, and a
    /// different player becomes a legal source of the cast (Tinybones, the
    /// Pickpocket: "cast target nonland permanent card from that player's
    /// graveyard"). Mirrors <see cref="RuntimeExileCastAllowedCaster"/>, the
    /// Ragavan exile analogue. Cleared at end of turn by the granting
    /// effect's bus subscription.
    /// </summary>
    public Player? RuntimeGraveyardNonOwnerCastAllowedCaster
    {
        get => _object?.Permissions?.RuntimeGraveyardNonOwnerCastAllowedCaster;
        private set => PermissionWrite.RuntimeGraveyardNonOwnerCastAllowedCaster = value;
    }

    /// <summary>
    /// The mana cost the <see cref="RuntimeGraveyardNonOwnerCastAllowedCaster"/>
    /// pays to cast this card from a graveyard they don't own under the runtime
    /// grant: the card's mana cost, as that much generic mana when
    /// <see cref="RuntimeGraveyardNonOwnerCastAnyTypeMana"/>.
    /// </summary>
    public ValueObjects.ManaCost? RuntimeGraveyardNonOwnerCastCost
    {
        get => _object?.Permissions?.RuntimeGraveyardNonOwnerCastCost;
        private set => PermissionWrite.RuntimeGraveyardNonOwnerCastCost = value;
    }

    /// <summary>
    /// CR 601.3e — when true, "mana of any type can be spent to cast that
    /// spell" (Tinybones). The grant carries the cost as that much generic
    /// mana, so any colour of mana pays it.
    /// </summary>
    public bool RuntimeGraveyardNonOwnerCastAnyTypeMana
    {
        get => _object?.Permissions?.RuntimeGraveyardNonOwnerCastAnyTypeMana ?? false;
        private set => PermissionWrite.RuntimeGraveyardNonOwnerCastAnyTypeMana = value;
    }

    /// <summary>
    /// Stamp a non-owner graveyard-cast grant on this card (CR 601.3e).
    /// <paramref name="allowedCaster"/> is the player who may cast (need not
    /// be the owner). They pay this card's mana cost (CR 601.2f), so a card
    /// with none can't be cast (CR 118.6); with <paramref name="anyTypeMana"/>
    /// mana of any type pays it (CR 609.4b), carried as that much generic mana.
    /// Idempotent — later grants overwrite earlier ones. Cleared at EOT by the
    /// granting effect's bookkeeping. Distinct from
    /// <see cref="GrantRuntimeGraveyardCast"/> (the owner-only grant).
    /// </summary>
    public void GrantRuntimeGraveyardNonOwnerCast(Player allowedCaster, bool anyTypeMana = false)
    {
        if (allowedCaster == null) throw new ArgumentNullException(nameof(allowedCaster));
        RuntimeGraveyardNonOwnerCastAllowedCaster = allowedCaster;
        RuntimeGraveyardNonOwnerCastAnyTypeMana = anyTypeMana;
        RuntimeGraveyardNonOwnerCastCost = NonOwnerGraveyardCastPrice();
    }

    /// <summary>What a non-owner graveyard cast charges for the card as it reads now: its mana cost, or with mana of
    /// any type that much generic mana (CR 609.4b).</summary>
    internal ValueObjects.ManaCost NonOwnerGraveyardCastPrice() => RuntimeGraveyardNonOwnerCastAnyTypeMana
        ? ValueObjects.ManaCost.Parse("{" + ManaCostValue.TotalValue + "}")
        : ManaCostValue;

    /// <summary>Clear any runtime non-owner graveyard-cast grant on this card.</summary>
    public void ClearRuntimeGraveyardNonOwnerCast()
    {
        RuntimeGraveyardNonOwnerCastAllowedCaster = null;
        RuntimeGraveyardNonOwnerCastCost = null;
        RuntimeGraveyardNonOwnerCastAnyTypeMana = false;
    }

    /// <summary>
    /// CR 702.143 — runtime Escape grant. When non-null, the card has
    /// Escape while in its owner's graveyard, with this mana cost as the
    /// alt-cost mana payment and <see cref="RuntimeEscapeExileCount"/> as
    /// the "exile N other cards from your graveyard" rider. Stamped by
    /// effects such as Underworld Breach ("Each nonland card in your
    /// graveyard has escape and 'Escape—[printed mana cost], exile three
    /// other cards from your graveyard.'"). The
    /// <see cref="Majik.Core.Players.Agents.EscapeAltCostProbe.DefaultLookup"/>
    /// consults this field so a granted escape surfaces to the bot's
    /// alt-cost enumeration alongside a printed escape.
    /// </summary>
    public ValueObjects.ManaCost? RuntimeEscapeCost =>
        RuntimeEscapeExileCount is null ? null : ManaCostValue;

    /// <summary>
    /// The "exile N other cards from your graveyard" rider count tied to
    /// <see cref="RuntimeEscapeCost"/>. Underworld Breach stamps 3; future
    /// runtime-grant escape effects can pick their own count. Null when
    /// no runtime escape grant is in place.
    /// </summary>
    public int? RuntimeEscapeExileCount
    {
        get => _object?.Permissions?.RuntimeEscapeExileCount;
        private set => PermissionWrite.RuntimeEscapeExileCount = value;
    }

    /// <summary>
    /// Stamp a runtime Escape grant on this card. Used by Underworld
    /// Breach's static-while-on-battlefield grant (CR 702.143) on every
    /// nonland card in the controller's graveyard. Idempotent — later
    /// grants overwrite earlier ones; cleared by the granting effect's
    /// bookkeeping (typically when the granter leaves the battlefield). The
    /// escape cost is this card's mana cost plus the exile (CR 702.138a), so a
    /// card with no mana cost can't escape this way (CR 118.6).
    /// </summary>
    public void GrantRuntimeEscape(int exileCount)
    {
        if (exileCount <= 0) throw new ArgumentOutOfRangeException(nameof(exileCount));
        RuntimeEscapeExileCount = exileCount;
    }

    /// <summary>Clear any runtime Escape grant on this card.</summary>
    public void ClearRuntimeEscape()
    {
        RuntimeEscapeExileCount = null;
    }

    /// <summary>
    /// CR 305.9 / 113.6c — runtime "you may play this land card from your
    /// graveyard" permission. Stamped by static abilities such as Crucible
    /// of Worlds, Ramunap Excavator, Conduit of Worlds, and the World
    /// Breaker emblem clauses that let a player play lands from a zone
    /// other than their hand. When true, agents / the engine may surface
    /// this land as a legal target for
    /// <see cref="Majik.Core.Players.Agents.PriorityAction.PlayLand"/>
    /// even though the card is in the graveyard. The standard land-play
    /// gate (per-turn cap, main phase, stack empty, controller-on-turn —
    /// see <see cref="Majik.Core.Game.LandDropTracker.CanPlayLand"/>) still
    /// applies; only the source-zone restriction is waived.
    ///
    /// <para>
    /// The flag is set on the LAND CARD, not the player, so multiple
    /// permission sources (Crucible + Ramunap Excavator) are idempotent
    /// and don't need a per-player ledger. Once stamped, the flag stays
    /// until explicitly cleared; the agent layer is expected to also
    /// gate on the live presence of a permission source (Crucible on
    /// the battlefield) so a lingering flag after the source leaves
    /// doesn't enable a phantom play. v1 doesn't model the LTB clear
    /// — see <see cref="Majik.Core.Definitions.StandingZonePlayDef"/>
    /// xmldoc.
    /// </para>
    /// </summary>
    public bool MayPlayFromGraveyard
    {
        get => _object?.Permissions?.MayPlayFromGraveyard ?? false;
        private set => PermissionWrite.MayPlayFromGraveyard = value;
    }

    /// <summary>
    /// Stamp the runtime "may play this land card from the graveyard" flag.
    /// Idempotent. See <see cref="MayPlayFromGraveyard"/> for semantics.
    /// </summary>
    public void GrantPlayLandFromGraveyard()
    {
        MayPlayFromGraveyard = true;
    }

    /// <summary>Clear the runtime "may play from graveyard" flag.</summary>
    public void ClearPlayLandFromGraveyard()
    {
        MayPlayFromGraveyard = false;
    }

    /// <summary>
    /// CR 702.66 — when this card was cast paying delve, the number of cards
    /// that were exiled from its caster's graveyard as part of the delve
    /// payment. Set by <see cref="Majik.Core.Game.SpellCastFlow"/> right after
    /// <see cref="Majik.Core.Costs.DelveCost.Pay"/> succeeds; read by
    /// Murktide-Regent-style ETB effects that need to know "how many cards
    /// were exiled with me" without otherwise plumbing the delve cost
    /// through to the resolving permanent. Null when the card was not cast
    /// via delve, or has already been consumed/cleared.
    /// </summary>
    public int? PendingDelveExiledCount
    {
        get => _object?.Cast?.PendingDelveExiledCount;
        private set => CastWrite.PendingDelveExiledCount = value;
    }

    /// <summary>Stamp the delve-exile count on this card. Called by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> immediately after the
    /// delve cost is paid.</summary>
    public void SetPendingDelveExiledCount(int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        PendingDelveExiledCount = count;
    }

    /// <summary>Clear the stamped delve-exile count. Called by any ETB
    /// consumer (e.g. Murktide Regent) once it has used the value.</summary>
    public void ClearPendingDelveExiledCount()
    {
        PendingDelveExiledCount = null;
    }

    /// <summary>
    /// Intensity (Mystery Booster 2, e.g. Static Discharge). A card-scoped
    /// numeric value — NOT a counter on a permanent. Intensity is a property
    /// of the card object that persists across every zone it occupies
    /// (battlefield, graveyard, hand, library, exile); a card with the
    /// Intensity keyword has a "Starting intensity N" value, and "intensify
    /// by N" raises it. Because instants/sorceries (the printed Intensity
    /// cards) never become permanents, intensity cannot live on
    /// <see cref="Permanent.Counters"/> — it lives here on the card so it is
    /// observable while the card sits in the graveyard waiting to be recast.
    ///
    /// <para>Defaults to <c>0</c>; a card without the Intensity keyword keeps
    /// it at 0 and never reads it. The printed "Starting intensity" value is
    /// stamped at card-build time via <see cref="SetStartingIntensity"/>;
    /// "intensify by N" raises it via <see cref="Intensify"/>. The live value
    /// drives X-valued effects ("deals damage equal to its intensity") read
    /// through the <see cref="Intensity"/> probe — the same live-count posture
    /// as <see cref="PendingCastColorCounts"/>.</para>
    /// </summary>
    public int Intensity { get; private set; }

    /// <summary>Stamp this card's starting intensity (the printed
    /// "Starting intensity N" keyword value). Called once at card-build time
    /// by the card's factory. Idempotent re-seeds are allowed (a fresh build
    /// of the same printed card always starts at the printed value).</summary>
    public void SetStartingIntensity(int value)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        Intensity = value;
    }

    /// <summary>Raise this card's intensity by <paramref name="amount"/>
    /// ("intensify by N"). Amount must be positive — printed intensify values
    /// are always &gt; 0.</summary>
    public void Intensify(int amount = 1)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        Intensity += amount;
    }

    /// <summary>
    /// CR 701.5b / 106.4 — transient "this spell can't be countered" stamp set
    /// at mana-PAY time, BEFORE the <see cref="Majik.Core.Spells.Spell"/> object
    /// exists. Boseiju, Who Shelters All ("If that mana is spent on an instant
    /// or sorcery spell, that spell can't be countered.") rides its produced
    /// {C} with a <see cref="Majik.Core.Abilities.ManaAbility.Rider"/>
    /// that, when one of its colorless units pays a pip on this card (and it is
    /// an instant or sorcery), sets this flag. The cast flow's
    /// <c>StampSpellAndCardSentinels</c> reads it onto
    /// <see cref="Majik.Core.Spells.ISpell.CannotBeCountered"/> and clears it,
    /// so only the spell that consumed the mana benefits and a later non-cast
    /// entry (blink, copy) never reuses it. Parallels cast X
    /// / <see cref="PendingCastColorCounts"/> as a per-cast, pay-time stamp.
    /// </summary>
    public bool PendingCastUncounterable
    {
        get => _object?.Spell?.PendingCastUncounterable ?? false;
        private set => SpellWrite.PendingCastUncounterable = value;
    }

    /// <summary>Stamp the "this spell can't be countered" rider at pay time
    /// (Boseiju, Who Shelters All). Idempotent — multiple qualifying mana units
    /// spent on the same spell only set the flag once.</summary>
    public void MarkPendingCastUncounterable() => PendingCastUncounterable = true;

    /// <summary>Clear the pay-time uncounterable stamp. Called by
    /// <c>SpellCastFlow.StampSpellAndCardSentinels</c> once it has copied the
    /// flag onto the spell, so a later non-cast battlefield entry doesn't
    /// reuse it.</summary>
    public void ClearPendingCastUncounterable() => PendingCastUncounterable = false;

    /// <summary>
    /// CR 614.1d — set by a <c>[CardName]</c> factory that ALREADY wires its
    /// own "enters with X +1/+1 counters" handling (e.g. an ETB trigger that
    /// reads cast X — Hangarback Walker, Endless One,
    /// Stonecoil Serpent, The Goose Mother). The generic
    /// <see cref="Majik.Core.CardData.EntersWithCountersBinder"/> consults this
    /// flag and SKIPS registering its own variable-X replacement so the card's
    /// counters aren't placed twice (once by the factory's mechanism, once by
    /// the binder). Cards whose factory does NOT self-manage X-counters
    /// (Walking Ballista — pure JSON activated abilities) leave this false, so
    /// the binder's replacement is their single counter source.
    /// </summary>
    public bool SelfManagesEntersWithCounters { get; private set; }

    /// <summary>Mark that this card's factory self-manages "enters with X
    /// +1/+1 counters", so the generic binder must not double it.</summary>
    public void MarkSelfManagesEntersWithCounters() =>
        SelfManagesEntersWithCounters = true;

    /// <summary>
    /// CR 608.3 override — when an instant/sorcery's resolution instructs the
    /// spell to return ITSELF to its owner's hand (Recross the Paths — "If you
    /// win [the clash], return Recross the Paths to its owner's hand") instead
    /// of the default move to the graveyard. Set DURING resolution by the
    /// effect body (a clash-win branch) and consulted by
    /// <see cref="Majik.Core.Services.StackResolver"/> when it picks the post-
    /// resolution destination zone, so the spell card lands in hand rather than
    /// the graveyard. Parallels cast X as a per-cast
    /// resolution sentinel; cleared post-resolve so a later cast starts clean.
    /// </summary>
    public bool ReturnToHandOnResolution
    {
        get => _object?.Spell?.ReturnToHandOnResolution ?? false;
        private set => SpellWrite.ReturnToHandOnResolution = value;
    }

    /// <summary>Mark this spell to return to its owner's hand on resolution
    /// (CR 608.3 override). Called by a resolution effect (Recross the Paths
    /// clash-win branch).</summary>
    public void MarkReturnToHandOnResolution() => ReturnToHandOnResolution = true;

    /// <summary>Clear the return-to-hand-on-resolution sentinel. Called by the
    /// post-resolution move once it has consumed the flag so a later cast (or
    /// a recast from hand) doesn't reuse it.</summary>
    public void ClearReturnToHandOnResolution() => ReturnToHandOnResolution = false;

    /// <summary>
    /// CR 608.2m — "Exile [this spell]" as the last instruction of an instant or sorcery (the Wishes,
    /// Glittering Wish: "Exile Glittering Wish"): set during resolution, consulted by
    /// <see cref="Majik.Core.Services.StackResolver"/> when it picks the post-resolution zone, so the card
    /// goes to exile instead of the graveyard. Cleared once consumed.
    /// </summary>
    public bool ExileOnResolution
    {
        get => _object?.Spell?.ExileOnResolution ?? false;
        private set => SpellWrite.ExileOnResolution = value;
    }

    /// <summary>Mark this spell to be exiled as it finishes resolving.</summary>
    public void MarkExileOnResolution() => ExileOnResolution = true;

    /// <summary>Clear the exile-on-resolution sentinel once the post-resolution move has consumed it.</summary>
    public void ClearExileOnResolution() => ExileOnResolution = false;

    /// <summary>
    /// CR 608.2n / 701.24 — "Shuffle this card into its owner's library" on an
    /// instant or sorcery (Green Sun's Zenith, the Beacons and Zeniths): the
    /// spell goes to its owner's library as it leaves the stack, and that
    /// library is shuffled, instead of the move to the graveyard. Set during
    /// resolution and consumed by <see cref="Majik.Core.Services.StackResolver"/>
    /// when it moves the spell; cleared there so a later cast starts clean.
    /// </summary>
    public bool ShuffleIntoLibraryOnResolution
    {
        get => _object?.Spell?.ShuffleIntoLibraryOnResolution ?? false;
        private set => SpellWrite.ShuffleIntoLibraryOnResolution = value;
    }

    /// <summary>Mark this spell to be shuffled into its owner's library as it leaves the stack.</summary>
    public void MarkShuffleIntoLibraryOnResolution() => ShuffleIntoLibraryOnResolution = true;

    /// <summary>Clear the shuffle-into-library sentinel once the move has consumed it.</summary>
    public void ClearShuffleIntoLibraryOnResolution() => ShuffleIntoLibraryOnResolution = false;

    /// <summary>
    /// CR 702.44 — distinct colors of mana actually spent to pay this
    /// card's cast cost (colored pips + colored mana used to satisfy
    /// generic). Stamped by
    /// <see cref="Majik.Core.Game.TurnDriver"/> at cast time right after
    /// mana payment commits (parallels cast X);
    /// read by Sunburst ETB effects ("enters with a +1/+1 counter / charge
    /// counter for each color of mana spent to cast it"). The set is
    /// authoritative for "colors spent" — it diffs the player's mana pool
    /// across the spend (see
    /// <see cref="Majik.Core.Costs.ManaPaymentResolver"/>),
    /// so generic-mana paid with colored mana counts toward Sunburst's
    /// color-count (CR 702.44b — "if one or more colored mana was spent
    /// on its costs"). Null when the card was not cast via a colored-mana
    /// payment path, or has already been consumed/cleared. Cleared post-
    /// resolve so a later non-cast battlefield entry (blink, token copy)
    /// doesn't reuse the previous cast's colors.
    /// </summary>
    public IReadOnlyList<ManaColor>? PendingCastColors
    {
        get => _object?.Cast?.PendingCastColors;
        private set => CastWrite.PendingCastColors = value;
    }

    /// <summary>
    /// Per-color multiplicity of mana actually spent to pay this card's cast
    /// cost. Where <see cref="PendingCastColors"/> records only the distinct
    /// <em>set</em> of colors (CR 702.44 / Sunburst — counters per color), this
    /// ledger preserves the <em>count</em> so an intervening-if can tell
    /// "{R}{R} was spent" from "{R}{G} was spent" (the hybrid Elemental
    /// Incarnation family — Vibrance / Wistfulness — keys off this).
    /// <para>
    /// Stamped by <see cref="Majik.Core.Game.TurnDriver"/> alongside
    /// <see cref="PendingCastColors"/>, computed by the same cross-spend pool
    /// diff in <see cref="Majik.Core.Costs.ManaPaymentResolver"/> (the
    /// per-color delta IS the count; the distinct set is just that delta
    /// collapsed to "> 0"). Colorless / generic mana is not colored and is
    /// never recorded. Only colors with a positive count appear as keys.
    /// Null when no cast has happened yet, or after the stamp is consumed /
    /// cleared. An empty (non-null) dictionary = cast but no colored mana
    /// spent.
    /// </para>
    /// </summary>
    public IReadOnlyDictionary<ManaColor, int>? PendingCastColorCounts
    {
        get => _object?.Cast?.PendingCastColorCounts;
        private set => CastWrite.PendingCastColorCounts = value;
    }

    /// <summary>Stamp the distinct colors paid for this card's cast.
    /// Called by <see cref="Majik.Core.Game.TurnDriver"/> right after
    /// the mana resolver commits payment. Empty list = no colored mana
    /// was spent (CR 702.44b — Sunburst yields zero counters in that
    /// case). Null is reserved for "no cast has happened yet"; pass an
    /// empty list to explicitly record "cast but no colors paid".
    /// <para>
    /// Back-compat overload for callers that only know the distinct colors
    /// (Sunburst-era tests). Each distinct color back-fills a count of 1 in
    /// <see cref="PendingCastColorCounts"/> — a color appearing in the
    /// distinct set implies at least one of it was spent — so the count
    /// ledger and the predicate (<see cref="SpentAtLeast"/>) stay consistent.
    /// Callers that know exact multiplicity should prefer
    /// <see cref="SetPendingCastColorCounts"/>.
    /// </para></summary>
    public void SetPendingCastColors(IReadOnlyList<ManaColor> colors)
    {
        if (colors == null) throw new ArgumentNullException(nameof(colors));
        PendingCastColors = colors;
        // Back-fill the count ledger: one per distinct color.
        var counts = new Dictionary<ManaColor, int>();
        foreach (var color in colors)
        {
            counts[color] = counts.TryGetValue(color, out var n) ? n + 1 : 1;
        }
        PendingCastColorCounts = counts;
    }

    /// <summary>Stamp the per-color spent-count ledger for this card's cast,
    /// and derive <see cref="PendingCastColors"/> (the distinct set, in
    /// canonical WUBRG order) from it. This is the authoritative stamp the
    /// mana resolver uses — it knows exact multiplicity. Only positive counts
    /// are retained; zero / negative entries are dropped. An empty dictionary
    /// records "cast but no colored mana spent" (both ledgers become empty,
    /// not null).</summary>
    public void SetPendingCastColorCounts(IReadOnlyDictionary<ManaColor, int> counts)
    {
        if (counts == null) throw new ArgumentNullException(nameof(counts));

        // Retain only positive counts; colorless/generic mana never reaches
        // here, but a defensive filter keeps the ledger meaningful.
        var ledger = new Dictionary<ManaColor, int>();
        foreach (var (color, n) in counts)
        {
            if (n > 0) ledger[color] = n;
        }
        PendingCastColorCounts = ledger;

        // Derive the distinct set in canonical WUBRG order (matches the
        // engine's color iteration order so Sunburst counter placement and
        // any existing consumer stay deterministic).
        var distinct = new List<ManaColor>(ledger.Count);
        foreach (var color in WubrgOrder)
        {
            if (ledger.ContainsKey(color)) distinct.Add(color);
        }
        PendingCastColors = distinct;
    }

    /// <summary>
    /// Intervening-if predicate "≥<paramref name="count"/> mana of
    /// <paramref name="color"/> was spent to cast this" — the gate the
    /// hybrid Elemental Incarnations read ("if {R}{R} was spent ...").
    /// Reads <see cref="PendingCastColorCounts"/>. Returns false when no
    /// cast has happened (null ledger). Mirrors how Sunburst ETB effects
    /// read the distinct set; designed to be wired as a
    /// <see cref="Majik.Core.Abilities.TriggeredAbility"/> intervening-if.
    /// </summary>
    /// <param name="count">Required multiplicity, must be ≥ 1 (asking for
    /// "at least 0" is degenerate and surfaces a caller mistake).</param>
    public bool SpentAtLeast(ManaColor color, int count)
    {
        if (count < 1)
            throw new ArgumentOutOfRangeException(
                nameof(count), count, "count must be ≥ 1.");

        return ObjectViews.Of(this, null).SpentAtLeast(color, count);
    }

    /// <summary>Canonical WUBRG color iteration order used to derive the
    /// distinct-color set from the count ledger.</summary>
    private static readonly ManaColor[] WubrgOrder =
    {
        ManaColor.White, ManaColor.Blue, ManaColor.Black,
        ManaColor.Red, ManaColor.Green,
    };

    /// <summary>Clear the stamped colors-paid ledger (both the distinct set
    /// and the count ledger). Called by any ETB consumer (e.g.
    /// SunburstFactory's ETB effect, or a conditional-ETB incarnation
    /// trigger) once it has used the value, so a later non-cast battlefield
    /// entry doesn't reuse it.</summary>
    public void ClearPendingCastColors()
    {
        PendingCastColors = null;
        PendingCastColorCounts = null;
    }

    /// <summary>
    /// CR 601.2h — the mana spent to cast this card: the units its
    /// payment spent, stamped as the spell is cast and kept by the permanent it
    /// becomes (CR 400.7d). The one record of it; every read of "mana spent to
    /// cast it" (<see cref="TotalManaSpentThisCast"/>,
    /// <see cref="SpentAtLeastTotal"/>) derives from it.
    /// <see cref="Majik.Core.Mana.ManaSpent.None"/> when it was not cast, or cast for free.
    /// </summary>
    public ManaSpent ManaSpent => _object?.Cast?.ManaSpent ?? ManaSpent.None;

    /// <summary>The total amount of mana spent to cast this (CR 601.2h): the
    /// total of <see cref="ManaSpent"/>. Life paid for Phyrexian mana, tapped
    /// creatures (convoke) and exiled cards (delve) are not mana, so they do
    /// not count.</summary>
    public int TotalManaSpentThisCast => ManaSpent.Total;

    /// <summary>Stamp the mana spent to cast this card, as the spell is cast
    /// (CR 601.2i).</summary>
    internal void SetManaSpent(ManaSpent spent)
    {
        ArgumentNullException.ThrowIfNull(spent);
        CastWrite.ManaSpent = spent;
    }

    /// <summary>
    /// Intervening-if predicate "≥<paramref name="amount"/> total mana was
    /// spent to cast this" (CR 601.2h / CR 603.4) — the gate the "if {N} or
    /// more mana was spent to cast it" payoffs read. Total-amount sibling of
    /// <see cref="SpentAtLeast(Majik.Core.ValueObjects.ManaColor,int)"/>
    /// (which gates on a single color's multiplicity). Reads
    /// <see cref="TotalManaSpentThisCast"/>; returns false when no mana was
    /// spent (free cast / no cast).
    /// </summary>
    /// <param name="amount">Required total, must be ≥ 1 (asking for "at least
    /// 0" is degenerate and surfaces a caller mistake).</param>
    public bool SpentAtLeastTotal(int amount)
    {
        if (amount < 1)
            throw new ArgumentOutOfRangeException(
                nameof(amount), amount, "amount must be ≥ 1.");

        return ObjectViews.Of(this, null).Cast.ManaSpent.Total >= amount;
    }

    /// <summary>
    /// CR 113.5 / CR 400.7 — persistent "this permanent was cast"
    /// marker. Stamped <c>true</c> by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> at the moment the
    /// spell is pushed onto the stack (any cost — printed, alternative,
    /// reduced, additional). Survives resolution so ETB-resident
    /// triggers ("when ~ enters, if you cast it, ...") and
    /// battlefield-entry replacements ("if a nontoken permanent would
    /// enter the battlefield and it wasn't cast, exile it instead" —
    /// Containment Priest, CR 614) can both read it.
    ///
    /// <para>Part of how the spell was cast: the permanent it becomes keeps it
    /// (CR 400.7d) and every other zone change ends it (CR 400.7).</para>
    ///
    /// <para>Non-cast battlefield entries (reanimation, Show and Tell, blink,
    /// token copies, Aether Vial, …) have it <c>false</c>.</para>
    ///
    /// <para>Mirrors <see cref="Majik.Core.Effects.ZoneMoveIntent.WasCast"/>,
    /// which is the in-flight intent-side mirror used by
    /// <see cref="ReplacementBus"/> consumers. The
    /// <see cref="Majik.Core.Services.ZoneService"/> populates that
    /// field from this property when building the intent for the
    /// Stack → Battlefield move, so any consumer that prefers the
    /// intent record (ContainmentPriest's replacement) and any
    /// consumer that prefers the live card field (TheOneRing's ETB
    /// gate) both see the same truth.</para>
    ///
    /// <para>Defaults to <c>false</c> so hand-built test cards without
    /// an explicit stamp are treated as non-cast.</para>
    /// </summary>
    public bool WasCast
    {
        get => _object?.Cast?.WasCast ?? false;
        private set => CastWrite.WasCast = value;
    }

    /// <summary>Stamp the cast marker. Called by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> immediately before
    /// the resolving spell is pushed onto the stack (CR 601.2i).</summary>
    public void SetWasCast(bool value)
    {
        WasCast = value;
    }

    /// <summary>Unset the mark.</summary>
    public void ClearWasCast()
    {
        WasCast = false;
    }

    /// <summary>
    /// CR 702.138b — "escaped" runtime sentinel propagated from the
    /// resolving <see cref="Majik.Core.Spells.Spell.WasCastForEscape"/>
    /// onto the card itself, so battlefield-resident triggers
    /// (Uro's "sacrifice it unless it escaped" trigger; future
    /// <em>escapes with [counters]</em> riders per CR 702.138c) can
    /// read the flag from the source card without plumbing the spell
    /// reference across the spell → permanent boundary. Stamped at
    /// cast time by <see cref="Majik.Core.Game.SpellCastFlow"/>; the
    /// permanent keeps it (CR 400.7d) and every other zone change ends
    /// it (CR 400.7).
    /// </summary>
    public bool WasCastForEscape
    {
        get => _object?.Cast?.WasCastForEscape ?? false;
        private set => CastWrite.WasCastForEscape = value;
    }

    /// <summary>Stamp the escape sentinel. Called by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> when the cast used
    /// an <see cref="Majik.Core.Costs.EscapeAlternativeCost"/>.</summary>
    public void SetWasCastForEscape(bool value)
    {
        WasCastForEscape = value;
    }

    /// <summary>
    /// CR 702.62a, 702.62d — records a cast made by the last-counter ability
    /// of suspend. That ability grants haste to a creature spell with the
    /// duration specified by <see cref="AbilityEffects.GrantUntilYouLoseControl"/>.
    ///
    /// <para>Mirrors <see cref="Majik.Core.Spells.Spell.WasCastFromSuspend"/>
    /// on the resolving stack object for resolve-body reads that don't
    /// have the spell reference handy.</para>
    ///
    /// <para>Part of how the spell was cast: the permanent it becomes keeps it
    /// (CR 400.7d) and every other zone change ends it (CR 400.7).</para>
    /// </summary>
    public bool WasCastFromSuspend
    {
        get => _object?.Cast?.WasCastFromSuspend ?? false;
        private set => CastWrite.WasCastFromSuspend = value;
    }

    /// <summary>Stamp the cast-from-suspend sentinel. Called by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> when the cast used a
    /// <see cref="Majik.Core.Costs.CastFromExileAlternativeCost"/> with
    /// <see cref="Majik.Core.Costs.CastFromExileAlternativeCost.IsSuspendCast"/>
    /// set.</summary>
    public void SetWasCastFromSuspend(bool value)
    {
        WasCastFromSuspend = value;
    }

    /// <summary>
    /// CR 601.2 / CR 113.5 — "cast from hand" runtime sentinel. Stamped
    /// <c>true</c> by <see cref="Majik.Core.Game.SpellCastFlow"/> when the
    /// resolving spell's source zone (the zone the card was in immediately
    /// before moving to the stack) was <see cref="Majik.Core.Zones.ZoneType.Hand"/>.
    /// Read by ETB intervening-if clauses that gate on the "if you cast it
    /// from your hand" branch — Bedlam Reveler's
    /// <c>"When this creature enters, if you cast it from your hand,
    /// discard your hand, then draw three cards."</c> is the canonical
    /// consumer, distinct from The One Ring's <see cref="WasCast"/> gate
    /// which fires on any cast (flashback / suspend / from-graveyard
    /// included).
    ///
    /// <para>Part of how the spell was cast: the permanent it becomes keeps it
    /// (CR 400.7d) and every other zone change ends it (CR 400.7).</para>
    ///
    /// <para>Mirrors <see cref="Majik.Core.Spells.Spell.WasCastFromHand"/>
    /// on the resolving stack object for resolve-body reads that don't
    /// have the spell reference handy.</para>
    ///
    /// <para>Defaults to <c>false</c> so hand-built test cards without an
    /// explicit stamp are treated as non-cast.</para>
    /// </summary>
    public bool WasCastFromHand
    {
        get => _object?.Cast?.WasCastFromHand ?? false;
        private set => CastWrite.WasCastFromHand = value;
    }

    /// <summary>Stamp the cast-from-hand sentinel. Called by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> immediately before the
    /// card moves Hand → Stack (CR 601.2i).</summary>
    public void SetWasCastFromHand(bool value)
    {
        WasCastFromHand = value;
    }

    /// <summary>
    /// CR 601.2 / CR 113.5 — "cast from library" sentinel. Stamped
    /// <c>true</c> by <see cref="Majik.Core.Game.SpellCastFlow"/> when the
    /// card's source zone at cast time was
    /// <see cref="Majik.Core.Zones.ZoneType.Library"/> (Future Sight, Narset,
    /// Possibility Storm, etc.). Read by ETB intervening-if clauses that
    /// gate on the "if you cast it from your library" branch — Fblthp, the
    /// Lost's ETB draw-2 rider is the canonical consumer.
    ///
    /// <para>Part of how the spell was cast: the permanent it becomes keeps it
    /// (CR 400.7d) and every other zone change ends it (CR 400.7).</para>
    ///
    /// <para>Mirrors <see cref="Majik.Core.Spells.Spell.WasCastFromLibrary"/>
    /// on the resolving stack object.</para>
    ///
    /// <para>Defaults to <c>false</c> so hand-built test cards without an
    /// explicit stamp are treated as non-library casts.</para>
    /// </summary>
    public bool WasCastFromLibrary
    {
        get => _object?.Cast?.WasCastFromLibrary ?? false;
        private set => CastWrite.WasCastFromLibrary = value;
    }

    /// <summary>Stamp the cast-from-library sentinel. Called by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> immediately before the
    /// card moves Library → Stack (CR 601.2i).</summary>
    public void SetWasCastFromLibrary(bool value)
    {
        WasCastFromLibrary = value;
    }

    /// <summary>
    /// CR 601.2 — this permanent was cast from a graveyard ("if ... you cast
    /// it from your graveyard": Prized Amalgam, Archfiend's Vessel). Stamped
    /// at every cast by <see cref="Majik.Core.Game.SpellCastFlow"/> (true from
    /// a graveyard, false from anywhere else); the permanent keeps it
    /// (CR 400.7d) like <see cref="WasCastFromLibrary"/>. Mirrors
    /// <see cref="Majik.Core.Spells.Spell.WasCastFromGraveyard"/>.
    /// </summary>
    public bool WasCastFromGraveyard
    {
        get => _object?.Cast?.WasCastFromGraveyard ?? false;
        private set => CastWrite.WasCastFromGraveyard = value;
    }

    internal void SetWasCastFromGraveyard(bool value) => WasCastFromGraveyard = value;

    /// <summary>
    /// CR 400.7 / CR 603.6a — "entered directly from library" sentinel.
    /// Stamped <c>true</c> by <see cref="Majik.Core.Services.ZoneService"/>
    /// when it observes a Library → Battlefield move where
    /// <see cref="WasCast"/> is <c>false</c> (i.e. the card was placed onto
    /// the battlefield without being cast — Glimpse of Nature style, Sneak
    /// Attack on a library-top card, etc.). Ends with that permanent
    /// (CR 400.7).
    ///
    /// <para>Pairs with <see cref="WasCastFromLibrary"/> to cover the full
    /// Fblthp, the Lost draw-2 condition: "If it entered from your library
    /// OR was cast from your library." A factory checks
    /// <c>WasCastFromLibrary || WasPlacedFromLibrary</c>.</para>
    ///
    /// <para>Defaults to <c>false</c>.</para>
    /// </summary>
    public bool WasPlacedFromLibrary
    {
        get => _object?.Cast?.WasPlacedFromLibrary ?? false;
        private set => CastWrite.WasPlacedFromLibrary = value;
    }

    /// <summary>Stamp the placed-from-library sentinel. Called by
    /// <see cref="Majik.Core.Services.ZoneService"/> when it observes a
    /// Library → Battlefield move without a cast marker.</summary>
    public void SetWasPlacedFromLibrary(bool value)
    {
        WasPlacedFromLibrary = value;
    }

    /// <summary>CR 702.33d. Whether this object was cast with at least one kicker.</summary>
    public bool WasKicked => TimesKicked > 0;

    /// <summary>CR 400.7d and 702.33d. The number of kickers announced for this object.</summary>
    public int TimesKicked => Kicks.Total;

    internal KickerChoices Kicks => _object?.Cast?.Kicks ?? default;

    internal void SetKicks(KickerChoices choices) => CastWrite.Kicks = choices;

    public void SetWasKicked(bool value) => SetKicks(value ? (WasKicked ? Kicks : new(1)) : default);

    public void SetTimesKicked(int times)
    {
        if (times < 0) throw new ArgumentOutOfRangeException(nameof(times));
        SetKicks(new(times));
    }

    /// <summary>
    /// CR 702.169 — "Bargain" runtime sentinel. Stamped <c>true</c> by
    /// <see cref="Majik.Core.Costs.BargainAdditionalCost.Pay"/> when the caster
    /// pays the optional bargain cost (sacrifice an artifact, enchantment, or
    /// token) as the spell is cast. Read by the resolving spell's effect body
    /// to branch on the "if this spell was bargained" rider.
    ///
    /// <para>Part of how the spell was cast: the permanent it becomes keeps it
    /// (CR 400.7d) and every other zone change ends it (CR 400.7).</para>
    /// </summary>
    public bool WasBargained
    {
        get => _object?.Cast?.WasBargained ?? false;
        private set => CastWrite.WasBargained = value;
    }

    /// <summary>Stamp the bargain sentinel. Called by
    /// <see cref="Majik.Core.Costs.BargainAdditionalCost.Pay"/> after the
    /// sacrifice is performed.</summary>
    public void SetWasBargained(bool value)
    {
        WasBargained = value;
    }

    /// <summary>Unset the mark.</summary>
    public void ClearWasBargained()
    {
        WasBargained = false;
    }

    /// <summary>CR 400.7d, 702.157b. This object's separately paid squad costs.</summary>
    internal ImmutableArray<SquadPayment> SquadPaid => _object?.Cast?.SquadPaid ?? [];

    internal void RecordSquadPayments(ImmutableArray<SquadPayment> paid)
    {
        if (!paid.IsEmpty) CastWrite.SquadPaid = paid;
    }

    /// <summary>CR 400.7d, 608.2h, 702.157b. The count for this instance on the exact entrant.</summary>
    internal int SquadPaidOn(ObjectRef? reference, SquadInstance instance)
    {
        if (reference is not { } named || named.CardId != Ref.CardId) return 0;
        var paid = named == Ref && Zone == ZoneType.Battlefield ? SquadPaid
            : Memory?.Of(named) is { Zone: ZoneType.Battlefield } departed ? ((IObjectView)departed).Cast.SquadPaid : [];
        foreach (var payment in paid)
            if (payment.Instance == instance) return payment.Times;
        return 0;
    }

    /// <summary>CR 400.7d and 702.175a. This object carries at least one Offspring payment.</summary>
    public bool WasOffspringPaid => _object?.Cast is { OffspringPaid.IsEmpty: false };

    internal void RecordOffspringPayment(OffspringPayment payment)
    {
        var cast = CastWrite;
        if (!cast.OffspringPaid.Contains(payment)) cast.OffspringPaid = cast.OffspringPaid.Add(payment);
    }

    /// <summary>CR 400.7d, 603.4, 608.2h and 702.175b. The exact entrant paid this ability's linked cost.</summary>
    internal bool PaidOffspringOn(ObjectRef? reference, OffspringPayment payment)
    {
        if (reference is not { } named || named.CardId != Ref.CardId) return false;
        if (named == Ref) return Zone == ZoneType.Battlefield
            && _object?.Cast is { } current && current.OffspringPaid.Contains(payment);
        return Memory?.Of(named) is { Zone: ZoneType.Battlefield } departed
            && ((IObjectView)departed).Cast.OffspringPaid.Contains(payment);
    }

    /// <summary>
    /// CR 702.117 — "Surge" runtime sentinel. Stamped <c>true</c> by
    /// <see cref="Majik.Core.Costs.SurgeAlternativeCost"/> at cast time
    /// (during <see cref="Majik.Core.Game.SpellCastFlow"/>'s alt-cost
    /// branch) when the caster pays the surge cost rather than the printed
    /// mana cost. Read by the resolving spell's effect body to branch on
    /// the "if its surge cost was paid" rider (Reckless Bushwhacker's
    /// haste + +1/+0 swarm rider is the canonical consumer).
    ///
    /// <para>Part of how the spell was cast: the permanent it becomes keeps it
    /// (CR 400.7d) and every other zone change ends it (CR 400.7).</para>
    /// </summary>
    public bool WasCastForSurge
    {
        get => _object?.Cast?.WasCastForSurge ?? false;
        private set => CastWrite.WasCastForSurge = value;
    }

    /// <summary>Stamp the surge sentinel. Called by
    /// <see cref="Majik.Core.Costs.SurgeAlternativeCost.OnResolved"/>
    /// (and mirrored at announce time by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> when the alt-cost is a
    /// Surge cost, so resolve-time reads see the flag).</summary>
    public void SetWasCastForSurge(bool value)
    {
        WasCastForSurge = value;
    }

    /// <summary>
    /// CR 601.2f — when this card is currently being cast as a spell, the
    /// set of targets the agent picked during target selection (one inner
    /// list per <see cref="Majik.Core.Game.TargetRequest"/>, mirroring
    /// <see cref="Majik.Core.Game.ChosenSpellParams.Targets"/>). Stamped by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> immediately after target
    /// collection so cost-calculation rules that depend on the chosen
    /// targets ("This spell costs {2} less to cast if it targets a blue
    /// spell." — Mystical Dispute) can read them. Null when the card is
    /// not actively being cast.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<object>>? PendingCastTargets
    {
        get => _object?.Spell?.PendingCastTargets;
        private set => SpellWrite.PendingCastTargets = value;
    }

    /// <summary>Stamp the chosen targets on this card. Called by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> right after target
    /// collection and before cost calculation, so a
    /// <see cref="Majik.Core.Costs.CostReductionAbility"/> on the card can
    /// reference the targets that have just been picked (e.g. Mystical
    /// Dispute's "costs {2} less if it targets a blue spell").</summary>
    public void SetPendingCastTargets(IReadOnlyList<IReadOnlyList<object>> targets)
    {
        PendingCastTargets = targets ?? throw new ArgumentNullException(nameof(targets));
    }

    /// <summary>Clear the stamped pending targets. Called by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> once the spell has been
    /// pushed onto the stack, so a later re-cast doesn't see stale
    /// targets.</summary>
    public void ClearPendingCastTargets()
    {
        PendingCastTargets = null;
    }

    /// <summary>
    /// CR 701.59 — "Gift" cast-time sentinel (Bloomburrow). Stamped
    /// <c>true</c> by <see cref="Majik.Core.Game.SpellCastFlow"/> when
    /// the caster opts into a gift promise during the cast flow.
    /// Resolve bodies of <see cref="Majik.Core.Spells.IGiftClause"/>
    /// implementors (e.g.
    /// <see cref="Majik.Core.CardData.Factories.IntoTheFloodMawFactory"/>)
    /// branch on this flag to apply the upgraded printed effect (Flood
    /// Maw's "instead return target nonland permanent"). Mirrors
    /// <see cref="Majik.Core.Spells.Spell.GiftRecipient"/> on the
    /// resolving spell for resolve-body reads that don't have the
    /// spell reference handy.
    ///
    /// <para>Part of how the spell was cast: the permanent it becomes keeps it
    /// (CR 400.7d) and every other zone change ends it (CR 400.7).</para>
    /// </summary>
    public bool HasGiftPromised
    {
        get => _object?.Cast?.HasGiftPromised ?? false;
        private set => CastWrite.HasGiftPromised = value;
    }

    /// <summary>Stamp the gift-promise sentinel. Called by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> when the caster
    /// opts into a cast-time gift promise.</summary>
    public void SetHasGiftPromised(bool value)
    {
        HasGiftPromised = value;
    }

    /// <summary>
    /// CR 711 — double-faced / transform card face tracker. Non-null on
    /// DFC cards; tracks which face (front / back) is currently active and
    /// exposes <see cref="Majik.Core.CardData.MDFCs.MdfcState.Transform"/>
    /// to flip between them. Null on single-faced cards.
    ///
    /// A transforming card supplies its back face's characteristics; while it
    /// is up the card reports them (<see cref="UpBackFace"/>).
    /// </summary>
    public Majik.Core.CardData.MDFCs.MdfcState? MdfcState
    {
        get => _mdfcState;
        set
        {
            if (_mdfcState is { } old)
            {
                old.AttachedPermanent = null;
                old.OnFaceChanged = null;
            }
            _mdfcState = value;
            // Installing or removing face state can also change the up face.
            (this as Permanent)?.ActiveEffects?.BumpGeneration();
            // A different printed face invalidates the layered characteristics.
            if (value != null && this is Permanent perm)
            {
                value.AttachedPermanent = perm;
                value.OnFaceChanged = () =>
                {
                    // CR 613.7g — a double-faced permanent receives a new
                    // timestamp each time it transforms or converts. (The face
                    // a card enters with, or has again once it has left, is no
                    // transformation of a permanent: CR 712.6a, 712.11a.)
                    perm.ActiveEffects?.BumpGeneration();
                    SyncTransientLoyalty(perm, value);
                };
                AttachBackFaceKeywords(value);
                // CR 711 — seed/clear the transient loyalty body for the
                // INITIAL face too (a permanent that enters already on its
                // planeswalker back, or has its state attached after a flip).
                SyncTransientLoyalty(perm, value);
            }
            (HeldBy as Zones.Zone)?.RefreshRuleKeywordCandidate(this);
        }
    }
    private Majik.Core.CardData.MDFCs.MdfcState? _mdfcState;

    /// <summary>
    /// CR 711 / 306.5b — keep a non-planeswalker permanent's transient loyalty
    /// body in sync with its active face. A creature-front transform DFC whose
    /// BACK face is a planeswalker (Ral, Monsoon Mage // Ral, Leyline Prodigy)
    /// gains a working loyalty body on flip and loses it on flip-back, so the
    /// loyalty-death SBA (CR 704.5j) and loyalty-removing damage apply to the
    /// back face without re-classing the runtime <see cref="Permanent"/> to a
    /// <see cref="Planeswalker"/>. A real <see cref="Planeswalker"/> instance
    /// holds authoritative loyalty itself and is left untouched.
    /// </summary>
    private static void SyncTransientLoyalty(
        Permanent perm, Majik.Core.CardData.MDFCs.MdfcState state)
    {
        if (perm is Planeswalker) return;
        var backLoyalty = state.BackFaceCharacteristics?.Loyalty;
        perm.SetTransientLoyalty(state.IsBackFace ? backLoyalty : null);
        SyncBackFaceLoyaltyAbilities(perm, state);
    }

    /// <summary>Loyalty abilities attached to this permanent by the back-face
    /// transform (CR 711 / 606). Tracked so flip-back detaches exactly the
    /// abilities flip attached — see <see cref="SyncBackFaceLoyaltyAbilities"/>.</summary>
    private readonly List<Majik.Core.Abilities.LoyaltyAbility> _backFaceLoyaltyAbilities = new();

    /// <summary>CR 711 / 606 — the back-face loyalty-ability detach ledger,
    /// surfaced read-only for the sim-clone fidelity check
    /// (<see cref="CloneForSim"/>): a creature-front DFC flipped to its
    /// planeswalker back must carry this list across the clone boundary so a
    /// subsequent flip-back in the sandbox detaches exactly the abilities the
    /// flip attached. Empty on every non-flipped permanent.</summary>
    internal IReadOnlyList<Majik.Core.Abilities.LoyaltyAbility> BackFaceLoyaltyAbilities
        => _backFaceLoyaltyAbilities;

    /// <summary>
    /// CR 711 / 606 — attach the back face's loyalty abilities ([+1]/[−2]/…)
    /// when a creature-front DFC transforms to its planeswalker back, and
    /// detach them on flip-back. The abilities are built against this
    /// permanent's Permanent-typed loyalty surface (4A) via
    /// <see cref="Majik.Core.CardData.OracleLoyaltyAbilityBinder.BindOracleText"/>,
    /// so they read/pay through its transient loyalty body without re-classing.
    /// No-op when the back face carries no oracle text (loyalty body + death
    /// still work via the transient surface). Idempotent: re-syncing the same
    /// face does not duplicate abilities.
    /// </summary>
    private static void SyncBackFaceLoyaltyAbilities(
        Permanent perm, Majik.Core.CardData.MDFCs.MdfcState state)
    {
        var shouldHave = state.IsBackFace
            && state.BackFaceCharacteristics is { Loyalty: not null }
            && !string.IsNullOrWhiteSpace(state.BackFaceCharacteristics.OracleText);

        var has = perm._backFaceLoyaltyAbilities.Count > 0;
        if (shouldHave == has) return; // already in the desired state

        if (shouldHave)
        {
            var controller = perm.Controller;
            if (controller == null) return; // can't bind effects without a controller
            var attached = Majik.Core.CardData.OracleLoyaltyAbilityBinder.BindOracleText(
                perm, state.BackFaceCharacteristics!.OracleText!, controller);
            perm._backFaceLoyaltyAbilities.AddRange(attached);
        }
        else
        {
            foreach (var ability in perm._backFaceLoyaltyAbilities)
                perm.RemoveAbility(ability);
            perm._backFaceLoyaltyAbilities.Clear();
        }
    }

    /// <summary>
    /// CR 716 — Adventure half descriptor. Non-null on adventurer cards
    /// (Bonecrusher Giant, Murderous Rider, Embereth Shieldbreaker, …);
    /// null on single-face cards. Attached by the card's factory at build
    /// time and read by <see cref="Majik.Core.Costs.AdventureAlternativeCost"/>
    /// when the caster picks the Adventure cast path.
    ///
    /// While exiled by a resolved Adventure (CR 716.3d), the printed-side
    /// "may cast from exile" permission is stamped on the card via the
    /// existing <see cref="GrantRuntimeExileCast"/> surface — same probe
    /// surface as Ragavan / Cascade — so no Adventure-specific cast-from-
    /// exile alt-cost is required.
    /// </summary>
    public Majik.Core.CardData.Adventures.AdventureSpec? AdventureSpec { get; set; }

    /// <summary>
    /// CR 105 / CR 111.4 / CR 903.4 — explicit colour identity for tokens
    /// (and any future card whose colour cannot be derived from its mana
    /// cost). Tokens have no printed mana cost so their colour is set by
    /// the effect that created them: "create a 2/2 green Cat creature
    /// token" stamps <c>{Green}</c> here. Null on normal cards (colour
    /// derives from <see cref="ManaCost"/> via
    /// <see cref="Majik.Core.Cards.CardColors.GetColors"/>); empty list is
    /// explicit "colourless" (CR 105.2c — Wurmcoil's Phyrexian Wurm
    /// tokens, Karn's Construct tokens). <see cref="CardColors.GetColors"/>
    /// honours this override when non-null; otherwise it falls back to the
    /// mana-cost pip scan.
    /// </summary>
    public IReadOnlyList<ValueObjects.ManaColor>? TokenColorsOverride { get; private set; }

    /// <summary>
    /// Stamp an explicit colour set on this card. Used by
    /// <see cref="Majik.Core.Tokens.TokenFactory.CreateOnBattlefield"/> to
    /// honour the printed colour of token-creation effects (Esika's Chariot's
    /// "green" Cats, Ocelot Pride's "white" Cats, Pact of the Titan's "red"
    /// Giant, Wurmcoil's "colourless" Wurms — empty list). Idempotent;
    /// later calls overwrite earlier ones. Should generally only be set
    /// once at token construction.
    /// </summary>
    public void SetTokenColors(IReadOnlyList<ValueObjects.ManaColor> colors)
    {
        if (colors == null) throw new ArgumentNullException(nameof(colors));
        TokenColorsOverride = colors;
    }

    /// <summary>
    /// CR 202.2 — printed color indicator (the round dot to the left of the
    /// type line). Some cards' color is determined by a color indicator
    /// instead of (or in addition to) their mana cost: Dryad Arbor (Land
    /// Creature with empty mana cost and a green indicator), Devoid cards
    /// (e.g. Eldrazi Skyspawner — printed with a colored mana symbol but
    /// the colorless indicator overrides), the back faces of double-faced
    /// cards (Garruk Relentless // Garruk, the Veil-Cursed back-face),
    /// etc. When this list is non-null, <see cref="CardColors.GetColors"/>
    /// unions its entries with the mana-cost-pip-derived colors so the
    /// color predicate is correct for tutors and color-matters effects
    /// (Green Sun's Zenith, Summoner's Pact, Hibernation, etc.).
    /// <para>Null means "no color indicator was printed" — the default; the
    /// card's color is whatever the mana cost says (the existing behavior
    /// for every non-indicator card). An empty list is explicit "color
    /// indicator overrides to colorless" (the Devoid path — the indicator
    /// rule strips all colors regardless of mana symbols).</para>
    /// </summary>
    public IReadOnlyList<ValueObjects.ManaColor>? ColorIndicator { get; private set; }

    /// <summary>
    /// CR 702.114 — Devoid. "[This card] is colorless." When true,
    /// <see cref="Majik.Core.Cards.CardColors.GetColors"/> returns the
    /// empty set regardless of the mana-cost pips. Set by named-card
    /// factories that print the Devoid keyword (Eldrazi Skyspawner,
    /// Sowing Mycospawn, Ulamog's Reclaimer, the Battle for Zendikar /
    /// Oath of the Gatewatch Devoid Eldrazi cycle). Independent of
    /// <see cref="ColorIndicator"/> — Devoid is the printed keyword that
    /// strips colors; the color indicator is an unrelated CR 202.2c
    /// mechanism (Dryad Arbor's green indicator on an empty cost).
    /// <para>Default <c>false</c>; non-Devoid cards keep the mana-cost
    /// pip scan path.</para>
    /// </summary>
    public bool IsDevoid { get; private set; }

    /// <summary>Stamp the Devoid keyword on this card. Called by the
    /// named-card factory for any Devoid Eldrazi. Idempotent; later
    /// calls overwrite earlier ones.</summary>
    public void SetDevoid(bool value)
    {
        IsDevoid = value;
    }

    /// <summary>
    /// Stamp a printed color indicator on this card. Called by
    /// <see cref="Majik.Core.CardData.ScryfallCardFactory.Create"/> (when
    /// the seed row's <c>Colors</c> field carries colors not derivable
    /// from the mana cost — Dryad Arbor's <c>colors:["G"]</c> with empty
    /// mana cost) and by <see cref="Majik.Core.CardData.Definitions.CardDefinitionFactory"/>
    /// (when the JSON card definition explicitly stamps a
    /// <c>colorIndicator</c>). Idempotent; later calls overwrite earlier
    /// ones.
    /// </summary>
    public void SetColorIndicator(IReadOnlyList<ValueObjects.ManaColor> colors)
    {
        if (colors == null) throw new ArgumentNullException(nameof(colors));
        ColorIndicator = colors;
    }

    public Card(string name, string manaCost = "", IEnumerable<CardType>? cardTypes = null, IEnumerable<CardSupertype>? supertypes = null, IEnumerable<CardSubtype>? subtypes = null)
    {
        InstanceId = DeterministicIdScope.NewCardId();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Card name cannot be null or empty", nameof(name));
        }

        PrintedName = name;
        _printedManaCost = manaCost;
        _printedManaCostValue = ValueObjects.ManaCost.Parse(manaCost);
        _zone = ZoneType.Library;
        _controller = null;

        if (cardTypes != null)
        {
            _cardTypes.AddRange(cardTypes);
        }

        if (supertypes != null)
        {
            _supertypes.AddRange(supertypes);
        }

        if (subtypes != null)
        {
            _subtypes.AddRange(subtypes);
        }
    }

    /// <summary>
    /// Simulation copy constructor. Creates a new Card object that:
    ///   - preserves the SAME <see cref="InstanceId"/> (so attachment / stack
    ///     re-linking by InstanceId works in later passes);
    ///   - shares all static DEFINITION data (Name, ManaCost, types, abilities,
    ///     RestrictedCastZones) by reference — no re-parsing;
    ///   - copies the current <see cref="ObjectState"/> and the card-level
    ///     runtime state.
    /// Owner and Controller are deliberately NOT copied here; they must be
    /// re-linked through the PlayerMap in a later pass (the clone player
    /// objects are different instances from the originals).
    /// </summary>
    protected Card(Card src)
    {
        // Preserve the ID sequence of copies as well as the original object's identity.
        _ = DeterministicIdScope.NewId();
        InstanceId = src.InstanceId;
        _nextTriggerSlot = src._nextTriggerSlot;

        // -- definition data: shared by reference (immutable after construction) --
        PrintedName = src.PrintedName;
        _printedManaCost = src._printedManaCost;
        _printedManaCostValue = src._printedManaCostValue;
        SplitSpec = src.SplitSpec;
        _splitCombinedCost = src._splitCombinedCost;
        // CR 400.7 — the whole of the current object. Before MdfcState: its
        // setter writes to it.
        _object = src._object?.CopyFor(this as Permanent);
        // CR 712.6a — a sim clone of a back-face object stands for the clone of
        // its card (GameStateCloner clones it; the rebinder re-points this).
        BackFaceOf = src.BackFaceOf;
        // Share the read-only lists directly — they are definition data and are
        // never mutated after card construction in production code.
        _cardTypes.AddRange(src._cardTypes);
        _supertypes.AddRange(src._supertypes);
        _subtypes.AddRange(src._subtypes);
        _abilities.AddRange(src._abilities);           // abilities are shared refs
        _restrictedCastZones.AddRange(src._restrictedCastZones);
        _castTimingRestriction = src._castTimingRestriction; // definition data — shared ref

        // CR 604.3 off-battlefield CDA — definition data, never mutated after
        // construction; share the sets by reference (same posture as _cardTypes).
        _offBattlefieldTypes = src._offBattlefieldTypes;
        _offBattlefieldSubtypes = src._offBattlefieldSubtypes;
        OffBattlefieldPower = src.OffBattlefieldPower;
        OffBattlefieldToughness = src.OffBattlefieldToughness;

        // -- scalar runtime state --
        _zone = src._zone;
        ZoneChangeCount = src.ZoneChangeCount;
        Timestamp = src.Timestamp;
        // CR 800.4a, 800.4d: what still names a card that left with its owner names one that cannot come back.
        HasLeftTheGame = src.HasLeftTheGame;
        // Owner / Controller re-linked later via PlayerMap pass.
        _controller = null;

        IsVanillaShell = src.IsVanillaShell;
        IsDevoid = src.IsDevoid;
        ColorIndicator = src.ColorIndicator;           // immutable list ref
        TokenColorsOverride = src.TokenColorsOverride; // immutable list ref
        AdventureSpec = src.AdventureSpec;             // definition ref
        PrintedBuild = src.PrintedBuild;
        _legacyPrint = src._legacyPrint;
        // CR 711 / 606 — back-face loyalty-ability DETACH LEDGER. _abilities is
        // shared by reference above, so the back face's LoyaltyAbility refs are
        // already present in the clone's ability list; this ledger must travel
        // with them so a flip-BACK inside the MCTS sandbox detaches exactly the
        // abilities the flip attached (an empty ledger would leave them stuck
        // on). Share the same refs (same posture as _abilities) — the ledger is
        // a subset of the shared ability list, never a separately-mutated copy.
        // Pairs with the _mdfcState clone below (same clone class:
        // v1-deferrals backface-loyalty-not-copied-on-cloneforsim).
        // preserves: _backFaceLoyaltyAbilities (back-face loyalty detach ledger).
        _backFaceLoyaltyAbilities.AddRange(src._backFaceLoyaltyAbilities);
        CopyFaceStateFrom(src); // before MdfcState: its setter must not re-add the keywords

        // CR 711 — transform/MDFC face tracker. Thread the face STATE across the
        // clone boundary so a sim clone (the MCTS determinized search) can model
        // a transform: the clone carries the same active face (IsBackFace) and a
        // working Transform() that flips it. We reconstruct a FRESH MdfcState
        // (shared immutable face definition data; same IsBackFace) and assign it
        // THROUGH the property setter below — not the backing field — so the
        // setter re-wires the face-change notification to THIS clone's ContinuousEffectsService
        // + transient-loyalty surface (the source state's callback closes over
        // the ORIGINAL permanent and must not leak into the clone).
        //
        // The setter also re-syncs the back-face loyalty body + abilities. The
        // detach ledger (_backFaceLoyaltyAbilities) is already populated by the
        // copy above, so SyncBackFaceLoyaltyAbilities's idempotency guard
        // (shouldHave == has) short-circuits — no double-attach, no Controller
        // needed (Controller is re-linked in a later pass). SetTransientLoyalty
        // is re-applied to the same value Permanent's ctor already copied.
        if (src._mdfcState is { } srcMdfc)
        {
            MdfcState = srcMdfc.CloneForSim();
        }

        // printed costs
        PrintedFlashback = src.PrintedFlashback;        // printed flashback (CR 702.34a)
        PrintedSuspend = src.PrintedSuspend;            // printed suspend (CR 702.62a)
        PrintedDiscardCast = src.PrintedDiscardCast;
        PrintedHarmonize = src.PrintedHarmonize;        // printed harmonize (CR 702.180a)
        PrintedSquad = src.PrintedSquad;
        UnreadSquadCost = src.UnreadSquadCost;
        PrintedOffspring = src.PrintedOffspring;
        PrintedKickers = src.PrintedKickers;             // printed kicker (CR 702.33a)
        DefaultChosenColor = src.DefaultChosenColor;
        PrintedTurnPrice = src.PrintedTurnPrice;
        PrintedGraveyardKeyword = src.PrintedGraveyardKeyword;
        PrintedEscape = src.PrintedEscape;              // printed escape (CR 702.138a)
        PrintedGraveyardCastCost = src.PrintedGraveyardCastCost; // printed graveyard cast (CR 601.3)
        PaymentWish = src.PaymentWish;                  // what it reads of its payment (CR 601.2h)
        IsCardCopy = src.IsCardCopy;                    // a cast copy of a card (CR 707.12)
        PrintedDiscardedThisTurnCost = src.PrintedDiscardedThisTurnCost; // printed discard-gated cost (CR 118.9)
        PrintedSplice = src.PrintedSplice;              // printed splice onto Arcane (CR 702.47a)
        PrintedAlternativeCost = src.PrintedAlternativeCost; // printed "rather than pay this spell's mana cost" (CR 118.9)
        UnreadAlternativeCost = src.UnreadAlternativeCost;
        MiracleCost = src.MiracleCost;                  // printed miracle cost (CR 702.94)

        Intensity = src.Intensity;
        SelfManagesEntersWithCounters = src.SelfManagesEntersWithCounters;
    }

    /// <summary>
    /// Clone this card for sandbox simulation. Returns a new object with the
    /// same <see cref="InstanceId"/>, shared definition data, and copied runtime
    /// state. Concrete subclasses override this to include their own state.
    /// </summary>
    internal virtual Card CloneForSim() => throw new NotSupportedException(
        $"{GetType().Name} does not yet implement CloneForSim(). Add a copy constructor.");

    /// <summary>
    /// CR 601.2a / CR 117.6 — zones from which this card can't be cast as
    /// a spell, baked onto the card itself (printed restriction, not an
    /// external rules attachment). The canonical consumer is Hogaak,
    /// Arisen Necropolis ("Hogaak, Arisen Necropolis can't be cast from
    /// your hand."): the factory stamps <c>ZoneType.Hand</c> here, and
    /// <see cref="Majik.Core.Rules.ActionValidator.ValidateAction"/>
    /// rejects a <see cref="Majik.Core.Rules.CastSpellAction"/> whose
    /// <see cref="Majik.Core.Rules.CastSpellAction.FromZone"/> matches.
    ///
    /// <para>Inverse of <see cref="Majik.Core.Rules.CastingRestrictions.MustCastFromHand"/>
    /// (Drannith Magistrate's "your opponents can't cast spells from
    /// anywhere other than their hands"): that restriction is keyed by
    /// the casting player and allows only Hand; this list is keyed by
    /// the card and forbids the listed zones. Both gates run
    /// independently and either can reject a cast.</para>
    ///
    /// <para>Empty for the overwhelming majority of cards; populated only
    /// by named-card factories that print a zone-of-cast restriction.</para>
    /// </summary>
    public IReadOnlyList<ZoneType> RestrictedCastZones => _restrictedCastZones.AsReadOnly();

    /// <summary>
    /// Add <paramref name="zone"/> to the list of zones this card can't be
    /// cast from. Idempotent — adding the same zone twice is a no-op.
    /// Called by named-card factories at card construction (e.g.
    /// <see cref="Majik.Core.CardData.Factories.HogaakFactory.Create"/>
    /// stamps <c>ZoneType.Hand</c>).
    /// </summary>
    public void AddRestrictedCastZone(ZoneType zone)
    {
        if (!_restrictedCastZones.Contains(zone))
        {
            _restrictedCastZones.Add(zone);
        }
    }

    /// <summary>
    /// CR 601.3 — the card's SELF-imposed cast-timing restriction predicate, or
    /// null when the card carries none. When non-null, the cast-legality gate
    /// (<see cref="Majik.Core.Game.SpellCastFlow"/> and
    /// <see cref="Majik.Core.Rules.ActionValidator"/>) invokes it with the live
    /// step (<see cref="Majik.Core.Game.GameContext.CurrentPhase"/>) and rejects
    /// the cast when it returns false.
    ///
    /// <para>The canonical consumer is Berserk ("Cast this spell only before the
    /// combat damage step."): its factory stamps a predicate that returns true
    /// for every step strictly before <see cref="StepStateType.CombatDamage"/>
    /// in turn order. Distinct from the OPPONENT-imposed static restrictions in
    /// <see cref="Majik.Core.Rules.CastingRestrictions"/> (Meddling Mage,
    /// Teferi) — those are keyed by player or card name; this one is baked onto
    /// the card and keyed off the live turn step.</para>
    /// </summary>
    public Func<StepStateType, bool>? CastTimingRestriction
    {
        get
        {
            if (_pendingBehaviour is not null) MaterializeBehaviour();
            return HasFaceDownCastFace ? null : _castTimingRestriction;
        }
    }

    /// <summary>
    /// Bake a SELF cast-timing restriction onto this card (CR 601.3). The
    /// supplied predicate returns true when the card MAY be cast during the
    /// given live step. Called by named-card factories at construction (e.g.
    /// <see cref="Majik.Core.CardData.Factories.BerserkFactory"/> restricts
    /// casting to steps before the combat damage step). Last writer wins —
    /// a card prints at most one self-timing clause.
    /// </summary>
    public void SetCastTimingRestriction(Func<StepStateType, bool> predicate)
    {
        _castTimingRestriction = predicate ?? throw new ArgumentNullException(nameof(predicate));
    }

    // Cached live AsReadOnly wrapper — see CardTypes for rationale. Add/Remove
    // mutate the BACKING list, so the cached view always reflects them.
    [NotCopied(CopyRule.Remade, "A lazy view of this card's own abilities (#4148).", ReadBy = nameof(Abilities))]
    private System.Collections.ObjectModel.ReadOnlyCollection<IAbility>? _abilitiesView;

    /// <summary>
    /// The abilities this card has (activated, triggered, static, mana): those of the face that is up,
    /// less the ones a permanent has lost (CR 613.1f).
    /// </summary>
    public IReadOnlyList<IAbility> Abilities
    {
        get
        {
            if (HasFaceDownCastFace) return Array.Empty<IAbility>();
            if (_pendingBehaviour is not null) MaterializeBehaviour();
            var permanent = this as Permanent;
            if (permanent?.ActiveEffects is { } effects) effects.SyncSelfAbilityGrants(permanent);
            var loss = permanent?.CurrentAbilityLoss();
            var abilities = loss is null ? AbilitiesOnUpFace : AbilitiesLeftBy(loss);
            return permanent?.ActiveEffects is { } layers
                ? layers.ApplySelfGrantedKeywordChanges(permanent, abilities)
                : abilities;
        }
    }

    // Apart from the getter, which is read constantly: a lambda there would allocate on every read.
    private IReadOnlyList<IAbility> AbilitiesLeftBy(Majik.Core.Effects.AbilityLoss loss) =>
        _abilities.Where(a => IsOnShownFace(a) && !loss.Takes(a)).ToList().AsReadOnly();

    /// <summary>
    /// Attach an ability to this card. Used during card construction or by effects
    /// that grant abilities.
    /// </summary>
    public void AddAbility(IAbility ability)
    {
        if (ability == null)
        {
            throw new ArgumentNullException(nameof(ability));
        }

        if (ability is StackActivation)
            throw new ArgumentException("An activation on the stack cannot be attached to a card.", nameof(ability));

        if (_pendingBehaviour is not null) MaterializeBehaviour();
        _abilities.Add(ability);
        if (Keywords.RuleKeywords.Of(KeywordAbility.NameOf(ability)) != Keywords.RuleKeyword.None)
            (HeldBy as Zones.Zone)?.RefreshRuleKeywordCandidate(this);
        if (this is Permanent ascendant && Keywords.AscendRules.IsMarker(ability))
            (ascendant.ActiveEffects ?? Owner?.Game?.Services.Effects)?.NotePossibleAscend();
        if (ability is ConditionalSelfGrant grant && this is Permanent bearer)
        {
            (_selfGrants ??= []).Add(grant);
            SelfGrantService(bearer)?.UpdateSelfGrant(bearer, grant);
        }
        // CR 613 — the layer pipeline seeds chars.Keywords from this card's
        // KeywordAbility markers, and Layer-6 ability grants attach markers
        // here as a side effect of Compute. Invalidate so the next Compute
        // re-seeds with the freshly-attached ability (when wired).
        if (this is Permanent p) p.ActiveEffects?.BumpGeneration();
    }

    /// <summary>
    /// Remove a previously-added ability from this card. Returns true if the
    /// ability was attached and is now removed. Used by aura / equipment
    /// lifecycle binders that grant an ability on attach and revoke it when
    /// the aura leaves the battlefield or is detached (CR 303.4 / 613.1f).
    /// </summary>
    public bool RemoveAbility(IAbility ability)
    {
        if (ability == null)
        {
            throw new ArgumentNullException(nameof(ability));
        }

        if (_pendingBehaviour is not null) MaterializeBehaviour();
        var removed = _abilities.Remove(ability);
        if (removed && Keywords.RuleKeywords.Of(KeywordAbility.NameOf(ability)) != Keywords.RuleKeyword.None)
            (HeldBy as Zones.Zone)?.RefreshRuleKeywordCandidate(this);
        if (removed && ability is ConditionalSelfGrant grant && this is Permanent bearer)
        {
            _selfGrants?.Remove(grant);
            SelfGrantService(bearer)?.UpdateSelfGrant(bearer, grant, removing: true);
        }
        // CR 613 — see AddAbility: revoking a granted marker must re-seed.
        if (removed && this is Permanent p) p.ActiveEffects?.BumpGeneration();
        return removed;
    }

    /// <summary>
    /// #3840 — set the printed mana cost (CR 202.1) from the card data after a
    /// factory built the card with its own. Everything that reads the cost
    /// (<see cref="ManaCost"/>, <see cref="ManaCostValue"/>, and through them
    /// cost reductions and colour, CR 105.2) sees the printed one.
    /// </summary>
    internal void SetPrintedManaCost(string manaCost)
    {
        _printedManaCost = manaCost ?? "";
        _printedManaCostValue = ValueObjects.ManaCost.Parse(_printedManaCost);
        if (this is Permanent p) p.ActiveEffects?.BumpGeneration();
    }

    /// <summary>#3840 — remove a card type a factory gave the card that it
    /// does not print (CR 205.2a).</summary>
    internal void RemoveCardType(CardType type)
    {
        if (_cardTypes.Remove(type) && this is Permanent p) p.ActiveEffects?.BumpGeneration();
    }

    /// <summary>#3840 — replace the printed supertypes (CR 205.4) with the
    /// card data's.</summary>
    internal void SetPrintedSupertypes(IEnumerable<CardSupertype> supertypes)
    {
        _supertypes.Clear();
        _supertypes.AddRange(supertypes.Distinct());
        if (this is Permanent p) p.ActiveEffects?.BumpGeneration();
    }

    /// <summary>#3840 — replace the printed subtypes (CR 205.3) with the
    /// card data's.</summary>
    internal void SetPrintedSubtypes(IEnumerable<CardSubtype> subtypes)
    {
        _subtypes.Clear();
        _subtypes.AddRange(subtypes.Distinct());
        if (this is Permanent p) p.ActiveEffects?.BumpGeneration();
    }

    /// <summary>
    /// Add an extra card type after construction. Used by named-card factories
    /// that build multi-type permanents (e.g. Artifact Creature) where the
    /// primary concrete subclass only registers its own type.
    /// </summary>
    internal void AddCardType(CardType type)
    {
        if (!_cardTypes.Contains(type))
            _cardTypes.Add(type);
    }

    /// <summary>
    /// CR 205.4 — add a printed supertype after construction. Used by
    /// named-card factories / designations that grant a supertype to a card
    /// (e.g. the Ring-bearer "is legendary" clause routes through this and a
    /// <see cref="Majik.Core.Effects.TypeEffects.GrantSupertype"/>). Idempotent —
    /// adding the same supertype twice is a no-op. Invalidates the layer-
    /// system cache so the next Compute re-seeds the effective supertype set.
    /// </summary>
    internal void AddSupertype(CardSupertype supertype)
    {
        if (!_supertypes.Contains(supertype))
        {
            _supertypes.Add(supertype);
            // CR 613.1d — the layer pipeline seeds chars.Supertypes from this
            // list; a printed-supertype mutation must re-seed.
            if (this is Permanent p) p.ActiveEffects?.BumpGeneration();
        }
    }

    /// <summary>
    /// CR 205.3 — add a printed subtype after construction. Used by named-card
    /// factories that materialise a base shape from an embedded JSON
    /// definition and then stamp additional printed subtypes (e.g. the
    /// Changeling subtype set — Unsettled Mariner / Mutable Explorer). CR
    /// 702.73a: Changeling is every creature type everywhere, so the
    /// changeling subtype list is modelled as printed subtypes rather than a
    /// continuous effect. Idempotent — adding the same subtype twice is a
    /// no-op. Invalidates the layer-system cache so the next Compute re-seeds
    /// the effective subtype set.
    /// </summary>
    internal void AddSubtype(CardSubtype subtype)
    {
        if (!_subtypes.Contains(subtype))
        {
            _subtypes.Add(subtype);
            // CR 613.1d — the layer pipeline seeds chars.Subtypes from this
            // list; a printed-subtype mutation must re-seed.
            if (this is Permanent p) p.ActiveEffects?.BumpGeneration();
        }
    }

    /// <summary>Whether the card's own subtypes, those layer 4 starts from, hold every one of
    /// <paramref name="subtypes"/>: what the card was built with, not what it is now.</summary>
    internal bool IsBuiltWithSubtypes(IReadOnlyList<CardSubtype> subtypes) =>
        _subtypes.Count >= subtypes.Count && new HashSet<CardSubtype>(_subtypes).IsSupersetOf(subtypes);

    /// <summary><see cref="AddSubtype"/> for many at once: one pass over a set, and one re-seed (CR 613.1d). A
    /// changeling takes every creature type (<see cref="Changeling"/>).</summary>
    internal void AddSubtypes(IReadOnlyList<CardSubtype> subtypes)
    {
        var held = new HashSet<CardSubtype>(_subtypes);
        var count = held.Count;
        foreach (var subtype in subtypes)
            if (held.Add(subtype)) _subtypes.Add(subtype);
        if (held.Count != count && this is Permanent p) p.ActiveEffects?.BumpGeneration();
    }

    /// <summary>
    /// CR 604.3 — power this card has while it is NOT on the battlefield, as a
    /// consequence of an off-battlefield characteristic-defining ability (e.g.
    /// Grist, the Hunger Tide is a 1/1 in every zone except the battlefield).
    /// Null when the card has no such off-battlefield body (the common case).
    /// Consumers that read a card's P/T off the battlefield should prefer this
    /// when set and the card is off the battlefield; on the battlefield it is
    /// ignored (Grist is only a Planeswalker there, with no creature body).
    /// </summary>
    public int? OffBattlefieldPower { get; private set; }

    /// <summary>CR 604.3 — toughness companion to <see cref="OffBattlefieldPower"/>.</summary>
    public int? OffBattlefieldToughness { get; private set; }

    internal readonly record struct OffBattlefieldCharacteristics(
        ImmutableArray<CardType> Types, ImmutableArray<CardSubtype> Subtypes, int? Power, int? Toughness);

    /// <summary>CR 604.3, 707.2. Keep the zone-conditional part of an object's copiable values separate from its battlefield face.</summary>
    internal OffBattlefieldCharacteristics? CaptureOffBattlefieldCharacteristics() =>
        _offBattlefieldTypes is null && _offBattlefieldSubtypes is null
            && OffBattlefieldPower is null && OffBattlefieldToughness is null
            ? null
            : new([.. _offBattlefieldTypes ?? []], [.. _offBattlefieldSubtypes ?? []],
                OffBattlefieldPower, OffBattlefieldToughness);

    /// <summary>
    /// CR 604.3 — declare the characteristics this card gains ONLY while it is
    /// not on the battlefield (a zone-conditional characteristic-defining
    /// ability). Used by named-card factories such as
    /// Grist, the Hunger Tide ("As long as
    /// Grist isn't on the battlefield, it's a 1/1 Insect creature in addition to
    /// its other types"). The granted types/subtypes are reported by
    /// <see cref="HasType"/> / <see cref="HasSubtype"/> in every zone except the
    /// battlefield; the optional power/toughness are exposed via
    /// <see cref="OffBattlefieldPower"/> / <see cref="OffBattlefieldToughness"/>
    /// for the same zones. This is a printed characteristic (CDA), not a
    /// continuous effect, so it lives on the card rather than the layer system —
    /// CDAs that depend on a card's zone apply in all zones (CR 604.3), unlike
    /// ordinary continuous effects which only function on the battlefield.
    ///
    /// <para>General by design (any off-battlefield CDA card could reuse it) but
    /// only Grist uses it today. Idempotent-ish: a second call replaces the
    /// previously declared characteristics.</para>
    /// </summary>
    /// <param name="types">Card types granted off the battlefield (e.g. Creature).</param>
    /// <param name="subtypes">Subtypes granted off the battlefield (e.g. Insect).</param>
    /// <param name="power">Power off the battlefield, if the CDA stamps a body.</param>
    /// <param name="toughness">Toughness off the battlefield, if the CDA stamps a body.</param>
    public void SetOffBattlefieldCharacteristics(
        IEnumerable<CardType>? types = null,
        IEnumerable<CardSubtype>? subtypes = null,
        int? power = null,
        int? toughness = null)
    {
        _offBattlefieldTypes = types is null ? null : new HashSet<CardType>(types);
        _offBattlefieldSubtypes = subtypes is null ? null : new HashSet<CardSubtype>(subtypes);
        OffBattlefieldPower = power;
        OffBattlefieldToughness = toughness;
    }

    /// <summary>CR 604.3 / 113.6 — the printed types plus those an off-battlefield
    /// characteristic-defining ability grants while the card is not on the
    /// battlefield (Grist, the Hunger Tide). The common card has none: the cached
    /// printed view is returned.</summary>
    private IReadOnlyList<CardType> EffectiveCardTypes()
    {
        var offBf = _offBattlefieldTypes;
        if (offBf is null || _zone == ZoneType.Battlefield) return _cardTypesView ??= _cardTypes.AsReadOnly();
        return _cardTypes.Concat(offBf.Where(t => !_cardTypes.Contains(t))).ToList();
    }

    /// <summary>The printed card types, without any an off-battlefield ability
    /// grants (<see cref="CardTypes"/> includes those off the battlefield).</summary>
    public IReadOnlyList<CardType> PrintedCardTypes => ShowsFaceDown ? FaceDownTypes : SelectedPrint is { } selected ? selected.TypeLine.SelectMany(p => p.Types).Distinct().ToArray() : UpBackFace?.Types ?? (_cardTypesView ??= _cardTypes.AsReadOnly());

    /// <summary>The printed subtypes; see <see cref="PrintedCardTypes"/>.</summary>
    public IReadOnlyList<CardSubtype> PrintedSubtypes => ShowsFaceDown ? Array.Empty<CardSubtype>() : SelectedPrint is { } selected ? selected.TypeLine.SelectMany(p => p.Subtypes).Distinct().ToArray() : UpBackFace?.Subtypes ?? (_subtypesView ??= _subtypes.AsReadOnly());

    /// <summary>Subtype companion to <see cref="EffectiveCardTypes"/>.</summary>
    private IReadOnlyList<CardSubtype> EffectiveSubtypes()
    {
        var offSub = _offBattlefieldSubtypes;
        if (offSub is null || _zone == ZoneType.Battlefield) return _subtypesView ??= _subtypes.AsReadOnly();
        return _subtypes.Concat(offSub.Where(t => !_subtypes.Contains(t))).ToList();
    }

    public bool HasType(CardType type)
    {
        if (ShowsFaceDown) return type == CardType.Creature;
        if (SelectedPrint is { } selected) return selected.TypeLine.Any(p => p.Types.Contains(type));
        // CR 709.3a / 716.3b — a spell cast as a face has only its types.
        if (FaceBeingCast is { } face) return face.CardTypes.Contains(type);
        if (UpBackFace is { } back) return back.Types.Contains(type);
        if (_cardTypes.Contains(type)) return true;
        // CR 604.3 — a characteristic-defining ability that grants extra types
        // only while the card is NOT on the battlefield (e.g. Grist, the Hunger
        // Tide: "As long as Grist isn't on the battlefield, it's a 1/1 Insect
        // creature in addition to its other types"). The common path (no
        // off-battlefield characteristics) is unaffected — the null check below
        // short-circuits before any further work.
        var offBf = _offBattlefieldTypes;
        return offBf != null && _zone != ZoneType.Battlefield && offBf.Contains(type);
    }

    public bool HasSupertype(CardSupertype supertype)
    {
        if (ShowsFaceDown) return false;
        if (SelectedPrint is { } selected) return selected.TypeLine.Any(p => p.Supertypes.Contains(supertype));
        if (FaceBeingCast != null) return false;
        return Supertypes.Contains(supertype);
    }

    public bool HasSubtype(CardSubtype subtype)
    {
        if (ShowsFaceDown) return false;
        if (SelectedPrint is { } selected) return selected.TypeLine.Any(p => p.Subtypes.Contains(subtype));
        if (FaceBeingCast is { } face) return face.Subtypes.Contains(subtype);
        if (UpBackFace is { } back) return back.Subtypes.Contains(subtype);
        if (_subtypes.Contains(subtype)) return true;
        // CR 604.3 — see HasType. Off-battlefield CDAs may also grant subtypes
        // (Grist is an Insect off the battlefield). Same cheap short-circuit.
        var offSub = _offBattlefieldSubtypes;
        return offSub != null && _zone != ZoneType.Battlefield && offSub.Contains(subtype);
    }

    public override string ToString()
    {
        return Name;
    }
}
