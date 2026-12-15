using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using static Majik.Core.Definitions.PrintedTransformCreatureFaces;
using static Majik.Core.Tests.Definitions.Cases.RecordParts;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in OracleTriggeredAbilityBinder (#6085, PR B).</summary>
internal static class OracleTriggeredAbilityBinderCases
{
    internal sealed class OracleTriggeredAbilityBinderPrintedDiesTriggerCase : NoCardYetFrameCase<OracleTriggeredAbilityBinder.PrintedDiesTrigger>
    {
        protected override OracleTriggeredAbilityBinder.PrintedDiesTrigger Make() => new OracleTriggeredAbilityBinder.PrintedDiesTrigger(
            "return it to the battlefield flipped");
    }
}
