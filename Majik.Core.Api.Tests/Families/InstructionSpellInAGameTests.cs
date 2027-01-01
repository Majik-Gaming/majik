using Majik.TestSupport;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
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

    private static readonly BorrowCreatureSpellRow BorrowCreature = new();

    internal static bool ReplacesFirstParagraph(CardEntity card, PrintedLine sibling) =>
        Family.Read(card, sibling) is { } read && InstructionSpellFamily.PartitionOf(read) == ConditionedSpellRow.Name
        && Family.DefineSpell(read)?.Effect is EffectDef.InsteadIf;

    public static bool Plays(CardEntity card, PrintedLine line)
    {
        // The search games prove the declared instruction, including exact choices and the public reveal.
        if (QualifiedLibrarySearchObserver.Reads(line.Text) && Family.Read(card, line) is { } reading
            && InstructionSpellFamily.PartitionOf(reading) == SearchInstructionRow.Name)
            return NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces.Any(face => face.Spell is not null) == true;

        if (SplitSpellPrinting.CanGenerateSpellPair(card))
            return NamedCardFactory.DeclaredDefinitionOf(card.Name) is { HasSplitSpellFaces: true };

        // The legacy control verb checks the object's type again before granting haste and P/T.
        // The borrow row proves the ordered definition, which follows the original object (CR 608.2c, 611.2c).
        return !BorrowCreature.Candidate(line.Text) || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;
    }

    [SlicedTheory(CardRows = true)]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryLine_DoesWhatItsRowSays(string name) => Plays(name);

    // Each card again with four players at the table.
    [SlicedTheory(CardRows = true)]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryLine_DoesWhatItsRowSaysAtFourSeats(string name)
    {
        if (SpellParagraphsInAGameTests.BorrowsThenCastsFromHand(name))
        {
            await SpellParagraphsInAGameTests.PlayBorrowThenCast(name, 4);
            return;
        }
        if (RoleAndIncubateInstructionInAGameTests.HasComposedRole(name))
        {
            await RoleAndIncubateInstructionInAGameTests.PlaySpell(name, 4);
            return;
        }
        foreach (var line in Family.LinesOf(name))
            if (PermanentBanGame.IsDetain(line.Text)) await PermanentBanGame.PlayDetain(name, line.Text, Variant.Plain, seats: 4);
            else await SpellRowGame.For(InstructionSpellFamily.PartitionOf(line.Reading)).PlayCard(name, Variant.Plain, seats: 4);
    }

    private static async Task Plays(string name)
    {
        if (SpellParagraphsInAGameTests.BorrowsThenCastsFromHand(name))
        {
            await SpellParagraphsInAGameTests.PlayBorrowThenCast(name, Table.MinimumSeats);
            return;
        }
        if (RoleAndIncubateInstructionInAGameTests.HasComposedRole(name))
        {
            await RoleAndIncubateInstructionInAGameTests.PlaySpell(name, Table.MinimumSeats);
            return;
        }
        foreach (var line in Family.LinesOf(name))
            if (PermanentBanGame.IsDetain(line.Text)) await PermanentBanGame.PlayDetain(name, line.Text, Variant.Plain);
            else await SpellRowGame.For(InstructionSpellFamily.PartitionOf(line.Reading)).PlayCard(name, Variant.Plain);
    }
}
