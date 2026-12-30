namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a. These proved self-leave triggers look back at the permanent for every departure.
internal sealed class RevealSearchDepartureCases : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        new("Chittering Dispatcher", new(1, 1, 1)),
        new("Circuit Mender", new(1, 1, 1)),
        new("City Pigeon", new(1, 1, 1)),
        new("Delusions of Mediocrity", new(1, 1, 1)),
        new("Featherbrained Filcher", new(1, 1, 1)),
        new("Firemaw Kavu", new(1, 1, 1)),
        new("Grixis Slavedriver", new(1, 1, 1)),
        new("Papercraft Decoy", new(1, 1, 1)),
        new("Phyrexian Bloodstock", new(1, 1, 1)),
        new("Spellgorger Barbarian", new(1, 1, 1)),
        new("Thalakos Seer", new(1, 1, 1)),
        new("Tocasia's Onulet", new(1, 1, 1)),
    ];
}
