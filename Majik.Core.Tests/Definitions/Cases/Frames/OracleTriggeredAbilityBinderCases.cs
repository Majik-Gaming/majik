using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The printed flip route uses this frame outside the generated definitions (#6187).</summary>
internal static class OracleTriggeredAbilityBinderCases
{
    internal sealed class OracleTriggeredAbilityBinderPrintedDiesTriggerCase : NoGeneratedCardYetFrameCase<OracleTriggeredAbilityBinder.PrintedDiesTrigger>
    {
        protected override OracleTriggeredAbilityBinder.PrintedDiesTrigger Make() => new OracleTriggeredAbilityBinder.PrintedDiesTrigger(
            "return it to the battlefield flipped");
    }
}
