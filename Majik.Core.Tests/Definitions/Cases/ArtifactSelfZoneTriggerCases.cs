using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ArtifactSelfReturnDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line) =>
        line == "When this artifact is put into a graveyard from the battlefield, return it to its owner's hand."
            ? DepartureFirings.Dies : null;
}

internal sealed class EffectDefReturnDepartedSourceToHandCase : RecordCase<EffectDef.ReturnDepartedSourceToHand>
{
    protected override EffectDef.ReturnDepartedSourceToHand Make() => new();
}
