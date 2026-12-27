using System.Diagnostics;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.CopyTriggeringCastInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class CopyTriggeringCastScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(20)]
    public async Task OneHundredWaitingTriggersReadTheSameCast(int targets)
    {
        const int watchers = 100;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(357));
        using var game = new TestGame(alice: new TestSeat(Deck: [.. Enumerable.Repeat("Forest", watchers + 1)]));
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();

        var frame = TriggerProductGame.Frame(Head, Instruction);
        var witness = CardDefinition.Creature("Fixture Copy Watcher", "", 1, 1).WithAbility(frame).Build();
        for (var i = 0; i < watchers; i++)
            game.Place(game.Alice, DefinitionBuild.Build(witness, game.Alice));

        var selected = Enumerable.Range(0, targets).Select(_ => game.Place(game.Bob, "Forest")).ToArray();
        var def = CardDefinition.Instant("Fixture Wide Cast", "{R}")
            .WithSpell(new SpellDef(targets == 0 ? default : Seq.Of(TargetSpec.Target("target land").Exactly(targets)),
                new EffectDef.GainLife(QuantityDef.Of(0)))).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(def, game.Alice), ZoneType.Hand);
        var copies = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        if (targets > 0) game.Script(game.Alice).QueueTargets(selected);
        game.Script(game.Alice).OtherTargets = _ => [];
        using var process = Process.GetCurrentProcess();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var cpu = process.TotalProcessorTime;

        await CannotBeCounteredGames.Cast(game, game.Alice, card, "R");
        Assert.Equal(watchers, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.Equal(targets > 0 ? watchers : 0, copies.Count);
        Assert.Equal(targets == 0 ? watchers : 0, draws.Count);
        Assert.All(copies, copy => Assert.Equal(selected, ((Majik.Core.Spells.Spell)copy.Spell).ChosenTargets));
        output.WriteLine($"{watchers} triggers with {targets} targets: {GC.GetTotalAllocatedBytes(true) - before:N0} bytes, "
            + $"{(process.TotalProcessorTime - cpu).TotalMilliseconds:F0} ms CPU.");
    }
}
