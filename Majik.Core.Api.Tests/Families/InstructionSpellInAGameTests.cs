using Majik.TestSupport;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Game;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every card <see cref="InstructionSpellFamily"/> claims is played by the games of its row.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(InstructionSpellFamily.FamilyName)]
public sealed class InstructionSpellInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(InstructionSpellFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(Plays);

    public static bool Plays(CardEntity card, PrintedLine line) =>
        !SplitCards.IsOrdinarySpellPair(card) || NamedCardFactory.DeclaredDefinitionOf(card.Name) is { HasSplitSpellFaces: true };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryLine_DoesWhatItsRowSays(string name) => Plays(name);

    // Each card again with four players at the table.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryLine_DoesWhatItsRowSaysAtFourSeats(string name)
    {
        foreach (var line in Family.LinesOf(name))
            await SpellRowGame.For(InstructionSpellFamily.PartitionOf(line.Reading)).PlayCard(name, Variant.Plain, seats: 4);
    }

    private static async Task Plays(string name)
    {
        foreach (var line in Family.LinesOf(name))
            await SpellRowGame.For(InstructionSpellFamily.PartitionOf(line.Reading)).PlayCard(name, Variant.Plain);
    }
}
