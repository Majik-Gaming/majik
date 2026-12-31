namespace Majik.Core.Tests.Definitions.Cases;

// Dies lines the triggered frame reads (#6296): each looks back at its source once (CR 603.6c, 603.10a, 700.4).
internal sealed class TriggeredFrameDiesDepartureCase : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        new("Archon of Justice", DepartureFirings.Dies),
        new("Callous Inspector", DepartureFirings.Dies),
        new("Chancellor Gorkon", DepartureFirings.Dies),
        new("Death's-Head Buzzard", DepartureFirings.Dies),
        new("Eyeblight Cullers", DepartureFirings.Dies),
        new("Greedy Freebooter", DepartureFirings.Dies),
        new("Destructor Dragon", DepartureFirings.Dies),
        new("Disease Carriers", DepartureFirings.Dies),
        new("Festering Goblin", DepartureFirings.Dies),
        new("Fire Snake", DepartureFirings.Dies),
        new("Front Porch Sentries", DepartureFirings.Dies),
        new("Goblin Gardener", DepartureFirings.Dies),
        new("Goblin Masons", DepartureFirings.Dies),
        new("Gulping Scraptrap", DepartureFirings.Dies),
        new("Havoc Demon", DepartureFirings.Dies),
        new("Hornet Harasser", DepartureFirings.Dies),
        new("Marker Beetles", DepartureFirings.Dies),
        new("Martyr for the Cause", DepartureFirings.Dies),
        new("Nocturnal Feeder", DepartureFirings.Dies),
        new("Noxious Dragon", DepartureFirings.Dies),
        new("Plague Dogs", DepartureFirings.Dies),
        new("Polluted Dead", DepartureFirings.Dies),
        new("Reliquary Monk", DepartureFirings.Dies),
        new("Specimen Collector", DepartureFirings.Dies),
        new("Symbiote Spawn", DepartureFirings.Dies),
        new("Triplicate Titan", DepartureFirings.Dies),
        new("Vengeant Vampire", DepartureFirings.Dies),
        new("Wretched Camel", DepartureFirings.Dies, GraveyardCard: "Sunscorched Desert"), // CR 603.4: true as each dies.
        new("Wurmcoil Larva", DepartureFirings.Dies),
    ];
}

// CR 603.6c, 603.10a, 700.4: these triggers look back at the departure before their modes are chosen.
internal sealed class ModalDepartureCase : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        new("Atsushi, the Blazing Sky", DepartureFirings.Dies),
        new("Momo, Playful Pet", new DepartureFirings(1, 1, 1)),
        new("Shambling Ghast", DepartureFirings.Dies),
    ];
}
