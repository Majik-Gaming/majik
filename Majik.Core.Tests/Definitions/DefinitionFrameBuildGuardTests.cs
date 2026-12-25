using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Tests.Definitions.Cases;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// L5 (#4623), #6085 — every definition card the game knows is built by name through the one route, and what it holds is what
/// the cases of its frames say (<see cref="FrameCase{T}"/>): the whole ability list in printed order, the replacements it made and
/// nothing else. A frame with no case, a case that says no card has it while one does, and a case no card reaches each fail.
/// </summary>
[Trait("Category", "Guard")]
public class DefinitionFrameBuildGuardTests
{
    private readonly TestGame _game = new();

    /// <summary>The 20 cards of the L5 pilot: the sweep below must reach every one of them, so it can
    /// never pass with none (the generated registry of a build with no definition card is empty).</summary>
    internal static readonly string[] PilotCards =
    [
        "Fiery Hellhound", "Wall of Fire", "Char-Rumbler", "Dreadwing", "Viscid Lemures", "Relentless Hunter",
        "Boa Constrictor", "Ghost Warden", "Akki Drillmaster", "Kabuto Moth", "Atog", "Megatog",
        "Bloodthrone Vampire", "Dross Hopper", "Aven Trooper", "Fledgling Imp", "Krosan Archer",
        "Cackling Witch", "Dauntless Bodyguard", "Buccaneer's Bravado",
    ];

    [Fact]
    public void EveryFrameOfTheEngine_HasAFrameCase_NotAPlainRecordCase()
    {
        var frames = DefinitionCases.Inventory(typeof(CardDefinition).Assembly).Where(t => typeof(FrameDef).IsAssignableFrom(t)).ToList();

        frames.Should().HaveCountGreaterThan(30);
        FrameExpectations.NotFrameCases(frames, DefinitionCases.All).Should().BeEmpty();
    }

    [Fact]
    public void EveryDefinitionCardTheGameKnows_IsBuiltByNameThroughTheOneRoute_AndHoldsWhatItsFramesSay()
    {
        NamedCardFactory.GeneratedDefinitionNames.Should().NotBeEmpty("a guard over no card proves nothing");
        NamedCardFactory.GeneratedDefinitionNames.Should().Contain(PilotCards, "each pilot card is a definition card");
        var reached = new HashSet<Type>();
        var problems = new List<string>();

        foreach (var name in NamedCardFactory.GeneratedDefinitionNames)
        {
            var definition = NamedCardFactory.DefinitionOf(name)!;
            var replacementsBefore = _game.Services.Replacements.Count;

            // The route a deck card takes in a game: DeckCardBuilder.BuildForGame, the generated
            // by-name arm and nothing else (an old route would throw: DefinitionRoute).
            var built = (Card)_game.Game.CreateCard(_game.Alice, name);

            built.Definition.Should().BeSameAs(definition, name);
            // CR 716.4, 721.4 — an adventurer card outside the stack is named for its front face alone.
            var shown = definition.Layout == Layout.Adventure ? definition.Faces[0].Printed.Name : name;
            built.Name.Should().Be(shown);
            problems.AddRange(FrameExpectations.BuildProblems(
                name, definition.Faces[0], built, _game.Services.Replacements.Count - replacementsBefore, DefinitionCases.All, reached));

            problems.AddRange(FrameExpectations.OtherFaceCaseProblems(definition, DefinitionCases.All));

            // The other arms of the one route make the same card.
            NamedCardFactory.Create(name, _game.Alice)!.Name.Should().Be(shown);
            ((Card)DefinitionBuild.Build(definition, _game.Alice)).Definition.Should().BeSameAs(definition, name);
        }

        problems.Should().BeEmpty();
        FrameExpectations.Unreached(DefinitionCases.All, reached, onACopy: false).Should().BeEmpty(
            "a case that says what a built card holds is proved by a card that has the frame");
    }
}
