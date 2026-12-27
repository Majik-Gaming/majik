using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PrintedSquadDefCase : NoGeneratedCardYetFrameCase<PrintedSquadDef>
{
    protected override string Why => "The squad entry trigger must be available before a generated card can claim the line.";

    protected override PrintedSquadDef Make() => new(new CostDef.Mana("{1}{U}"));
}
