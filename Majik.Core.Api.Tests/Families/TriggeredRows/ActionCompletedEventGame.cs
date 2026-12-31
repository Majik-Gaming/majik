using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ActionCompletedEventGame : TriggerEventGame
{
    private const string Surveil = "Whenever you surveil";
    private const string ScryOrSurveil = "Whenever you scry or surveil";
    private const string Explore = "Whenever a creature you control explores";
    private const string Connive = "Whenever a creature you control connives";

    internal override string Id => "action-completed";
    internal override IReadOnlyList<string> Heads => [Surveil, ScryOrSurveil, Explore, Connive];
    internal override int Halves => 2;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words)
    {
        var repeats = head switch
        {
            Surveil => words.Contains("surveil ", StringComparison.Ordinal),
            ScryOrSurveil => words.Contains("surveil ", StringComparison.Ordinal) || words.Contains("scry ", StringComparison.Ordinal),
            Explore => words.Contains(" explore", StringComparison.Ordinal),
            Connive => words.Contains(" connive", StringComparison.Ordinal),
            _ => false,
        };
        return repeats ? "CR 603.2, 104.4b: the instruction can repeat its own trigger." : null;
    }

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        CauseHalf(0, game, you, source, head, watch);

    internal override async Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var action = head switch
        {
            ScryOrSurveil when half == 0 => KeywordActionFamilies.Scry,
            Explore => KeywordActionFamilies.Explore,
            Connive => KeywordActionFamilies.Connive,
            _ => KeywordActionFamilies.Surveil,
        };
        var opponent = InstructionGame.Opponent(game, you);
        var subject = Creature(game, you);
        var opposingCreature = Creature(game, opponent);
        var creatureAction = head is Explore or Connive;
        var pending = game.Services.Triggers.PendingCount;
        using (game.Game.EnterScope())
        {
            var bus = game.Services.EventBus;
            bus.Publish(new KeywordActionEvent(action, opponent, 1, opposingCreature, opposingCreature.Ref));
            bus.Publish(new KeywordActionEvent(KeywordActionFamilies.Mill, you, 1, subject, subject.Ref));
            bus.Publish(creatureAction ? new KeywordActionEvent(action, you, 1, subject, subject.Ref)
                : new KeywordActionEvent(action, you, 1, []));
        }

        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(pending), it => it.Source == source));
        Assert.Same(you, firing.Controller);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }
}
