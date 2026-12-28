using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Return matching recent graveyard arrivals as a single event (CR 400.7, 603.6a).</summary>
internal sealed class ReturnGraveyardArrivalsSpellRow : SpellInstructionRow
{
    private const string Yours = "return to the battlefield all ";
    private const string Each = "each player returns to the battlefield all ";
    private const string UnderYourControl = "put onto the battlefield under your control all ";
    private const string YourGraveyard = " in your graveyard";
    private const string TheirGraveyard = " in their graveyard";
    private const string AllGraveyards = " in all graveyards";

    internal override string Id => "return-graveyard-arrivals";

    internal override bool Candidate(string paragraph) =>
        paragraph.EndsWith(GraveyardArrivalPhrase.Plural + ".", StringComparison.Ordinal)
        && (paragraph.StartsWith("Return to the battlefield all ", StringComparison.Ordinal)
            || paragraph.StartsWith("Each player returns to the battlefield all ", StringComparison.Ordinal)
            || paragraph.StartsWith("Put onto the battlefield under your control all ", StringComparison.Ordinal));

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        var (head, zone) = text switch
        {
            _ when text.StartsWith(Yours, StringComparison.Ordinal) => (Yours, YourGraveyard),
            _ when text.StartsWith(Each, StringComparison.Ordinal) => (Each, TheirGraveyard),
            _ when text.StartsWith(UnderYourControl, StringComparison.Ordinal) => (UnderYourControl, AllGraveyards),
            _ => ("", ""),
        };
        if (zone.Length == 0 || !text.EndsWith(zone + GraveyardArrivalPhrase.Plural, StringComparison.Ordinal)) return null;
        var nounEnd = text.Length - zone.Length - GraveyardArrivalPhrase.Plural.Length;
        if (nounEnd <= head.Length
            || GraveyardArrivalGroup.Read(text[head.Length..nounEnd] + GraveyardArrivalPhrase.Plural) is not { } filter)
            return null;

        Affected cards = head == Yours ? new Affected.YourGraveyardCards(filter) : new Affected.AllGraveyardCards(filter);
        return new EffectDef.ReturnFromGraveyard(cards, new ReturnTo.Battlefield { UnderOwnersControl = head == Each });
    }

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell)
    {
        if (spell is not { Targets.Count: 0, Effect: EffectDef.ReturnFromGraveyard
            { Who: var cards, To: ReturnTo.Battlefield { Tapped: false } to, MayReturn: false } }) return null;
        var (head, zone, filter) = cards switch
        {
            Affected.YourGraveyardCards { ExceptSacrificed: false, NamesDestinationInArrival: false } yours when !to.UnderOwnersControl
                => (Yours, YourGraveyard, yours.Filter),
            Affected.AllGraveyardCards all when to.UnderOwnersControl => (Each, TheirGraveyard, all.Filter),
            Affected.AllGraveyardCards all => (UnderYourControl, AllGraveyards, all.Filter),
            _ => ("", "", null),
        };
        if (filter is null || GraveyardArrivalGroup.Print(filter) is not { } phrase) return null;
        return head + phrase[..^GraveyardArrivalPhrase.Plural.Length] + zone + GraveyardArrivalPhrase.Plural;
    }
}
