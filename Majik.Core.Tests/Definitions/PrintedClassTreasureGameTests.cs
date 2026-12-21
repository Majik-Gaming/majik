using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

public sealed class PrintedClassTreasureGameTests
{
    private const string Talent = "Alchemist's Talent";

    [Fact]
    public async Task PrintedEntryCreatesTwoTappedTreasures()
    {
        using var game = new TestGame();
        var talent = BuildTalent(game);

        await game.EnterAsync(game.Alice, talent);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.Name == "Treasure")
            .Should().HaveCount(2).And.OnlyContain(c => c.IsTapped);
    }

    private static Permanent BuildTalent(TestGame game) => (Permanent)DefinitionBuild.Build(
        EmbeddedCardRepository.Shared.GetByName(Talent)!.Print, game.Alice);
}
