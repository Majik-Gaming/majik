namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a: an Aura's own graveyard trigger sees itself leave, including on sacrifice.
internal sealed class AuraGraveyardDepartureCase : DepartureCase.LineRule
{
    private const string ReturnToHand = " is put into a graveyard from the battlefield, return it to its owner's hand.";

    internal override DepartureFirings? Match(string face, string line) =>
        (line.StartsWith("When this Aura is put into a graveyard from the battlefield, ", StringComparison.Ordinal)
            && !MayPayDepartureCase.Reads(face, line)
            && !DiesDiscoverDepartureCase.Reads(face, line)
            || line.EndsWith(ReturnToHand, StringComparison.Ordinal) && line == $"When {face}{ReturnToHand}")
            ? DepartureFirings.Dies : null;
}
