using System.Diagnostics;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CopyOwnCastInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task OnlyTheExactCastFiresOnABoardOfNamesakes(int sameName)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(5733));
        using var game = NewGame(4);
        var fixture = CardDefinition.Artifact(Fixture, "{1}").WithAbility(ReadLine()).Build();
        for (var i = 0; i < sameName; i++)
            game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice));
        var source = game.Place(game.Alice, (Card)DefinitionBuild.Build(fixture, game.Alice), ZoneType.Hand);
        var copies = game.Record<SpellCopiedEvent>();
        using var process = Process.GetCurrentProcess();
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        var cpu = process.TotalProcessorTime;

        await SelfCastEventGame.Cast(game, game.Alice, source);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.Single(copies);
        Assert.Equal(sameName + 2, game.Alice.Zones.Battlefield.Count);
        Assert.Single(Tokens(game.Alice, source.Name));
        output.WriteLine($"{sameName} namesakes: {GC.GetTotalAllocatedBytes(true) - bytes:N0} bytes, "
            + $"{(process.TotalProcessorTime - cpu).TotalMilliseconds:F0} ms CPU.");
    }
}
