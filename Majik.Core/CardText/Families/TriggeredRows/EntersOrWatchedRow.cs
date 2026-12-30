using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When this creature enters and whenever [you cast a spell ...]" (CR 603.2, 603.6a): an instruction is
/// given what the entry and the other event both supply.</summary>
internal sealed class EntersOrWatchedRow : WatchedTriggerEventRow<TriggerDef.EntersOrWatched>
{
    private const TriggerOffer Entry = TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.SourcePermanent;

    // The record admits casts alone. The row is held, not looked up: routes are built from these rows.
    private static readonly YourCastRow Casts = new();

    internal override string Id => "enters-or-watched";

    internal override bool ReservesRecords => true;

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        Entry & TriggerProduct.OffersOf(Casts, ((TriggerDef.EntersOrWatched)trigger).Watched);

    internal override IEnumerable<TriggerDef> Examples => EntersOrWatchedTriggerFamily.Events();

    internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.EntersOrWatched)trigger).PrintedReference;

    internal override string? SourceReferenceParameter => "printedReference";

    protected override string? SourceIn(TriggerDef.EntersOrWatched joined, DefinitionSourceWriter writer) =>
        joined.Watched is TriggerDef.SpellCast cast && SpellCastTriggerFamily.SourceOf(cast, writer) is { } watched
            ? $"new TriggerDef.EntersOrWatched({watched}, {writer.Self(joined.PrintedReference)})" : null;

    // The entry cannot be made again by what it offers, so only the other event can repeat (CR 104.4b).
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) =>
        Casts.Repeats(((TriggerDef.EntersOrWatched)trigger).Watched, effect);
}
