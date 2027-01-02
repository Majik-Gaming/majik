using System.Collections.Immutable;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// CR 400.7 — everything that belongs to one object and not to the card. A card
/// holds one of these, the Zone setter replaces it on every zone change, and
/// <see cref="CarryOver"/> is the whole list of what the new object has from the
/// old one. A new piece of per-object state goes in one of these records;
/// ObjectStateClassificationTests fails on a field of a card that is not
/// classified, and on a member of a record that a zone change keeps without
/// being listed there.
/// </summary>
internal sealed class ObjectState
{
    /// <summary>Its status as a permanent (CR 110.5).</summary>
    public PermanentState? Permanent;

    /// <summary>How the spell was cast (CR 400.7d).</summary>
    public CastStamps? Cast;

    /// <summary>What holds only of a spell being cast or on the stack.</summary>
    public SpellStamps? Spell;

    /// <summary>CR 701.20. Who may see this object in a hidden zone.</summary>
    public List<HiddenZoneReveals.Grant>? Reveals;

    /// <summary>Permissions to cast or play it from where it is.</summary>
    public CastPermissions? Permissions;

    /// <summary>What holds of it in exile.</summary>
    public ExileStatus? Exile;

    /// <summary>CR 614.12 — what was chosen as it entered the battlefield.</summary>
    public ChoiceSlots? Choices;

    /// <summary>What the object has done in a turn, under a key of the
    /// ability's printed line: the turn it was last done and how often in that
    /// turn. CR 602.5b "activate only once each turn", CR 603.2 "this ability
    /// triggers only once each turn", CR 700.2b modes chosen this turn, and a card's "for the first time each
    /// turn". Nothing resets it: a later turn number does not match, and a new
    /// object has done nothing (CR 400.7).</summary>
    public Dictionary<AbilityUseKey, (int Turn, int Times)>? TurnUses;

    /// <summary>CR 508.1k — the last turn the object was declared as an
    /// attacker.</summary>
    public int? AttackedOnTurn;

    /// <summary>The last turn this object became a target and the players whose effects targeted it (CR 115.7, 400.7).</summary>
    public TargetingTurn? Targeted;

    /// <summary>CR 400.7k — the exiled object a madness ability put here as this one.</summary>
    public ObjectRef? ReachedByMadnessFrom;

    /// <summary>CR 400.7 — it was not cast, and nothing was chosen, revealed,
    /// permitted, used or done with it (<see cref="PermanentState.IsUnmarked"/>).</summary>
    public bool IsUnmarked => Cast is null && Spell is null && Reveals is null && Permissions is null && Exile is null
        && Choices is null && TurnUses is null && AttackedOnTurn is null && Targeted is null
        && ReachedByMadnessFrom is null && Permanent?.IsUnmarked != false;

    /// <summary>How often <paramref name="key"/> was done on turn
    /// <paramref name="turn"/> (<see cref="TurnUses"/>).</summary>
    public int TimesUsedOnTurn(AbilityUseKey key, int turn) =>
        TurnUses is { } uses && uses.TryGetValue(key, out var last) && last.Turn == turn ? last.Times : 0;

    public void NoteUsedOnTurn(AbilityUseKey key, int turn) =>
        (TurnUses ??= new())[key] = (turn, TimesUsedOnTurn(key, turn) + 1);

    /// <summary>A fork's copy of the turn history held by a firing whose source has left (CR 400.7, 113.7a).</summary>
    internal ObjectState CopyTurnLedger() => new() { TurnUses = TurnUses is null ? null : new(TurnUses) };

    /// <summary>CR 734.1 — what was done is undone.</summary>
    public void ForgetUseOnTurn(AbilityUseKey key, int turn)
    {
        var times = TimesUsedOnTurn(key, turn);
        if (times > 0) TurnUses![key] = (turn, times - 1);
    }

    /// <summary>
    /// CR 400.7 — the object a zone change from <paramref name="from"/> to
    /// <paramref name="to"/> makes has no memory of <paramref name="old"/>
    /// except these. <paramref name="owner"/> is the card when it is a
    /// permanent card.
    /// </summary>
    public static ObjectState CarryOver(ObjectState old, ZoneType from, ZoneType to, Permanent? owner)
    {
        var next = new ObjectState();
        if (to == ZoneType.Stack)
        {
            // CR 400.7g — a permission to cast the card holds for the spell it
            // becomes.
            next.Permissions = old.Permissions;
            // CR 601.2a-b — what the cast has already announced: a cast from a
            // graveyard, exile or a library names its X, targets and costs
            // before the card is moved.
            next.Cast = old.Cast;
            // CR 601.2i: announced costs can carry into a proposal, but only
            // the committed cast can name the new spell's caster.
            if (old.Cast is { CasterSeatId: not null } previousCast)
            {
                next.Cast = previousCast.Copy();
                next.Cast.CasterSeatId = null;
                next.Cast.WasCastDuringOwnMainPhase = false;
            }
            next.Spell = old.Spell;
        }

        // CR 400.7d / 107.3m / 702.33e — the permanent knows how the spell that
        // became it was cast: X, kicker and the other costs paid, the mana
        // spent, and where it was cast from.
        if (from == ZoneType.Stack && to == ZoneType.Battlefield) next.Cast = old.Cast;

        // CR 716.3d — an Adventure that resolves is exiled, and may be cast
        // from there.
        if (from == ZoneType.Stack && to == ZoneType.Exile) next.Permissions = old.Spell?.PermissionOnceExiled;

        // CR 614.12 — a choice made as the object enters is made before it
        // lands, and is the permanent's. It ends with the permanent.
        if (to == ZoneType.Battlefield) next.Choices = old.Choices;

        if (owner is not null && old.Permanent is { } was)
        {
            next.Permanent = PermanentCarryOver(was, from, to, owner);
        }

        return next;
    }

