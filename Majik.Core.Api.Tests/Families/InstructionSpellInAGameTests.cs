using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every card <see cref="InstructionSpellFamily"/> claims is cast for X in a game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(InstructionSpellFamily))]
[PlaysFamily(InstructionSpellFamily.FamilyName)]
public sealed class InstructionSpellInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(InstructionSpellFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [Theory]
    [MemberData(nameof(Cards))]
    public Task EveryLine_DrawsTheAnnouncedX(string name) => InstructionSpellGame.Plays(name, Variant.Plain);
}
