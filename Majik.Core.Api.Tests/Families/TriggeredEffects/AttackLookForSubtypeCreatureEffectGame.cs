using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttackLookForSubtypeCreatureEffectGame : TriggeredEffectGame
{
    private const string Witness = AttackLookForSubtypeCreatureInstructionGame.Witness;

    internal override string Id => AttackLookForSubtypeCreatureRow.Name;

    internal override (string Trigger, string Effect) Example =>
        ("Whenever ~ attacks", AttackLookForSubtypeCreatureInstructionGame.Example);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        LookForSubtypeCreaturePhrase.Read(SliceInfo.Sentence(effect)) is not null
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        LookAndTakeEffectGame.Stock(game, you, [Witness]);
        for (var i = 0; i < 6; i++)
            game.Script(you).QueueLibraryPick(eligible => eligible.First());
    }

    internal override bool ChangesUnnamed(Permanent permanent) => permanent.Name == Witness;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var taken = seat == mine ? firings : 0;
            Assert.Equal(was[seat].Library - taken, now[seat].Library);
            Assert.Equal(was[seat].Battlefield.Count(card => card == Witness) + taken,
                now[seat].Battlefield.Count(card => card == Witness));
        }
    }
}
