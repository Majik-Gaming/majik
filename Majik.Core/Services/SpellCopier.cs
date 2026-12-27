using Majik.Core.Decisions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Services;

/// <summary>Whether the copying effect permits choosing new targets (CR 707.10, 707.10c).</summary>
internal enum SpellCopyTargetPolicy
{
    Keep,
    MayChooseNew,
}

/// <summary>
/// CR 707.10. Puts a distinct spell on the stack with the original's cast
/// choices and a body bound for the copy's controller and targets.
/// CR 707.10c. The copying effect can permit new targets from the live pool.
/// Effects that just copy a spell use <see cref="SpellCopyTargetPolicy.Keep"/>.
/// </summary>
public static class SpellCopier
{
    /// <summary>
    /// Construct a distinct copy of <paramref name="originalSpell"/> and push
    /// it onto <paramref name="stack"/> as a new <see cref="IStackObject"/>
    /// with the original's targets (CR 707.10).
    /// </summary>
    /// <param name="stack">The stack to push the copy onto (above the original).</param>
    /// <param name="originalSpell">
    /// The spell to copy. Must implement <see cref="ISpell"/>; non-spell
    /// stack objects (activated/triggered abilities) are silently ignored.
    /// </param>
    /// <param name="copyController">
    /// CR 707.10 — the controller of the copy is the player who controls the
    /// effect that created it. For Storm / Galvanic Iteration / Pyromancer
    /// Ascension that player IS the original spell's controller, so this
    /// defaults to <c>null</c> ⇒ the original's controller. For "copy target
    /// spell" effects (Twincast / Reverberate) the copier and the targeted
    /// spell's controller can differ — the caster passes themselves here.
    /// </param>
    public static void PushCopyOfTopSpell(
        Majik.Core.Stack.Stack stack,
        IStackObject originalSpell,
        Player? copyController = null)
    {
        ArgumentNullException.ThrowIfNull(stack);
        ArgumentNullException.ThrowIfNull(originalSpell);

        if (TryBuildCopy(originalSpell, copyController) is { } copy)
            OntoTheStack.PutSpellCopy(stack, copy, originalSpell, EventsOf(copy));
    }

    /// <summary>
    /// CR 707.10, 707.10c — like <see cref="PushCopyOfTopSpell"/>,
    /// but the copier's controller MAY choose new targets for the copy. If the
    /// original spell carries retained per-slot <see cref="Players.Agents.TargetRequest"/>s
    /// (<see cref="Spell.RetargetRequests"/>) and
    /// <paramref name="decisions"/> + <paramref name="game"/> are supplied, the
    /// player is asked per position ("you may choose new targets for the copy").
    /// Falls back to verbatim reuse when there are no requests, nobody to ask, or
    /// no game context.
    /// </summary>
    public static async System.Threading.Tasks.ValueTask PushCopyOfTopSpellAsync(
        Majik.Core.Stack.Stack stack,
        IStackObject originalSpell,
        IDecisions? decisions,
        GameContext? game,
        Player? copyController = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stack);
        ArgumentNullException.ThrowIfNull(originalSpell);

