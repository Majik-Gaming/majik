using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class BorrowedQuotedTriggerEffectGame : TriggeredEffectGame
{
    private const string Head = "When ~ enters";
    private const string Target = "target creature an opponent controls";

    internal override string Id => "borrowed-quoted-trigger";
    internal override (string Trigger, string Effect) Example => (Head, BorrowedQuotedTriggerInstructionGame.WordsExample);
    internal override bool Aims => true;

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == Head && effect == Example.Effect
            ? new(trigger, Target, 0, 0, [], null, 0, []) { Own = this }
            : null;

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        foreach (var target in named) Fx.Tap(target, target.Controller!);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var target = Assert.Single(named);
        var resolved = firings > 0;
        Assert.Equal(resolved, target.Controller == you);
        Assert.Equal(!resolved, target.IsTapped);
        Assert.Equal(resolved, target.HasEffectiveKeyword("Haste"));
        Assert.Equal(resolved, target.HasEffectiveKeyword("Trample"));
        Assert.Equal(resolved, target.Abilities.OfType<TriggeredAbility>().Any(ability =>
            ability.Program is TriggerProgram.FrameProgram { Frame.When: TriggerDef.CombatDamageSelf }));
    }
}
