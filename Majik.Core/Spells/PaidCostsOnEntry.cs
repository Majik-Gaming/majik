using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Primitives;

namespace Majik.Core.Spells;

/// <summary>CR 400.7d, 707.10. What was paid for a permanent spell belongs to the permanent it becomes, and for a copy of
/// that spell to the token. The one place that stamps it on an entrant.</summary>
internal static class PaidCostsOnEntry
{
    /// <summary>The keyword whose alternative price was paid for <paramref name="spell"/>, or null.</summary>
    internal static AlternativePriceKeyword? PriceOf(ISpell spell) =>
        spell is Spell { PaidAlternative.TurnKeyword: { } keyword } ? keyword : null;

    /// <summary>The stamp of <paramref name="spell"/>'s entrant, run as it enters, or null when the spell says nothing
    /// (a game without such costs pays nothing here).</summary>
    internal static Action<Permanent, ObjectRef>? Of(ISpell spell, ResolutionContext ctx)
    {
        var gift = Definitions.PermanentCardGiftDef.EntryStamp(spell);
        if (spell is not Spell { PaidAlternative.TurnKeyword: { } keyword } paid
            || TurnCastPrice.Of(keyword) is not { } row) return gift;
        var controller = paid.Controller;
        return (entrant, reference) =>
        {
            entrant.PricePaid = keyword;
            // CR 603.7d, 702.109a. The spell makes the delayed ability; losing the permanent's abilities does not stop it.
            if (row.AtNextEndStep != PaidAtNextEndStep.Stays)
                NextEndStep.ForPaidPermanent(ctx, entrant, controller, row.AtNextEndStep);
            gift?.Invoke(entrant, reference);
        };
    }

    /// <summary>Each cost a card records of the spell it was (its <see cref="CastStamps"/>), and how the token a copy of that
    /// spell becomes is told it (CR 707.10: a copy copies what was paid). Facts of the cast itself (from where, by which
    /// permission, with which mana) are not costs and stay behind (CR 702.138b). The gift's recipient has its own stamp.</summary>
    internal static readonly ImmutableArray<(string Stamp, Func<Spell, Action<Card>?> Copied)> RecordedOnTheCard =
    [
        (nameof(CastStamps.Kicks), static spell => spell.WasKicked ? card => card.SetKicks(spell.Kicks) : null),
        (nameof(CastStamps.SquadPaid), static spell => spell.SquadPaid.IsEmpty
            ? null : card => card.RecordSquadPayments(spell.SquadPaid)),
        (nameof(CastStamps.OffspringPaid), static spell => Offspring(spell) is { Length: > 0 } paid
            ? card => { foreach (var payment in paid) card.RecordOffspringPayment(payment); } : null),
        (nameof(CastStamps.WasBargained), static spell => Paid(spell, typeof(BargainAdditionalCost))
            ? static card => card.SetWasBargained(true) : null),
        (nameof(CastStamps.WasCastForSurge), static spell => spell.PaidAlternative?.TurnKeyword == AlternativePriceKeyword.Surge
            ? static card => card.SetWasCastForSurge(true) : null),
        (nameof(CastStamps.WasCastForMadnessCost), static spell => spell.PaidAlternative?.Kind == typeof(MadnessAlternativeCost)
            ? static card => card.MarkCastForMadness() : null),
    ];

    /// <summary>The stamps a copy is not told: facts of the cast itself (CR 702.138b, 707.10) and the gift, which has its
    /// own stamp. Every stamp is here or in <see cref="RecordedOnTheCard"/>.</summary>
    internal static readonly ImmutableArray<string> StaysBehind =
    [
        nameof(CastStamps.PendingCastColors), nameof(CastStamps.PendingCastColorCounts), nameof(CastStamps.ManaSpent),
        nameof(CastStamps.PendingDelveExiledCount), nameof(CastStamps.WasCast), nameof(CastStamps.CasterSeatId),
        nameof(CastStamps.WasCastDuringOwnMainPhase), nameof(CastStamps.WasCastFromHand),
        nameof(CastStamps.WasCastFromLibrary), nameof(CastStamps.WasCastFromGraveyard), nameof(CastStamps.WasCastForEscape),
        nameof(CastStamps.WasCastFromSuspend), nameof(CastStamps.WasPlacedFromLibrary),
        nameof(CastStamps.HasGiftPromised), nameof(CastStamps.PermanentGiftRecipientId),
    ];

    /// <summary>What the cards record of the costs of <paramref name="spell"/>, applied to a token of its copy; null when
    /// there is none.</summary>
    internal static Action<Card>? CopiedCosts(Spell spell)
    {
        Action<Card>? all = null;
        foreach (var (_, copied) in RecordedOnTheCard)
            if (copied(spell) is { } one) all += one;
        return all;
    }

    private static bool Paid(Spell spell, Type cost)
    {
        if (spell.Program is not { } program) return false;
        foreach (var choice in program.Additional)
            if (choice.Kind == cost) return true;
        return false;
    }

    private static OffspringPayment[] Offspring(Spell spell) => spell.Program is { Additional.IsEmpty: false } program
        ? [.. program.Additional.Select(static choice => choice.Offspring).OfType<OffspringPayment>()] : [];
}
