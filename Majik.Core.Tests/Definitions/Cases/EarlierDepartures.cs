using Majik.Core.Abilities;

namespace Majik.Core.Tests.Definitions.Cases;

// Pre-discovery named faces. Add new cases in their own files.
internal sealed class EarlierDepartures : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        .. LeavesBattlefield(),
        .. DiesOrEntersGraveyard(),
        new("Soulherder", new(0, 0, 1)),
        new("Ketramose, the New Dawn", new(0, 0, 1)),
        new("Worldspine Wurm", new(2, 2, 0), ZoneTriggerTiming.Arrival),
        new("Carrot Cake", new(0, 1, 0)),
        new("Disturbing Mirth", new(0, 1, 0)),
        new("Heaped Harvest", new(0, 1, 0)),
        new("Mayhem Devil", new(0, 1, 0)),
        new("Mortician Beetle", new(0, 1, 0)),

        // These watchers function in the graveyard and do not fire for their own departure.
        new("Bridge from Below", default, ZoneTriggerTiming.LookBack),
        new("Curious Cadaver", default, ZoneTriggerTiming.LookBack),
        new("Bloodghast", default, ZoneTriggerTiming.Ordinary),
        new("Creeping Chill", default, ZoneTriggerTiming.Ordinary),
        new("Narcomoeba", default, ZoneTriggerTiming.Ordinary),
        new("Ovalchase Daredevil", default, ZoneTriggerTiming.Ordinary),
        new("Prized Amalgam", default, ZoneTriggerTiming.Ordinary),
        new("Sword of the Meek", default, ZoneTriggerTiming.Ordinary),
    ];

    private static IEnumerable<NamedDeparture> LeavesBattlefield() =>
    [
        new("Animate Dead", new(1, 1, 1)),
        new("Detention Sphere", new(1, 1, 1)),
        new("Emrakul, the World Anew", new(1, 1, 1)),
        new("Experimental Synthesizer", new(1, 1, 1)),
        new("Keldon Marauders", new(1, 1, 1)),
        new("Reveillark", new(1, 1, 1)),
        new("Severance Priest", new(1, 1, 1)),
        new("Skyclave Apparition", new(1, 1, 1)),
        new("Slogurk, the Overslime", new(1, 1, 1)),
        new("Spell Queller", new(1, 1, 1)),
        new("Sundering Titan", new(1, 1, 1)),
        new("Thought-Knot Seer", new(1, 1, 1)),
        new("Thragtusk", new(1, 1, 1)),
        new("Tidehollow Sculler", new(1, 1, 1)),
        new("Vesperlark", new(1, 1, 1)),
    ];

    private static IEnumerable<NamedDeparture> DiesOrEntersGraveyard() =>
    [
        new("Aetherworks Marvel", DepartureFirings.Dies),
        new("Arcbound Ravager", DepartureFirings.Dies),
        new("Arcbound Stinger", DepartureFirings.Dies),
        new("Arcbound Worker", DepartureFirings.Dies),
        new("Aven Fisher", DepartureFirings.Dies),
        new("Blood Artist", DepartureFirings.Dies),
        new("Chromatic Star", DepartureFirings.Dies),
        new("Conclave Mentor", DepartureFirings.Dies),
        new("Cruel Celebrant", DepartureFirings.Dies),
        new("Enduring Courage", DepartureFirings.Dies),
        new("Enduring Curiosity", DepartureFirings.Dies),
        new("Enduring Innocence", DepartureFirings.Dies),
        new("Enduring Tenacity", DepartureFirings.Dies),
        new("Enduring Vitality", DepartureFirings.Dies),
        new("Falkenrath Noble", DepartureFirings.Dies),
        new("Fear of Lost Teeth", DepartureFirings.Dies),
        new("Festering Mummy", DepartureFirings.Dies),
        new("Flagstones of Trokair", DepartureFirings.Dies),
        new("Glen Elendra Archmage", DepartureFirings.Dies),
        new("Goldvein Hydra", DepartureFirings.Dies),
        new("Hangarback Walker", DepartureFirings.Dies),
        new("Heartfire Hero", DepartureFirings.Dies),
        new("Ichor Wellspring", DepartureFirings.Dies),
        new("Implement of Combustion", DepartureFirings.Dies),
        new("Innocuous Rat", DepartureFirings.Dies),
        new("Kitchen Finks", DepartureFirings.Dies),
        new("Kozilek, Butcher of Truth", DepartureFirings.Dies, ZoneTriggerTiming.Arrival),
        new("Lembas", DepartureFirings.Dies),
        new("Matter Reshaper", DepartureFirings.Dies),
        new("Mosswood Dreadknight", DepartureFirings.Dies),
        new("Murderous Redcap", DepartureFirings.Dies),
        new("Necropede", DepartureFirings.Dies),
        new("Old-Growth Troll", DepartureFirings.Dies),
        new("Pashalik Mons", DepartureFirings.Dies),
        new("Putrid Goblin", DepartureFirings.Dies),
        new("Quirion Beastcaller", DepartureFirings.Dies),
        new("Rancor", DepartureFirings.Dies),
        new("Restless Apparition", DepartureFirings.Dies),
        new("Safehold Elite", DepartureFirings.Dies),
        new("Sanguine Evangelist", DepartureFirings.Dies),
        new("Servant of the Scale", DepartureFirings.Dies),
        new("Servo Schematic", DepartureFirings.Dies),
        new("Solemn Simulacrum", DepartureFirings.Dies),
        new("Star Pupil", DepartureFirings.Dies),
        new("Stitcher's Supplier", DepartureFirings.Dies),
        new("Terrarion", DepartureFirings.Dies),
        new("Unstoppable Slasher", DepartureFirings.Dies),
        new("Vengeful Bloodwitch", DepartureFirings.Dies),
        new("Veteran Explorer", DepartureFirings.Dies),
        new("Voice of Resurgence", DepartureFirings.Dies),
        new("Wary Thespian", DepartureFirings.Dies),
        new("Wary Watchdog", DepartureFirings.Dies),
        new("Wurmcoil Engine", DepartureFirings.Dies),
        new("Yavimaya Elder", DepartureFirings.Dies),
        new("Zulaport Cutthroat", DepartureFirings.Dies),
    ];
}
