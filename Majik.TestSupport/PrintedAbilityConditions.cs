using Majik.Core.CardData;
using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.TestSupport;

/// <summary>Set up the controller to expose conditional printed abilities for construction audits.</summary>
public static class PrintedAbilityConditions
{
    public static void EnableMaxSpeed(Player controller, string cardName)
    {
        var text = EmbeddedCardRepository.Shared.GetByName(cardName)?.OracleText;
        if (text?.Contains("Max speed — ", StringComparison.Ordinal) == true)
            SpeedRules.Change(controller, 4);
    }
}
