namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.4, 707.2. The copy has no counters or power modifiers. The table has no Vraska
// and an empty hand. Supply a Lesson to exercise a true graveyard condition on both tokens.
internal sealed class ConditionalDepartureCases : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        new("Attendant of Vraska", default),
        new("Basri's Lieutenant", default),
        new("Burning-Eye Zubera", default),
        new("Deathknell Berserker", default),
        new("Dragonfly Swarm", default),
        new("Guildsworn Prowler", DepartureFirings.Dies),
        new("Promising Duskmage", default),
        new("Rushing-Tide Zubera", default),
        new("Slaughterhouse Bouncer", DepartureFirings.Dies),
        new("Sphinx of False Conclusions", default), // The copy is a token (CR 603.4).
        new("Walltop Sentries", DepartureFirings.Dies, GraveyardCard: "Introduction to Prophecy"),
    ];
}