        if (TryBuildCopy(originalSpell, copyController) is { } copy)
            await ChooseAndPlaceAsync(stack, copy, originalSpell, decisions, game, ct).ConfigureAwait(false);
    }

    private static async ValueTask<bool> ChooseAndPlaceAsync(
        Majik.Core.Stack.Stack stack, Spell copy, IStackObject original, IDecisions? decisions, GameContext? game, CancellationToken ct)
    {
        // CR 707.10c — "you may choose new targets for the copy". Only when the
        // original retained its per-slot requests and we have a live decision
        // surface; otherwise the copy keeps the original's targets verbatim.
        if (decisions is not null && game is not null && copy.RetargetRequests is { Count: > 0 })
        {
            while (copy.Controller.IsInGame)
            {
                try
                {
                    await new TargetChange(copy, game).ChooseAsync(copy.Controller, decisions, isCopy: true, ct,
                        retryAt: DepartureBoundary.ResolutionChoice).ConfigureAwait(false);
                    break;
                }
                catch (DecisionInterrupted) when (copy.Controller.Game is { } live)
                {
                    // CR 800.4a, 707.10c. Take up the concession before building another offer or placing the copy.
                    await live.TakeUpConcessionsAsync(DepartureBoundary.ResolutionChoice, ct).ConfigureAwait(false);
                }
            }
        }

        // CR 707.10c — put on the stack with the targets decided for it, which
        // become the copy's targets, kept or new (CR 601.2c). A player who left
        // during the choice cannot control a newly placed copy (CR 800.4a).
        if (!copy.Controller.IsInGame) return false;
        OntoTheStack.PutSpellCopy(stack, copy, original, EventsOf(copy));
        return true;
    }

    // CR 101.2, 113.6g, 707.10. Check the named spell's retained prohibition before building a copy or asking anything.
    private static Spell? TryBuildCopy(IStackObject original, Player? copyController) =>
        StackEntry.Unwrap(original) is Spell { CannotBeCopied: false } spell
            && (copyController ?? spell.Controller) is { IsInGame: true } controller
            ? BuildCopy(spell, controller) : null;

    // The bus of the game the copy is in (a simulated copy of the game has its own).
    private static Majik.Core.Events.IEventBus? EventsOf(Spell copy) => copy.Controller?.Game?.Services.EventBus;

    /// <summary>
    /// CR 707.2, 707.10, 608.2h. A spell cast from a card with another face keeps its
    /// copiable values from the cast: once the card leaves the stack it reads as the card
    /// is there, and every copy effect that runs later (storm, "when you next cast") would
    /// copy that instead. A card with one face reads the same, so nothing is kept for it.
    /// </summary>
    internal static void RetainFaces(Spell spell)
    {
        if (spell.Card is Card { CastFace: not null } or Card { AdventureSpec: not null }
            or Card { MdfcState.CastableBackFace.IsLand: false })
            spell.CopyObservation = SpellCopyValues.Capture(spell);
    }

    /// <summary>
    /// CR 400.7, 608.2h, 707.10. A matched effect that can outlast this cast asks
    /// the exact spell to keep its copiable values while its stack face is available.
    /// A cast from a card with another face has its values already (<see cref="RetainFaces"/>).
    /// </summary>
    internal static void RetainCast(Spell spell)
    {
        if (IsCurrentCast(spell))
            spell.CopyObservation ??= SpellCopyValues.Capture(spell);
    }

    private static bool IsCurrentCast(Spell spell) => spell is
        { IsCopy: false, Card: Card { Zone: Zones.ZoneType.Stack, HasLeftTheGame: false } card, SourceObject: { } source }
        && card.Ref == source;

    /// <summary>
    /// Build the distinct cardless spell (CR 707.10), using the retained face
    /// when a copying effect can outlive the cast. Rebuild its effects for
    /// the copy's controller and targets.
    /// </summary>
    private static Spell BuildCopy(Spell spell, Player controller)
    {
        // CR 707.2, 707.10. A rules copy of a face-down spell has the
        // anonymous copiable values. It has no private print or looker.
        var retained = spell.RetainedCopyValues;
        if (retained is not null && IsCurrentCast(spell))
            retained = SpellCopyValues.Capture(spell, retained.Appearance);
        var copiesHiddenSpell = retained?.FaceDown ?? spell.Card is Permanent { IsFaceDown: true };
        var card = copiesHiddenSpell ? AnonymousSpell(controller) : retained?.BuildCard(spell, controller) ?? spell.Card;
        var copy = new Spell(card, controller)
        {
            IsCopy = true,
            IntrinsicallyUncounterable = !copiesHiddenSpell && spell.IntrinsicallyUncounterable,
            Program = spell.Program,
            ChosenX = spell.ChosenX,
            WasKicked = spell.WasKicked,
            TimesKicked = spell.TimesKicked,
            SquadPaid = spell.SquadPaid,
            GiftRecipient = spell.GiftRecipient,
            // CR 202.3b — a copy of a spell cast transformed has no mana cost: mana value 0,
            // while the spell itself counts its front face's.
            CopiedManaValueBasis = retained?.ManaValueBasis ?? ManaValueBasisOfCopy(spell),
            CopiedSnowSource = !copiesHiddenSpell && (retained?.Snow ?? (spell.IsCopy
                ? spell.CopiedSnowSource : Mana.ManaUnit.IsSnowSource(spell.Card))),
            CopyObservation = (Events.ICardObservation?)retained ?? (copiesHiddenSpell ? null
                : spell.CopiedAppearance ?? spell.Controller.Game?.ObserveCard?.Invoke(spell.Card, Zones.ZoneType.Stack)),
            PermanentCopy = retained is { } captured ? captured.Permanent
                : spell.IsCopy ? spell.PermanentCopy : SpellCopyValues.PermanentOf(spell.Card),
            SourceObject = copiesHiddenSpell || retained is not null ? null : spell.SourceObject,
            PaidObjects = spell.PaidObjects,
        };
        copy.CopyTargetsFrom(spell);
        return copy;
    }

    private static Creature AnonymousSpell(Player controller)
    {
        const int size = Effects.ContinuousEffectsService.FaceDownSize;
        var card = new Creature("Face-down spell copy", "", size, size);
        card.SetOwner(controller);
        card.SetCastFace(SpellFace.FaceDown);
        card.Zone = Zones.ZoneType.Stack;
        return card;
    }

    internal static ValueObjects.ManaCost ManaValueBasisOfCopy(Spell spell) =>
        !spell.IsCopy && spell.Card is Card
            { PrintedDefinition.Layout: Definitions.Layout.Transform, CastFace.Selection: Definitions.FaceSelection.Back }
            ? ValueObjects.ManaCost.Zero
            : Rules.SpellManaValue.BasisOf(spell);

    /// <summary>
    /// CR 707.10 / 707.10c — the one entry point for an effect that copies a
    /// spell while resolving (Twincast / Reverberate, storm, Galvanic
    /// Iteration, Doublecast, Pyromancer Ascension, Sea Gate Stormcaller,
    /// Leyline of Resonance, Mirrorpool …). The copy is controlled by
    /// <paramref name="copyController"/> (default: the original's controller),
    /// whose own seat (<see cref="ResolutionContext.DecisionsOf"/>) may choose new
    /// targets for it.
    /// </summary>
    public static System.Threading.Tasks.ValueTask PushCopyAsync(
        ResolutionContext rc,
        Majik.Core.Stack.Stack stack,
        IStackObject originalSpell,
        Player? copyController = null) =>
        PushCopyAsync(rc, stack, originalSpell, SpellCopyTargetPolicy.MayChooseNew, copyController);

    /// <summary>CR 707.10, 707.10c. Put the copy on the stack with the target policy of the copying effect.</summary>
    internal static async ValueTask PushCopyAsync(
        ResolutionContext rc,
        Majik.Core.Stack.Stack stack,
        IStackObject originalSpell,
        SpellCopyTargetPolicy targetPolicy,
        Player? copyController = null) =>
        await TryPushCopyAsync(rc, stack, originalSpell, targetPolicy, copyController).ConfigureAwait(false);

    /// <summary>Whether this instruction actually put a copy on the stack (CR 707.10).</summary>
    internal static ValueTask<bool> TryPushCopyAsync(
        ResolutionContext rc,
        Majik.Core.Stack.Stack stack,
        IStackObject originalSpell,
        SpellCopyTargetPolicy targetPolicy,
        Player? copyController = null)
    {
        ArgumentNullException.ThrowIfNull(rc);
        ArgumentNullException.ThrowIfNull(stack);
        ArgumentNullException.ThrowIfNull(originalSpell);
        if (TryBuildCopy(originalSpell, copyController) is not { } copy) return ValueTask.FromResult(false);

        var decisions = targetPolicy == SpellCopyTargetPolicy.MayChooseNew ? rc.DecisionsOf(copy.Controller) : null;
        return ChooseAndPlaceAsync(stack, copy, originalSpell, decisions, rc.Game, rc.Ct);
    }

}
