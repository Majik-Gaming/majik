using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class OwnerGraveyardDepartureEventGame : TriggerEventGame
{
    internal const string Condition = "this card is in your graveyard";
    internal const string Yours = "Whenever a nontoken creature is put into your graveyard from the battlefield, if " + Condition;
    internal const string Opponents = "When a creature is put into an opponent's graveyard from the battlefield, if " + Condition;

    internal override string Id => "owner-graveyard-departure";
    internal override ZoneType SourceStartsIn => ZoneType.Graveyard;
    internal override string CannotChangeSource => "CR 400.7: the source in the graveyard is not a permanent.";
    internal override IReadOnlyList<string> Heads => [Yours, Opponents];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foe = game.Players.Last(seat => seat != you);
        var owner = head == Yours ? you : foe;
        game.Leave(Creature(game, owner == you ? foe : you), ZoneType.Graveyard);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        if (head == Yours)
        {
            var token = Creature(game, owner);
            token.IsToken = true;
            game.Leave(token, ZoneType.Graveyard);
            Assert.Equal(0, game.Services.Triggers.PendingCount);
        }
        var victim = Creature(game, owner);
        victim.ChangeController(owner == you ? foe : you);
        game.Leave(victim, ZoneType.Graveyard);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }
}

internal sealed class SourceInGraveyardConditionGame : TriggerConditionGame
{
    internal override string Id => "source-in-graveyard";
    internal override bool HasDedicatedGame => true;
    internal override IReadOnlyList<string> Texts => [OwnerGraveyardDepartureEventGame.Condition];

    // GraveyardConditionInAGameTests changes the watched object and checks both CR 603.4 boundaries.
    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("The graveyard condition plays its own departure event.");
}

internal sealed class ExileSourceFromGraveyardInstructionGame : TriggerInstructionGame
{
    internal override string Id => "exile-source-from-graveyard";
    internal override IReadOnlyList<string> Words => ["exile this card"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is OwnerGraveyardDepartureEventGame ? null : "CR 400.7, 603.4: the source must be the same card in the graveyard.";

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = source.Zone;
        return times => Assert.Equal(times > 0 ? ZoneType.Exile : before, source.Zone);
    }
}
