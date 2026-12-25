namespace Majik.Core.Tests.Definitions.Cases;

// Dies lines of definitions written with the tap, untap and turn change rows: each looks back at its source once (CR 603.6c, 603.10a, 700.4).
internal sealed class GeneratedDiesDepartureCase : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        new("Dross Scorpion", DepartureFirings.Dies),
        new("Grim Physician", DepartureFirings.Dies),
        new("Undead Executioner", DepartureFirings.Dies),
        new("Splatter Goblin", DepartureFirings.Dies),
        new("Shambling Goblin", DepartureFirings.Dies),
        new("Undercity Dire Rat", DepartureFirings.Dies),
    ];
}
