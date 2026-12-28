using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PhaseOutInstructionGame : TriggerInstructionGame
{
    internal const string Joined = "it and up to one target creature you control phase out";
    internal const string Several = "it and up to two target creatures you control phase out";
    internal const string Others = "any number of other target creatures you control phase out";
    internal const string Optional = "up to one target creature phases out";
    internal const string Self = "this creature phases out";

    internal override string Id => "phase-out";
    internal override IReadOnlyList<string> Words => [Joined, Several, Others, Optional, Self];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at.Id == "self-entry" || at.Id == "your-step" && head == "At the beginning of your end step" && words == Self
            ? null : "CR 603.2: this row supplies the self-entry or a self-phasing end-step instruction.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == Self) return;
        var first = (Permanent)game.Place(you, "Grizzly Bears");
        var second = (Permanent)game.Place(you, "Hill Giant");
        var other = (Permanent)game.Place(Opponents(game, you)[0], "Llanowar Elves");
        game.Script(you).OtherTargets = request =>
        {
            Assert.Contains(first, request.LegalCandidates);
            Assert.Contains(second, request.LegalCandidates);
            Assert.Equal(words == Optional, request.LegalCandidates.Contains(other));
            Assert.Equal(words != Others, request.LegalCandidates.Contains(source));
            return words is Several or Others ? [first, second] : [first];
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var first = you.Zones.Battlefield.CardsView.OfType<Permanent>().SingleOrDefault(card => card.Name == "Grizzly Bears");
        var second = you.Zones.Battlefield.CardsView.OfType<Permanent>().SingleOrDefault(card => card.Name == "Hill Giant");
        var phases = game.Record<PermanentPhasedOutEvent>();
        return count =>
        {
            Assert.Equal(count, phases.Count);
            if (count == 0) return;
            var group = Assert.Single(phases).Permanents;
            var includesSource = words is Joined or Several or Self;
            Assert.Equal(includesSource, source.IsPhasedOut);
            if (words != Self) Assert.Contains(first, group);
            Assert.Equal(words is Several or Others, group.Contains(second));
            Assert.Equal((includesSource ? 1 : 0) + (words == Self ? 0 : words is Several or Others ? 2 : 1), group.Count);
        };
    }
}
