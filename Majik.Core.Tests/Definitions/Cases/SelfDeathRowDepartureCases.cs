namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 700.4. A trigger on the card's own death, in either wording and alone or joined with an entry: one firing.
internal sealed class SelfDeathRowDepartureCases : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        new("Dunes of the Dead", DepartureFirings.Dies),
        new("Friendly Teddy", DepartureFirings.Dies),
        new("Runed Servitor", DepartureFirings.Dies),
        new("Bogardan Firefiend", DepartureFirings.Dies),
        new("Careless Celebrant", DepartureFirings.Dies),
        new("Footlight Fiend", DepartureFirings.Dies),
        new("Goblin Arsonist", DepartureFirings.Dies),
        new("Goblin Boom Keg", DepartureFirings.Dies),
        new("Gods' Eye, Gate to the Reikai", DepartureFirings.Dies),
        new("Hatching Plans", DepartureFirings.Dies),
        new("Implement of Examination", DepartureFirings.Dies),
        new("Implement of Ferocity", DepartureFirings.Dies),
        new("Implement of Improvement", DepartureFirings.Dies),
        new("Implement of Malice", DepartureFirings.Dies),
        new("Klingon Strike Force", DepartureFirings.Dies),
        new("Mudbutton Torchrunner", DepartureFirings.Dies),
        new("Munitions Enthusiast", DepartureFirings.Dies),
        new("Nutrient Block", DepartureFirings.Dies),
        new("Perilous Myr", DepartureFirings.Dies),
        new("Pitchburn Devils", DepartureFirings.Dies),
        new("Pyre Spawn", DepartureFirings.Dies),
        new("Retributive Wand", DepartureFirings.Dies),
        new("Scuttling Doom Engine", DepartureFirings.Dies),
        new("Sell-Sword Brute", DepartureFirings.Dies),
        new("Smoldering Efreet", DepartureFirings.Dies),
        new("Storm God's Oracle", DepartureFirings.Dies),
        new("Tibalt's Rager", DepartureFirings.Dies),
        new("Apex Witchstalker", DepartureFirings.Dies),
        new("Ashen Rider", DepartureFirings.Dies),
        new("Elder Owyn Lyons", DepartureFirings.Dies, GraveyardCard: "Mind Stone"),
        new("Mephitic Draught", DepartureFirings.Dies),
        new("Prized Statue", DepartureFirings.Dies),
        new("Cynette, Jelly Drover", DepartureFirings.Dies),
        new("Nimblewright Schematic", DepartureFirings.Dies),
    ];
}
