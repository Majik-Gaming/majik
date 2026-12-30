using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LinkedDamageSpellGame : BoardSpellGame
{
    internal const string Card = "Searing Blaze";
    internal const string Subject = "target player or planeswalker and 1 damage to target creature that player or that planeswalker's controller controls";

    internal override string Row => LinkedDamageSpellRow.Partition;
    internal override string Words => "Fixture deals 1 damage to " + Subject;
    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("that player", "you", StringComparison.Ordinal),
        Words.Replace("controller controls", "owner controls", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        LinkedBoard(game, casters, foe, landfall: false);

    internal static Board LinkedBoard(TestGame game, IReadOnlyList<Player> casters, Player foe, bool landfall)
    {
        var wall = (Permanent)Put(game, foe, "Wall of Stone");
        // A creature the player named by the first slot does not control is forbidden.
        Put(game, game.Players.First(player => player != foe), "Wall of Stone");
        var startingLife = foe.LifeTotal;
        if (landfall) game.Enter(casters[0], "Mountain");
        var total = casters.Count + (landfall ? casters.Count(player => player == casters[0]) * 2 : 0);
        return new(() => $"{startingLife - foe.LifeTotal}/{wall.MarkedDamage}", $"{total}/{total}")
        {
            Slots = [new([foe], null), new([wall], [wall])],
        };
    }
}

[Trait("Category", "Guard")]
public sealed class LinkedDamageSpellProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = LinkedDamageSpellRow.Partition;
    private const string Blaze = LinkedDamageSpellGame.Card;

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{new LinkedDamageSpellGame().Words}", "Fixture"));

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task FourSeats() => SpellRowGame.For(Row).PlayCard(Blaze, Variant.Plain, 4);

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task AnotherSeatCastsTheOwnersCard() => SpellRowGame.For(Row).PlayCard(Blaze, Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task TheCopyChecksItsOwnLandfall() => SpellRowGame.For(Row).PlayCard(Blaze, Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task CounteredAndCastAgain() => ((BoardSpellGame)SpellRowGame.For(Row)).CounteredThenCastAgain(Blaze, Variant.Plain);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task ResolvesWithAReplacementInPlay() => ((BoardSpellGame)SpellRowGame.For(Row))
        .Play(Blaze, Variant.Plain, 4, restInPeace: true);
}
