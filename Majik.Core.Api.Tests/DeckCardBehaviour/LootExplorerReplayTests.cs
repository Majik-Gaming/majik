using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
public sealed class LootExplorerReplayTests
{
    private const string Loot = "Loot, Exuberant Explorer";

    [Fact]
    public async Task DecliningThePrivateLookReplaysTheSeededLibraryOrder()
    {
        var table = Position();
        using var facade = table.Facade;
        var loot = table.In(table.Alice, ZoneType.Battlefield, Loot);
        var activated = false;
        string[]? before = null;
        string[]? after = null;
        GameSnapshot? resolved = null;
        table.LibraryPickAnswer = prompt =>
        {
            Assert.Equal(table.Alice.Id, prompt.PlayerId);
            Assert.Equal(0, prompt.ChoiceView?.Min);
            var shown = Assert.IsAssignableFrom<IReadOnlyList<CardSnapshotDto>>(prompt.LibraryView);
            Assert.Equal(6, shown.Count);
            Assert.NotEmpty(prompt.Candidates!);
            before = LibraryNames(facade);
            Assert.Equal(before.Take(6), shown.Select(card => card.Name));
            return new ChooseLibraryPickCommand(null);
        };

        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || prompt.LegalActions is not { } legal) return null;
            if (!activated && legal.ActivatableAbilities.FirstOrDefault(ability => ability.PermanentInstanceId == loot.InstanceId) is { } activation)
            {
                activated = true;
                return new ActivateAbilityCommand(loot.InstanceId, activation.AbilityId);
            }
            if (before is not null && resolved is null && facade.LiveStack.IsEmpty)
            {
                after = LibraryNames(facade);
                resolved = facade.SaveSnapshot();
            }
            return null;
        });

        Assert.Empty(table.Problems);
        Assert.True(activated);
        Assert.NotNull(before);
        Assert.NotNull(after);
        Assert.NotNull(resolved);
        Assert.Equal(before.Skip(6), after.Take(before.Length - 6));
        Assert.Equal(before.Take(6).Order(), after.TakeLast(6).Order());
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(resolved))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(after, LibraryNames(replay));
    }

    private static string[] LibraryNames(GameFacade facade) =>
        facade.Alice.Zones.Library.CardsView.Select(card => card.Name).ToArray();

    private static LiveTable Position()
    {
        var table = LiveTable.Create(new Seat(
            Battlefield: [Loot, "Forest", "Forest", "Forest", "Forest", "Forest", "Forest"],
            Library:
            [
                "Grizzly Bears", "Hill Giant", "Memnite", "Ornithopter", "Llanowar Elves", "Craw Wurm", "Sakura-Tribe Elder",
                "Elvish Mystic", "Fyndhorn Elves", "Reclamation Sage", "Scavenging Ooze", "Wood Elves", "Bear Cub",
                "Goreclaw, Terror of Qal Sisma", "Elvish Rejuvenator", "Llanowar Visionary",
            ], Wastes: 0), new Seat());
        table.KeepOpeningHands = true;
        table.Seed = 34873;
        ((Permanent)table.In(table.Alice, ZoneType.Battlefield, Loot)).ClearSummoningSickness();
        return table;
    }
}
