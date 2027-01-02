using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class BorrowedQuotedTriggerInstructionGame : TriggerInstructionGame
{
    internal const string WordsExample =
        "gain control of target creature an opponent controls until end of turn. Untap it. "
        + "Until end of turn, it gains trample, haste, and "
        + "\"Whenever this creature deals combat damage to a player, create that many tapped Treasure tokens.\"";

    private readonly PerGame<Permanent> _targets = new();

    internal override string Id => "borrowed-quoted-trigger";
    internal override IReadOnlyList<string> Words => [WordsExample];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        head == "When this creature enters" ? null
            : "CR 603.6a: borrowing a creature and granting it this quote is proved on the source's own creature entry.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var opponent = Opponents(game, you)[0];
        var target = TriggerEventGame.Creature(game, opponent);
        Fx.Tap(target, opponent);
        _targets[game] = target;
        game.Script(you).OtherTargets = request =>
        {
            Assert.Contains(target, request.LegalCandidates);
            return [target];
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var target = _targets[game];
        return times =>
        {
            Assert.Equal(1, times);
            Assert.Same(you, target.Controller);
            Assert.False(target.IsTapped);
            Assert.True(target.HasEffectiveKeyword("Haste"));
            Assert.True(target.HasEffectiveKeyword("Trample"));
            Assert.IsType<TriggerDef.CombatDamageSelf>(
                Assert.IsType<TriggerProgram.FrameProgram>(Assert.Single(target.Abilities.OfType<TriggeredAbility>()).Program).Frame.When);
        };
    }
}
