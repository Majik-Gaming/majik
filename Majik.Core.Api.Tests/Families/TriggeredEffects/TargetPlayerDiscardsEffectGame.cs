using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TargetPlayerDiscardsEffectGame : TriggeredEffectGame
{
    private static readonly TargetPlayerDiscardsInstructionGame Instruction = new();
    internal override string Id => Instruction.Id;
    internal override (string Trigger, string Effect) Example => ("When ~ dies", Instruction.Words[0]);

    internal override TriggeredWords? Read(string trigger, string effect) => Instruction.Words.Contains(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var opponent = InstructionGame.Opponent(game, you);
        for (var i = 0; i < 6; i++) game.Place(opponent, "Forest", ZoneType.Hand);
        game.Script(you).OtherTargets = request => [request.LegalCandidates.Single(target => ReferenceEquals(target, opponent))];
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var opponent = InstructionGame.Opponent(game, you);
        var amount = TargetPlayerDiscardsInstructionGame.Count(words.OwnWords!);
        for (var i = 0; i < game.Players.Count; i++)
        {
            Assert.Equal(was[i].Life, now[i].Life);
            var discarded = game.Players[i] == opponent ? firings * amount : 0;
            Assert.Equal(was[i].Hand.Count - discarded, now[i].Hand.Count);
        }
    }
}
