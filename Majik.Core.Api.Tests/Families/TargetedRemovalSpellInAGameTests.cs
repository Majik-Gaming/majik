using Majik.TestSupport;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The family of a paragraph of an instant or sorcery that destroys or exiles one chosen permanent (CR 608.2b, 701.8,
/// 701.13). Every card whose only paragraph it is is cast in a real game: it may choose exactly what its words name, and
/// that permanent alone leaves.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(TargetedRemovalSpellFamily.FamilyName)]
public sealed class TargetedRemovalSpellInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => TargetedRemovalSpellGame.Plays(name, Variant.Plain));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TargetedRemovalSpellFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryCard_RemovesOnlyWhatItsWordsName(string name) => TargetedRemovalSpellGame.Plays(name, Variant.Plain);
}
