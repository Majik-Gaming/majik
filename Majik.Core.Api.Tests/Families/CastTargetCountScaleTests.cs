using System.Diagnostics;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.CastWithTargetsInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class CastTargetCountScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(20)]
    public async Task OneHundredWatchersSeeTheSameAnnouncement(int choices)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var frame = TriggerProductGame.Frame(Head, "you gain 1 life");
        var watcher = CardDefinition.Creature("Fixture Cast Watcher", "", 1, 1).WithAbility(frame).Build();
        for (var index = 0; index < 100; index++)
            game.Place(game.Alice, DefinitionBuild.Build(watcher, game.Alice));
        var targets = Seq.Of(Enumerable.Repeat(TargetSpec.Player(), choices).ToArray());
        var effect = new EffectDef.GainLife(QuantityDef.Of(1));
        var definition = CardDefinition.Instant("Fixture Many Clauses", "{R}").WithSpell(new SpellDef(targets, effect)).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "R");

        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        Assert.True(await game.CastAsync(game.Alice, card, Enumerable.Repeat<object>(game.Bob, choices).ToArray()));
        output.WriteLine($"{choices} choices: {(process.TotalProcessorTime - cpu).TotalMilliseconds:F1} ms CPU, "
            + $"{GC.GetTotalAllocatedBytes(precise: true) - bytes:N0} bytes for the cast");

        var firings = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        Assert.Equal(choices == 0 ? 0 : 100, firings.Length);
        Assert.All(firings, firing => Assert.Equal(choices, firing.TriggeringAmount));
    }
}