    // What is set on a permanent card before it lands: face down (CR 708.3-4),
    // tapped (CR 110.5b, 614.1c), the loyalty of the planeswalker it enters as a
    // copy of (CR 707.2) and, from the stack, the Aura's target (CR 303.4a,
    // 608.3c). The price paid for that spell is stamped as the permanent enters (PaidCostsOnEntry).
    private static PermanentState? PermanentCarryOver(PermanentState was, ZoneType from, ZoneType to, Permanent owner)
    {
        if (to == ZoneType.Stack)
        {
            return was.IsFaceDown
                ? new PermanentState(owner) { IsFaceDown = true, FaceDownId = was.FaceDownId, IsManifested = was.IsManifested }
                : null;
        }

        if (to != ZoneType.Battlefield) return null;

        var resolved = from == ZoneType.Stack;
        return new PermanentState(owner)
        {
            IsFaceDown = was.IsFaceDown,
            // CR 708.4 — the permanent a face-down spell becomes is known by
            // the id the spell had.
            FaceDownId = was.FaceDownId,
            IsManifested = was.IsManifested,
            IsTapped = was.IsTapped,
            LoyaltyBody = was.LoyaltyBody,
            Host = resolved ? was.Host : null,
            PlayerHost = resolved ? was.PlayerHost : null,
        };
    }

    /// <summary>A copy for the same card in the same game, with its links to other objects
    /// (CR 734.1: what it was before an action that may be undone).</summary>
    public ObjectState CopyInPlace(Permanent? owner)
    {
        var copy = CopyFor(owner);
        copy.Reveals = Reveals;
        copy.Permanent = owner is null ? null : Permanent?.CopyInPlace(owner);
        return copy;
    }

    /// <summary>A copy for a simulated game (<paramref name="owner"/> is the
    /// copied card when it is a permanent card).</summary>
    public ObjectState CopyFor(Permanent? owner) => new()
    {
        Permanent = owner is null ? null : Permanent?.CopyFor(owner),
        Cast = Cast?.Copy(),
        Spell = Spell?.Copy(),
        Permissions = Permissions?.Copy(),
        Exile = Exile?.Copy(),
        Choices = Choices?.Copy(),
        TurnUses = TurnUses is null ? null : new(TurnUses),
        AttackedOnTurn = AttackedOnTurn,
        Targeted = Targeted,
        ReachedByMadnessFrom = ReachedByMadnessFrom,
    };
}

internal sealed record TargetingTurn(int Turn, ImmutableHashSet<Guid> Actors);

/// <summary>CR 400.7d — how the spell was cast. Each member is documented on the
/// <see cref="Card"/> property of the same name.</summary>
internal sealed class CastStamps
{
    public IReadOnlyList<ManaColor>? PendingCastColors;
    public IReadOnlyDictionary<ManaColor, int>? PendingCastColorCounts;
    public ManaSpent ManaSpent = ManaSpent.None;
    public int? PendingDelveExiledCount;
    public KickerChoices Kicks;
    public bool WasKicked => Kicks.Total > 0;
    public int TimesKicked => Kicks.Total;
    public bool WasBargained;
    public ImmutableArray<SquadPayment> SquadPaid = [];
    public ImmutableArray<OffspringPayment> OffspringPaid = [];
    public bool WasCastForSurge;
    public bool HasGiftPromised;
    public Guid? PermanentGiftRecipientId;
    public bool WasCastForMadnessCost;
    public bool WasCast;
    public Guid? CasterSeatId;
    public bool WasCastDuringOwnMainPhase;
    public bool WasCastFromHand;
    public bool WasCastFromLibrary;
    public bool WasCastFromGraveyard;
    public bool WasCastForEscape;
    public bool WasCastFromSuspend;
    public bool WasPlacedFromLibrary;

    public CastStamps Copy() => (CastStamps)MemberwiseClone();
}

