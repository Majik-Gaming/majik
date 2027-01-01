using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GainControlInstructionGame : TriggerInstructionGame
{
    private readonly PerGame<Permanent> _targets = new();

    internal override string Id => "gain-control";
    internal override IReadOnlyList<string> Words => ["gain control of target creature"];

    internal static bool Borrows(string words) =>
        words.Contains(GainControlRow.Prefix + "target ", StringComparison.Ordinal)
        || words.StartsWith("untap target ", StringComparison.Ordinal)
            && words.Contains("gain control of ", StringComparison.Ordinal);

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!Borrows(words)) return;
        var foe = Opponents(game, you)[^1];
        var target = (Permanent)game.Place(foe, words.Contains("target artifact", StringComparison.Ordinal)
            ? "Mind Stone" : "Grizzly Bears");
        target.Tap();
        _targets[game] = target;
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([target]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var target = Borrows(words) ? _targets[game] : Assert.IsAssignableFrom<Permanent>(
            game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed).OfType<TriggeredAbility>()
                .First(firing => firing.Source == source).TriggeringObject?.Card);
        var before = target.Controller;
        var tapped = target.IsTapped;
        var untaps = words.Contains("untap ", StringComparison.Ordinal) || words.Contains("Untap ", StringComparison.Ordinal);
        var haste = words.Contains(" gains haste ", StringComparison.Ordinal);
        var alreadyHasHaste = target.HasEffectiveKeyword("Haste");
        return times =>
        {
            // CR 611.2b: a source-dependent grant requires the stated condition even as the trigger resolves.
            var condition = !words.Contains("for as long as ", StringComparison.Ordinal)
                || source.IsPresentOnBattlefield && (!words.Contains("as you control ", StringComparison.Ordinal)
                    || source.Controller == you);
            Assert.Same(times > 0 && condition ? you : before, target.Controller);
            Assert.Equal(tapped && !(times > 0 && untaps), target.IsTapped);
            Assert.Equal(alreadyHasHaste || times > 0 && haste, target.HasEffectiveKeyword("Haste"));
        };
    }
}
