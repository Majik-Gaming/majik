using FluentAssertions;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedDividedDamageInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task Pyrotechnics_LosesTheIllegalTargetsShare(int seats)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName("Pyrotechnics")!;
        var family = new InstructionSpellFamily();
        var reading = family.Read(printed, printed.OracleText!);
        reading.Should().NotBeNull();
        InstructionSpellFamily.PartitionOf(reading!).Should().Be(FixedDividedDamageSpellGame.Partition);

        using var game = Seats(seats);
        var target = game.Place(game.Bob, "Grizzly Bears", ZoneType.Battlefield);
        var spell = game.Place(game.Alice, "Pyrotechnics", ZoneType.Hand);
        game.AddMana(game.Alice, "4R");
        game.Script(game.Alice).QueueDamageDivision(3, 1);
        game.Script(game.Alice).QueueTargets([target, game.Bob]);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Unsummon", "U", target);
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Hand);
        game.Bob.LifeTotal.Should().Be(19);
    }
}
