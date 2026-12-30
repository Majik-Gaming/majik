using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"exile target ..., then return it" (CR 400.7, 603.7a), with the victims of
/// <see cref="DestroyTargetInstructionGame"/>: each comes back as a new object, at once or at the next end step and not
/// before, and no other is touched.</summary>
internal sealed class ExileReturnInstructionGame : TriggerInstructionGame
{
    private readonly PerGame<Permanent[]> _victims = new();
    private readonly PerGame<Action> _due = new();
    private readonly PerGame<Permanent> _nextEndSource = new();

    internal override string Id => "exile-return";

    internal override IReadOnlyList<string> Words =>
    [
        "exile target creature, then return it to the battlefield under its owner's control",
        "exile up to one target artifact, then return that card to the battlefield under its owner's control",
        "exile another target artifact, then return that card to the battlefield under your control",
        "you may exile target creature, then return that card to the battlefield under its owner's control",
        "exile target creature. Return that card to the battlefield under its owner's control at the beginning of the next end step",
        "exile up to one other target artifact. Return it to the battlefield under its owner's control at the beginning of the next end step",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        _victims[game] = DestroyTargetInstructionGame.Victims(game, you, head, words);
        if (head is EachPlayerStepEventGame.End or EachPlayerStepEventGame.TheEnd or EachPlayerStepEventGame.EachEnd
            && words.Contains("next end step", StringComparison.Ordinal))
            _nextEndSource[game] = source;
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var victims = _victims[game];
        var before = victims.Select(victim => victim.Ref).ToArray();
        var owners = victims.Select(victim => victim.Owner).ToArray();
        var later = words.Contains("next end step", StringComparison.Ordinal);
        var yours = words.Contains("under your control", StringComparison.Ordinal);
        void Returned(int times)
        {
            for (var i = 0; i < victims.Length; i++)
            {
                Assert.Equal(ZoneType.Battlefield, victims[i].Zone);
                Assert.Equal(i < times, victims[i].Ref != before[i]);
                Assert.Same(i < times && yours ? you : owners[i], victims[i].Controller);
            }
        }

        return times =>
        {
            if (!later)
            {
                Returned(times);
                return;
            }

            // An event inside a whole turn is looked at before that turn's end step; others have not reached one.
            Assert.All(victims.Take(times), victim => Assert.Equal(ZoneType.Exile, victim.Zone));
            _due[game] = () => Returned(times);
        };
    }

    internal override async Task Finish(TestGame game, Player you)
    {
        if (!_due.Remove(game, out var returned)) return;
        // The same watched end step can exile a victim again. The delayed return is independent of the source (CR 603.7a).
        if (_nextEndSource.Remove(game, out var source) && source.IsPresentOnBattlefield)
            game.Leave(source, ZoneType.Exile);
        if (_victims[game].Any(victim => victim.Zone == ZoneType.Exile))
        {
            // CR 603.7b: once an end step has begun, the delayed return waits for the following turn.
            var context = game.Context();
            var active = context.ActivePlayer ?? you;
            var seats = game.Players.ToList();
            game.SetTurn(seats[(seats.IndexOf(active) + 1) % seats.Count], turn: context.TurnNumber + 1);
            await game.BeginStepAsync(StepStateType.End);
            await game.ResolveAsync();
        }

        returned();
    }
}
