using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

public sealed class PayableColorsTests
{
    // The engine proposes no Treasure, so the bot sizes the creature by the colors its symbols need at least.
    [Theory]
    [InlineData("Forest", 2)]
    [InlineData("Forest,Island", 2)]
    [InlineData("Forest,Island,Plains", 3)]
    public void AConvergeCreatureIsSizedWithAndWithoutATreasure(string lands, int colors)
    {
        using var game = new TestGame();
        var names = lands.Split(',');
        foreach (var name in names) game.Place(game.Alice, name);
        TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        var elf = game.Place(game.Alice, "Skyrider Elf", ZoneType.Hand);

        PayableColors.Count(game.Alice, elf, Math.Max(0, names.Length - 2)).Should().Be(colors);
    }
}
