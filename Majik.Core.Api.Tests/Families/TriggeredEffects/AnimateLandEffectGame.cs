using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Target land becomes a P/T creature until end of turn. It's still a land." after a trigger (CR 205.1b,
/// 613.1d).</summary>
internal sealed class AnimateLandEffectGame : TriggeredEffectGame
{
    private const string StillALand = ". It's still a land";

    internal override string Id => "animate-land";
    internal override (string Trigger, string Effect) Example =>
        ("Whenever you cast a Spirit or Arcane spell", "target land becomes a 3/3 creature until end of turn" + StillALand);
    internal override bool Aims => true;

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect.EndsWith(StillALand, StringComparison.Ordinal)
        && InstructionGame.Read(effect[..^StillALand.Length]) is { AnimatesLand: true, PermanentTarget: { } target }
            ? new(trigger, "target " + target, 0, 0, [], null, 0, []) { Own = this }
            : null;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        foreach (var land in named.Where(card => card.IsPresentOnBattlefield))
        {
            Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
            Assert.Equal(firings > 0, CurrentCharacteristics.HasType(land, CardType.Creature));
        }
    }
}
