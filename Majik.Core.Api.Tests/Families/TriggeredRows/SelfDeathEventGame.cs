using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfDeathEventGame : TriggerEventGame
{
    internal override string Id => "self-death";

    internal override string? CannotChangeSource => "CR 400.7: the source has left the battlefield.";

    internal override bool ItNamesSource => true;

    internal override IReadOnlyList<string> Heads =>
        ["When this creature dies", "When this creature is put into a graveyard from the battlefield"];

    // Another creature dies first: it is no event of the source (CR 700.4).
    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        game.Leave(Creature(game, you), ZoneType.Graveyard);
        await game.ResolveAsync();
        game.Leave(source, ZoneType.Graveyard);
        var happened = watch();
        await game.ResolveAsync();

        happened(1);
    }
}
