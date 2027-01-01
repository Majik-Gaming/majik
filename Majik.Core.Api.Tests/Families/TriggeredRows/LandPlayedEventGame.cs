using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LandPlayedEventGame : TriggerEventGame
{
    internal const string PrintedHead = "When you play another land";
    internal const string YourHead = "Whenever you play a land";

    internal override string Id => "land-played";
    internal override IReadOnlyList<string> Heads =>
        [.. LandPlayedTriggerFamily.Printed.Select(LandPlayedTriggerFamily.HeadOf)];

    internal override bool NamesPlayer(string head) => Shape(head).Who != TriggerPlayer.You;

    private static TriggerDef.LandPlayed Shape(string head) =>
        LandPlayedTriggerFamily.Printed.Single(printed => LandPlayedTriggerFamily.HeadOf(printed) == head);

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var shape = Shape(head);
        var rival = game.Players.Last(player => player != you);
        bool Queued() => game.Services.Triggers.QueuedSince(0).Any(firing => firing.Source == source);

        // CR 305.4: a land put onto the battlefield was not played.
        await game.EnterAsync(you, "Island");
        await game.EnterAsync(rival, "Island");
        Assert.False(Queued());
        var player = shape.Who == TriggerPlayer.You ? you : rival;
        var other = player == you ? rival : you;
        if (shape.Who != TriggerPlayer.APlayer) await Play(other, "Forest", fires: false);
        if (shape.Nonbasic) await Play(player, "Forest", fires: false);
        await Play(player, shape.Nonbasic ? "City of Traitors" : "Mountain", fires: true);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);

        async Task Play(Player by, string name, bool fires)
        {
            game.SetTurn(by);
            game.Services.LandDrops.SetMaxLandDropsThisTurn(by, 4);
            var land = game.Place(by, name, ZoneType.Hand);
            Assert.True(await game.ActAsync(by, new PriorityAction.PlayLand(land)));
            Assert.Equal(fires, Queued());
        }
    }
}
