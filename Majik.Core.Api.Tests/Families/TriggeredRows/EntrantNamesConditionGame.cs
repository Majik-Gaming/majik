using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The board conditions' upkeep fixture cannot name the entrant played by <see cref="EntrantNamesInAGameTests"/>.</summary>
internal sealed class EntrantNamesConditionGame : TriggerConditionGame
{
    internal const string Text = "it doesn't have the same name as another creature you control or a creature card in your graveyard";

    internal override string Id => "entrant-names";
    internal override IReadOnlyList<string> Texts => [Text];
    internal override bool HasDedicatedGame => true;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("An entry must supply the object whose names are compared.");
}
