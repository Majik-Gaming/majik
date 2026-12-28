using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ReturnGraveyardArrivalsEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, Scene> _scenes = new();

    private sealed record Scene(Card Recent, Card Old, Card Opposing);

    internal override string Id => "return-graveyard-arrivals";

    internal override (string Trigger, string Effect) Example =>
        ("At the beginning of your end step", ReturnGraveyardArrivalsInstructionGame.Mandatory);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect is ReturnGraveyardArrivalsInstructionGame.Mandatory or ReturnGraveyardArrivalsInstructionGame.Optional
            ? new(trigger, "~", 0, 0, [], null, 0, [])
            {
                Own = this,
                OwnWords = effect,
                Optional = effect == ReturnGraveyardArrivalsInstructionGame.Optional,
            }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var recent = game.Place(you, "Hill Giant");
        var old = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var opposing = game.Place(game.Players.First(player => player != you), "Goblin Piker");
        _scenes.Add(game, new(recent, old, opposing));

        // The combat game starts a full turn after arranging the board. The step game is already in its turn.
        if (words.Trigger.Contains("deals combat damage", StringComparison.Ordinal))
            game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                Move();
                return PriorityAction.Pass;
            });
        else Move();

        void Move()
        {
            ScenarioKit.Leave(game, recent);
            ScenarioKit.Leave(game, opposing);
        }
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var (recent, old, opposing) = _scenes.GetValue(game, _ => throw new InvalidOperationException("Missing return scene"));
        for (var i = 0; i < game.Players.Count; i++)
        {
            var increased = firings > 0 && ReferenceEquals(game.Players[i], you) ? 1 : 0;
            Assert.Equal(was[i].Hand.Count + increased, now[i].Hand.Count);
            Assert.Equal(was[i].Life, now[i].Life);
        }
        Assert.Equal(firings > 0 ? ZoneType.Hand : ZoneType.Graveyard, recent.Zone);
        Assert.Equal(ZoneType.Graveyard, old.Zone);
        Assert.Equal(ZoneType.Graveyard, opposing.Zone);
    }
}
