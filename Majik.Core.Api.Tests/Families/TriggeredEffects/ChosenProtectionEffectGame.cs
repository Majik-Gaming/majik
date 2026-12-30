using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[target] gains protection from [a quality of your choice] until end of turn" after a trigger (CR 608.2d).</summary>
internal sealed class ChosenProtectionEffectGame : TriggeredEffectGame
{
    internal override string Id => "chosen-protection";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "target creature you control gains protection from the color of your choice until end of turn");
    internal override bool Aims => true;

    internal override TriggeredWords? Read(string trigger, string effect) =>
        InstructionGame.Read(effect) is { GrantsChosenProtection: true, PermanentTarget: { } target }
            ? new(trigger, "target " + target, 0, 0, [], null, 0, []) { Own = this }
            : null;

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        foreach (var player in game.Players)
            for (var firing = 0; firing < 4; firing++) InstructionGame.QueueColor(game, player);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        foreach (var target in named.Where(card => card.IsPresentOnBattlefield))
            Assert.Equal(firings > 0, Protection.HasProtectionFromColor(target, ManaColor.Red));
    }
}
