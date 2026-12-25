using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TotalPowerConditionGame : TriggerConditionGame
{
    internal override string Id => "total-power";

    internal override IReadOnlyList<string> Texts => ["creatures you control have total power 8 or greater"];

    // The source has power 2: five more is one too few.
    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        Remove(game, you, card => card.Name == "Fixture Titan");
        Put(game, you, Creature(met ? 6 : 5, "Fixture Titan"));
    }
}
