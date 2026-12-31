using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WatchedEntersOrAttacksEventGame : TriggerEventGame
{
    internal const string Head = "Whenever a commander you control enters or attacks";

    internal override string Id => WatchedEntersOrAttacksRow.Name;
    internal override IReadOnlyList<string> Heads => [Head];
    internal override int Halves => 2;
    internal override bool ItNamesSource => false;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is CounterThenRevealFirstLandInstructionGame or OptionalTopRevealLifeLossInstructionGame or SearchInstructionGame
                or LookAndTakeInstructionGame or LookAssignmentsInstructionGame
            || then is JoinedInstructionGame joined && joined.UsesOnlyController(words) ? null
            : "CR 603.2c, 608.2c: these games prove the ordered counter and reveal, optional top-card reveal, look at the top cards, and search.";

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        CauseHalf(0, game, you, source, head, watch);

    internal override async Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var commander = Designated(game, you, half == 0 ? ZoneType.Hand : ZoneType.Battlefield);
        if (half != 0)
        {
            await new SelfAttackEventGame().Cause(game, you, commander, head, watch);
            return;
        }

        var foe = game.Players.Last(seat => seat != you);
        var otherCommander = Designated(game, foe, ZoneType.Hand);
        var noncommander = Creature(game, you, ZoneType.Hand);
        using (game.Services.Zones.Simultaneously())
        {
            game.Services.Zones.MoveCard(otherCommander, ZoneType.Hand, ZoneType.Battlefield, foe);
            game.Services.Zones.MoveCard(noncommander, ZoneType.Hand, ZoneType.Battlefield, you);
            game.Services.Zones.MoveCard(commander, ZoneType.Hand, ZoneType.Battlefield, you);
        }
        // Measure the instruction after the three cards have entered, before its trigger resolves (CR 603.3).
        var check = watch();
        await game.ResolveAsync();
        check(1);
    }

    // The product seats are modern fixtures. Designate exact cards in that game so a copy has its own identity.
    internal static Permanent Designated(TestGame game, Player owner, ZoneType zone, string name = "Isamaru, Hound of Konda")
    {
        var card = (Permanent)game.Place(owner, name, zone);
        game.Game.Commanders.Designate(card, owner, null);
        return card;
    }
}
