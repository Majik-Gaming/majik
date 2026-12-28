using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Players.Agents;

internal static class EntrantGrowthResponsePolicy
{
    // CR 603.4. A change now can only stop a comparison that triggered in the first place. One for a whole group may
    // shrink the source, and the bot's own creatures, as well: it is judged by what it kills.
    internal static bool StopsOpposingGrowth(GameContext game, Permanent target, TurnChange change)
    {
        if (change.Who is not Affected.Target || change.Power > 0 || change.Toughness > 0
            || change is { Power: 0, Toughness: 0 }) return false;
        // The bot's own spell on top may be the answer already: a second one is not spent beside it.
        if (ReferenceEquals(game.Stack.Top?.Controller, game.Self)) return false;
        foreach (var waiting in game.Stack.ObjectsTopFirst)
        {
            if (waiting is not TriggeredAbility { TriggeringObject: { } entrant, Source: Permanent source, SourceObject: { } original } trigger
                || !ContextOpponents.AreOpposed(game.Self, trigger.Controller)
                || entrant.OnTheBattlefield != target || TrackedObject.OnBattlefield(source, original) is null
                || EntrantGrowthSetup.GrowthCondition(trigger) is not { } comparison) continue;

            var body = entrant.BattlefieldBody;
            var own = source.CurrentCreatureBody();
            if (comparison.Matches(body, own)
                && !comparison.Matches((body.Power + change.Power, body.Toughness + change.Toughness), own))
                return true;
        }
        return false;
    }
}