/// <summary>What holds only of a spell being cast or on the stack.</summary>
internal sealed class SpellStamps
{
    public SpellFace? CastFace;
    public Player? CastPowerCaster;
    public IReadOnlyList<IReadOnlyList<object>>? PendingCastTargets;
    public bool PendingCastUncounterable;
    public bool ReturnToHandOnResolution;
    public bool ExileOnResolution;
    public bool ShuffleIntoLibraryOnResolution;
    public bool HasCommittedKeywordGrant;

    /// <summary>The colors an effect gave this spell, or null while it has its printed ones (CR 105.3, 400.7).</summary>
    public ImmutableHashSet<ManaColor>? ChangedColors;

    /// <summary>CR 716.3d — what the card may do once this spell has put it
    /// into exile.</summary>
    public CastPermissions? PermissionOnceExiled;

    public SpellStamps Copy()
    {
        var copy = (SpellStamps)MemberwiseClone();
        copy.PermissionOnceExiled = PermissionOnceExiled?.Copy();
        return copy;
    }
}

/// <summary>Permissions to cast or play the card from where it is.</summary>
internal sealed class CastPermissions
{
    public bool RuntimeFlashbackChargesItsManaCost;
    public bool RuntimeFreeFlashback;
    public CleanupLifetime? OwnManaFlashbackUntilCleanup;
    public CleanupLifetime? FreeFlashbackUntilCleanup;
    public ManaCost? RuntimeMiracleCost;
    public ManaCost? RuntimeGraveyardCastCost;
    public Player? RuntimeExileCastAllowedCaster;
    public int? RuntimeExileCastAfterTurn;
    public ManaCost? RuntimeExileCastCost;
    public bool RuntimeExileCastSpendAsAnyColor;
    public bool RuntimeExileCastChargesItsManaCost;
    public bool RuntimeExileCastNotAsInset;
    public ImmutableArray<Keywords.ExilePlayWindow> RuntimeExilePlayWindows = [];
    public int NextExilePlayWindow;
    public Player? RuntimeExileLandPlayAllowedPlayer;
    public Player? RuntimeGraveyardNonOwnerCastAllowedCaster;
    public ManaCost? RuntimeGraveyardNonOwnerCastCost;
    public bool RuntimeGraveyardNonOwnerCastAnyTypeMana;
    public int? RuntimeEscapeExileCount;
    public bool MayPlayFromGraveyard;

    public CastPermissions Copy() => (CastPermissions)MemberwiseClone();
}

/// <summary>What holds of the card in exile (CR 406.3, 702.62b). What it was
/// exiled with is a link between two objects and is the game's
/// (<see cref="ExileLinks"/>).</summary>
internal sealed class ExileStatus
{
    public bool ExiledFaceDown;
    public Player[]? FaceDownLookers;

    /// <summary>See <see cref="Card.FaceDownId"/>.</summary>
    public Guid? FaceDownId;
    public int? SuspendTimeCounters;

    /// <summary>CR 122.1 — a void counter (Dauthi Voidwalker). It is on this
    /// object only; the card that leaves exile is a new object without it
    /// (CR 400.7, 122.2).</summary>
    public bool VoidCounter;

    public ExileStatus Copy() => (ExileStatus)MemberwiseClone();
}

/// <summary>CR 614.12 — the choices a permanent can have made as it entered, one
/// typed slot for each kind.</summary>
internal sealed record ChoiceSlots
{
    /// <summary>A creature type (CR 205.3m): Cavern of Souls, Plague Engineer.</summary>
    public string? CreatureType;

    /// <summary>CR 607.5. The copy effect that supplied the abilities linked to the creature type.</summary>
    public Layers.Timestamp CreatureTypeCopyEffect;

    /// <summary>A card name (CR 201.3): Pithing Needle, Meddling Mage.</summary>
    public string? CardName;

    /// <summary>A color (CR 105.1): Coldsteel Heart, Utopia Sprawl.</summary>
    public ManaColor? Color;

    /// <summary>CR 607.5: the copy effect that supplied the abilities linked to <see cref="Color"/>.</summary>
    public Layers.Timestamp ColorCopyEffect;

    /// <summary>A card type (CR 205.2a): Cloud Key.</summary>
    public CardType? CardType;
    public Layers.Timestamp CardTypeCopyEffect;

    /// <summary>Another creature: Dauntless Bodyguard.</summary>
    public ObjectRef? Creature;
    public Layers.Timestamp CreatureCopyEffect;

    /// <summary>A player: Trespasser's Curse.</summary>
    public Player? Player;

    /// <summary>CR 607.2m, 607.5a. The word chosen for the original or copied set of abilities.</summary>
    public (Layers.Timestamp CopyEffect, Definitions.EntryAnchor Word)? AnchorWord;

    public ChoiceSlots Copy() => (ChoiceSlots)MemberwiseClone();
}
