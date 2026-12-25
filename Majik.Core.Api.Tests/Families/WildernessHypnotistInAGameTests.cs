using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Target red or green creature": every player's creature of either colour or both, and no other permanent
/// (CR 105.2, 115.1).</summary>
public sealed class WildernessHypnotistInAGameTests
{
    [Fact]
    public async Task It_offers_red_or_green_creatures_of_every_player()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, "Wilderness Hypnotist");
        source.ClearSummoningSickness();
        object[] legal =
        [
            game.Place(game.Alice, "Goblin Guide"), game.Place(game.Bob, "Llanowar Elves"),
            game.Place(game.Players[3], "Bloodbraid Elf"),
        ];
        foreach (var other in new[] { "Savannah Lions", "Ornithopter", "Blood Moon" }) game.Place(game.Bob, other);
        game.Script(game.Alice).OtherTargets = request => [request.LegalCandidates[^1]];

        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single()));

        Assert.Equivalent(legal, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates, strict: true);
    }
}
