using Majik.Core.Cards;
using Majik.Core.Primitives;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class YouDiscardCardEventGame : TriggerEventGame
{
    internal override string Id => "you-discard-card";
    internal override IReadOnlyList<string> Heads => ["Whenever you discard a card"];

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is DrawIfYouDoDiscardInstructionGame or DrawDiscardReflexiveInstructionGame or WholeHandRedrawInstructionGame
        || then is JoinedInstructionGame && words.Contains("discard ", StringComparison.Ordinal)
        || then is PlayersDiscardInstructionGame && words.StartsWith("each player discards ", StringComparison.Ordinal)
        || then is KeywordActionGame && words.EndsWith(" connives", StringComparison.Ordinal)
            ? "CR 603.2, 701.9a: the controller discards again and fires the same trigger." : null;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var other = game.Players.First(player => player != you);
        Fx.DiscardCard(other, game.Place(other, "Island", ZoneType.Hand), wasCost: false);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        var discard = game.Place(you, "Forest", ZoneType.Hand);
        Fx.DiscardCard(you, discard, wasCost: false);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }
}

internal sealed class PermitDiscardedPlayInstructionGame : TriggerInstructionGame
{
    internal override string Id => "permit-discarded-play";
    internal override IReadOnlyList<string> Words =>
        ["you may exile that card from your graveyard. If you do, you may play that card this turn"];
    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is YouDiscardCardEventGame ? null : "CR 400.7, 701.9a: the discard supplies a card object.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        game.Script(you).QueueYesNo(true);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var card = Assert.Single(you.Zones.Graveyard.GetCards(), discarded => discarded.Name == "Forest");
        return times =>
        {
            if (times == 0) Assert.Equal(ZoneType.Graveyard, card.Zone);
            else
            {
                Assert.Equal(ZoneType.Exile, card.Zone);
                Assert.Same(you, Assert.IsAssignableFrom<Card>(card).RuntimeExileLandPlayAllowedPlayer);
            }
        };
    }
}
