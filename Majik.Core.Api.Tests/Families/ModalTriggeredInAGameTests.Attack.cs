using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ModalTriggeredInAGameTests
{
    private const string Kavu = "Territorial Kavu";

    // Every card of the family is one of these three, played by the games of its own modes.
    public static IPlaysLine LineGame => CardLineGame.OfCard(async card =>
    {
        switch (card)
        {
            case Atsushi:
                await PlayExileMode(seats: 2, strict: false);
                await new ModalTriggeredInAGameTests().TheChosenTreasureModeSurvivesNestedForksAndCreatesExactlyThree();
                break;
            case Gargaroth:
                for (var mode = 0; mode < 3; mode++) await PlayCombatMode(mode, blocks: false);
                break;
            case Kavu:
                await PlayAttackMode(card, seats: 2, mode: 0);
                await PlayAttackMode(card, seats: 2, mode: 1);
                break;
            default:
                Assert.Fail($"No game plays the modes of {card}.");
                break;
        }
    });

    [Fact]
    public void TheAttackParagraphReadsAndWritesBothModes()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Kavu)!;
        var line = Assert.Single(PrintedLines.Of(card), printed => printed.IsModal);
        var family = new ModalTriggeredLineFamily();
        var read = Assert.IsType<LineReading>(family.Read(card, line));
        family.TryRender(read).Should().Be(line.RecordText);
        family.Uncite(family.Cite(read), card).Should().Be(read);

        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(read)!.Value));
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, Kavu)!.Value.Call.Should()
            .Contain("AttackChoiceOf(\"rummage\", \"exile-up-to-one-card\", \"this creature\")");
        ModalTriggeredLineFamily.AttackChoiceOf("rummage", "exile-up-to-one-card", "this creature").Should().Be(frame);
    }

    [Theory]
    [InlineData(Kavu, 2, 0)]
    [InlineData(Kavu, 2, 1)]
    [InlineData(Kavu, 4, 0)]
    [InlineData(Kavu, 4, 1)]
    public Task TheChosenAttackModeIsTheOneThatHappens(string card, int seats, int mode) => PlayAttackMode(card, seats, mode);

    private static async Task PlayAttackMode(string card, int seats, int mode)
    {
        var seat = new TestSeat(Deck: ["Mountain", "Forest", "Island"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, carol: extra, dave: extra);
        var (you, foe) = (game.Alice, game.Players[^1]);
        var kavu = (Permanent)game.Place(you, card);
        game.Place(you, "Forest");
        var held = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var buried = game.Place(foe, "Hill Giant", ZoneType.Graveyard);
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(kavu, foe)]));
        game.Script(you).QueueMode(mode);
        if (mode == 1) game.Script(you).QueueTargets([buried]);
        else game.Script(you).QueueFromHand(held);

        await game.RunTurnAsync(you);

        buried.Zone.Should().Be(mode == 1 ? ZoneType.Exile : ZoneType.Graveyard);
        held.Zone.Should().Be(mode == 1 ? ZoneType.Hand : ZoneType.Graveyard);
    }
}
