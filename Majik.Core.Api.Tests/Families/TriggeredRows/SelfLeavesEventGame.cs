using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfLeavesEventGame : TriggerEventGame
{
    internal override string Id => "self-leaves";
    internal override string? CannotChangeSource => "CR 400.7: the source has left the battlefield.";
    internal override bool ItNamesSource => true;
    internal override IReadOnlyList<string> Heads => ["When this creature leaves the battlefield"];

    internal override bool LimitsControllerOnlyInstructions => true;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is PlayersDrawInstructionGame && words.StartsWith("target opponent draws ", StringComparison.Ordinal)
            ? null : "Only the targeted draw uses this departure in the product.";

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        game.Leave(Creature(game, you), ZoneType.Exile);
        await game.ResolveAsync();
        game.Leave(source, ZoneType.Exile);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }
}
