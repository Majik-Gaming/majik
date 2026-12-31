using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TurnActionConditionGame : TriggerConditionGame
{
    internal const string Death = "a creature died this turn";
    internal const string Cast = "you've cast a noncreature spell this turn";

    internal override string Id => "turn-action-condition";
    internal override IReadOnlyList<string> Texts => [Death, Cast];
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        if (text == Cast)
        {
            game.Services.TurnState.RecordSpellCast(you, new HashSet<Core.ValueObjects.ManaColor>(), isNoncreatureSpell: met);
            return;
        }

        if (met) game.Leave(game.Place(you, "Grizzly Bears"), ZoneType.Graveyard);
        else game.Leave(game.Place(you, "Grizzly Bears"), ZoneType.Exile);
    }
}
