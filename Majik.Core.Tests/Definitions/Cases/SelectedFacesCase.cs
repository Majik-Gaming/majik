using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SelectedFacesCase : RecordCase<SelectedFaces>
{
    internal override IEnumerable<object> Different() =>
    [
        new SelectedFaces(CardDefinition.Creature("Name", "{1}{R}", 1, 2).Build(), FaceSelection.Back),
    ];

    protected override SelectedFaces Make() => new SelectedFaces(CardDefinition.Creature("Name", "{1}{R}", 1, 2).Build(), FaceSelection.Front);
}
