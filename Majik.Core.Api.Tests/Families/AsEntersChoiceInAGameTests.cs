using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every claimed card enters by a real move at three seats, its controller is asked the question its line prints and
/// nothing else, and the answer is that object's (CR 614.12, 607.2d, 400.7).</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(AsEntersChoiceFamily.FamilyName)]
public sealed class AsEntersChoiceInAGameTests
{
    private static readonly AsEntersChoiceFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    // A whole card's game asks the question on the real card; the line that reads the answer has its own family's game.
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new AsEntersChoiceInAGameTests().EveryClaimAsksAsItEntersAndKeepsTheAnswer(name));

    // A card with a hand-written factory asks in its own code; only a card built from its definition is this family's.
    public static bool Plays(CardEntity card, PrintedLine line) => !FamilyCards.HandWritten(card.Name);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimAsksAsItEntersAndKeepsTheAnswer(string name)
    {
        foreach (var reading in Family.LinesOf(name).Select(line => line.Reading).Distinct())
        {
            var what = reading.Parameters[..reading.Parameters.IndexOf(';')];
            if (what == AsEntersChoiceFamily.CardNameWords)
            {
                using var gameWithNames = new TestGame(carol: new(), dave: new());
                gameWithNames.Script(gameWithNames.Alice).QueueCardName("Mutavault");
                var entering = await gameWithNames.EnterAsync(gameWithNames.Alice, name);
                entering.ChoicesMade?.CardName.Should().Be("Mutavault");
                continue;
            }
            using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
            var table = Table.Of(game);
            var you = table.You;
            // An Aura that enters without being cast is put on something it can enchant (CR 303.4f).
            game.Place(you, "Forest");
            var yours = (Permanent)game.Place(you, "Grizzly Bears");
            var theirs = (Permanent)game.Place(table.Foe, "Hill Giant");
            var offered = new List<object>();
            game.Script(you).QueueChoice(options =>
            {
                offered.AddRange(options);
                return what switch
                {
                    AsEntersChoiceFamily.ColorWords => [ManaColor.Black],
                    AsEntersChoiceFamily.CreatureTypeWords => [options.Single(o => o.ToString() == "Goblin")],
                    AsEntersChoiceFamily.CreatureWords => [yours],
                    _ => [CardType.Instant],
                };
            });

            var card = (Card)await game.EnterAsync(you, name);

            var made = card.ChoicesMade;
            made.Should().NotBeNull($"{name} asks as it enters");
            switch (what)
            {
                case AsEntersChoiceFamily.ColorWords:
                    offered.Should().Equal(ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green);
                    made!.Color.Should().Be(ManaColor.Black);
                    break;
                case AsEntersChoiceFamily.CreatureTypeWords:
                    offered.Should().Contain(o => o.ToString() == "Elf").And.Contain(o => o.ToString() == "Goblin");
                    made!.CreatureType.Should().Be("Goblin");
                    break;
                case AsEntersChoiceFamily.CreatureWords:
                    offered.Should().Equal(new object[] { yours }, "another creature you control, never {0}", theirs.Name);
                    made!.Creature.Should().Be(yours.Ref);
                    break;
                default:
                    offered.Should().Equal(CardType.Artifact, CardType.Creature, CardType.Enchantment, CardType.Instant,
                        CardType.Sorcery);
                    made!.CardType.Should().Be(CardType.Instant);
                    break;
            }

            game.Leave(card, ZoneType.Graveyard);
            (card.ChoicesMade?.Color, card.ChoicesMade?.CreatureType, card.ChoicesMade?.Creature, card.ChoicesMade?.CardType)
                .Should().Be((null, null, null, null), "a card in a graveyard is a new object (CR 400.7)");
        }
    }

    [Theory]
    [InlineData("As this creature enters, choose a creature you control.")]
    [InlineData("As this artifact enters, choose a color other than white.")]
    [InlineData("As this creature enters, choose two colors.")]
    [InlineData("As this enchantment enters, choose a creature type and a color.")]
    [InlineData("As this enchantment enters, you may choose a color.")]
    [InlineData("As this enchantment enters, choose artifact, creature, enchantment, instant, or sorcery.")]
    [InlineData("When this creature enters, choose a color.")]
    public void NeighboringLinesAreNotRead(string text) =>
        Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Artifact Creature", OracleText = text }, text).Should().BeNull();
}
