using Majik.Core.Services;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfEntryEventGame : TriggerEventGame
{
    internal override string Id => "self-entry";

    internal override bool ItNamesSource => true;

    internal override string? CopyEntersAgain(string head) =>
        "CR 104.4b, 707.2: the copy would have this ability and trigger on its own entry.";

    internal override IReadOnlyList<string> Heads => ["When this creature enters"];

    internal override IReadOnlyList<string> HostedHeads => ["When this Aura enters"];

    internal override ZoneType SourceStartsIn => ZoneType.Hand;

    // Another creature enters first: it is no event of the source (CR 603.6a).
    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var untapped = head.EndsWith(" enters untapped", StringComparison.Ordinal);
        if (untapped)
        {
            game.Place(you, "Forest");
            game.Place(you, "Forest");
        }
        var other = Creature(game, you, ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(other, ZoneType.Hand, ZoneType.Battlefield, you);
        // A target for an incoming counter trigger is already waiting on the stack (CR 117.7, 603.3d).
        if (game.Services.Stack.Top is null) await game.ResolveAsync();
        // CR 303.4f: the Aura enters attached to the host chosen for it.
        var entry = head.Contains("this Aura", StringComparison.Ordinal)
            ? AuraEntry.AttachedTo(Creature(game, game.Players.Last(seat => seat != you))) : null;
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you, auraEntry: entry);
        if (untapped) Assert.False(source.IsTapped);
        var happened = watch();
        await game.ResolveAsync();

        happened(1);
    }
}
