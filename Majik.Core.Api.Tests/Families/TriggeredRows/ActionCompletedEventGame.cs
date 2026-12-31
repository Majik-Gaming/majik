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
    internal const string Surveil = "Whenever you surveil";
    internal const string ScryOrSurveil = "Whenever you scry or surveil";
    internal const string Explore = "Whenever a creature you control explores";
    internal const string Connive = "Whenever a creature you control connives";

    internal override string Id => "action-completed";
    internal override IReadOnlyList<string> Heads => [Surveil, ScryOrSurveil, Explore, Connive];
    internal override int Halves => 2;
    private readonly PerGame<Permanent> _subjects = new();

    internal static bool NamesCreature(string head) => head is Explore or Connive;

    internal Permanent Subject(TestGame game) => _subjects[game];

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
        var pending = game.Services.Triggers.PendingCount;
        if (Publish(game, you, head, half) is { } subject) _subjects[game] = subject;
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(pending), it => it.Source == source));
        Assert.Same(you, firing.Controller);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }

    internal static Permanent? Publish(TestGame game, Player you, string head, int half = 0)
    {
        var action = head switch
        {
            ScryOrSurveil when half == 0 => KeywordActionFamilies.Scry,
            Explore => KeywordActionFamilies.Explore,
            Connive => KeywordActionFamilies.Connive,
            _ => KeywordActionFamilies.Surveil,
        };
        var opponent = InstructionGame.Opponent(game, you);
        var subject = NamesCreature(head) ? Creature(game, you) : null;
        var opposingCreature = subject is null ? null : Creature(game, opponent);
        using (game.Game.EnterScope())
        {
            var bus = game.Services.EventBus;
            bus.Publish(Completed(action, opponent, opposingCreature));
            bus.Publish(Completed(KeywordActionFamilies.Mill, you, subject));
            bus.Publish(Completed(action, you, subject));
        }
        return subject;

        static KeywordActionEvent Completed(string action, Player actor, Permanent? permanent) =>
            permanent is null ? new(action, actor, 1, []) : new(action, actor, 1, permanent, permanent.Ref);
    }
}
