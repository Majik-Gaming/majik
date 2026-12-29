using System.Collections.Frozen;
using System.Collections.Immutable;
using static Majik.Core.Cards.Types.CardSubtype;

namespace Majik.Core.Cards.Types;

/// <summary>CR 205.3g–q (2026-11-06). Type lines alone cannot classify an artifact creature's
/// subtypes or supply types found only on tokens. Kindred shares creature types, instants and
/// sorceries share spell types. Planes and dungeons are outside the supported card types.</summary>
internal static class SubtypeClasses
{
    // CR 205.3h
    internal static readonly FrozenSet<CardSubtype> Enchantments = Set(
        Aura, Background, Cartouche, Case, Class, Curse, Plan, Role, Room, Rune, Saga, Shard, Shrine);

    // CR 205.3j
    internal static readonly FrozenSet<CardSubtype> Planeswalkers = Set(
        Ajani, Aminatou, Angrath, Arlinn, Arzakon, Ashiok, Bahamut, Basri, Bolas, Calix, Chandra, Comet, Dack,
        Dakkon, Daretti, Davriel, Dellian, Dihada, Domri, Dovin, Dyfed, Ellywick, Elminster, Elspeth, Estrid,
        Feroz, Freyalise, Garruk, Gideon, Greensleeves, Grist, Guff, Huatli, Jace, Jared, Jaya, Jeska, Kaito,
        Karn, Kasmina, Kaya, Kiora, Koth, Liliana, Lolth, Lukka, Minsc, Mordenkainen, Nahiri, Narset, Niko,
        Nissa, Nixilis, Oko, Quintorius, Ral, Rowan, Saheeli, Samut, Sarkhan, Serra, Sifa, Sivitri, Sorin, Szat,
        Tamiyo, Tasha, Teferi, Teyo, Tezzeret, Thomil, Tibalt, Tyvar, Ugin, Urza, Venser, Vivien, Vraska,
        Vronos, Will, Windgrace, Worzel, Wrenn, Xenagos, Yanggu, Yanling, Zariel);

    // CR 205.3k
    internal static readonly FrozenSet<CardSubtype> Spells = Set(
        Adventure, Arcane, Lesson, Omen, Trap);

    // CR 205.3m
    internal static readonly FrozenSet<CardSubtype> Creatures = Set(
        Advisor, Aenar, Aetherborn, Alien, Ally, Andorian, Android, Angel, Antelope, Ape, Archer, Archon,
        Armadillo, Army, Artificer, Assassin, AssemblyWorker, Astartes, Atog, Aurochs, Avatar, Azra, Badger,
        Bajoran, Balloon, Barbarian, Bard, Basilisk, Bat, Bear, Beast, Beaver, Beeble, Beholder, Berserker,
        Betazoid, Bird, Bison, Blinkmoth, Boar, Bolian, Borg, Brikar, Bringer, Brushwagg, Caitian, Camarid,
        Camel, Capybara, Cardassian, Caribou, Carrier, Cat, Centaur, Child, Chimera, Citizen, Cleric, Clown,
        Cockatrice, Construct, Coward, Coyote, Crab, Crocodile, Ctan, Custodes, Cyberman, Cyclops, Dalek,
        Dauthi, Demigod, Demon, Denobulan, Deserter, Detective, Devil, Dinosaur, Djinn, Doctor, Dog, Dragon,
        Drake, Dreadnought, Drix, Drone, Druid, Dryad, Dwarf, Echidna, Edosian, Efreet, Egg, ElAurian, Elder,
        Eldrazi, Elemental, Elephant, Elf, Elk, Employee, Eternal, Excalbian, Eye, Faerie, Ferengi, Ferret,
        Fish, Flagbearer, Fox, Fractal, Frog, Fungus, Gamer, Gamma, Gargoyle, Germ, Giant, Giraffe, Gith,
        Glimmer, Gnoll, Gnome, Goat, Goblin, God, Golem, Gorgon, Gorn, Graveborn, Gremlin, Griffin, Guest, Hag,
        Halfling, Hamster, Harpy, Hedgehog, Hellion, Hero, Hippo, Hippogriff, Hirogen, Homarid, Homunculus,
        Horror, Horse, Human, Hydra, Hyena, Illusion, Illyrian, Imp, Incarnation, Inhuman, Inkling, Inquisitor,
        Insect, Jackal, Jellyfish, JemHadar, Juggernaut, Kangaroo, Kavu, Kelpien, Kirin, Kithkin, Klingon,
        Knight, Kobold, Kor, Kraken, Kree, Kwejian, Lamia, Lammasu, Lanthanite, Leech, Lemur, Leviathan,
        Lhurgoyf, Licid, Lizard, Llama, Lobster, Manticore, Masticore, Medusan, Melkotian, Mercenary, Merfolk,
        Metathran, Minion, Minotaur, Mite, Mole, Monger, Mongoose, Monk, Monkey, Moogle, Moonfolk, Mount, Mouse,
        Mutant, Myr, Mystic, Nakuhl, Nautilus, Necron, Nephilim, Nightmare, Nightstalker, Ninja, Noble, Noggle,
        Nomad, Nymph, Ocampa, Octopus, Officer, Ogre, Ooze, Orb, Orc, Orgg, Orion, Otter, Ouphe, Ox, Oyster,
        Pangolin, Peasant, Pegasus, Pentavite, Performer, Pest, Phelddagrif, Phoenix, Phyrexian, Pilot, Pincher,
        Pirate, Plant, Platypus, Porcupine, Possum, Praetor, Primarch, Prism, Processor, Q, Qu, Rabbit, Raccoon,
        Ranger, Rat, Rebel, Reflection, Rhino, Rigger, Robot, Rogue, Romulan, Sable, Salamander, Samurai, Sand,
        Saproling, Satyr, Scarecrow, Scientist, Scion, Scorpion, Scout, Sculpture, Seal, Serf, Serpent, Servo,
        Shade, Shaman, Shapeshifter, Shark, Sheep, Shiar, Siren, Skeleton, Skrull, Skunk, Slith, Sliver, Sloth,
        Slug, Snail, Snake, Soldier, Soltari, Sorcerer, Spawn, Specter, Spellshaper, Sphinx, Spider, Spike,
        Spirit, Splinter, Sponge, Spy, Squid, Squirrel, Starfish, Surrakar, Survivor, Symbiote, Synth, Talaxian,
        Talosian, Tamarian, Tellarite, Tentacle, Tetravite, Thalakos, Tholian, Thopter, Thrull, Tiefling,
        TimeLord, Tosk, Toy, Treefolk, Tribble, Trill, Trilobite, Triskelavite, Troll, Turtle, Tyranid, Unicorn,
        Utrom, Vampire, Varmint, VauNAkat, Vedalken, Villain, Volver, Vorta, Vulcan, Wall, Walrus, Warlock,
        Warrior, Weasel, Weird, Werewolf, Whale, Wizard, Wolf, Wolverine, Wombat, Worm, Wraith, Wurm, Xindi,
        Yeti, Zombie, Zubera);

    /// <summary>The creature types in the order of their printed names.</summary>
    internal static readonly ImmutableArray<CardSubtype> CreaturesByName =
        [.. Creatures.OrderBy(SubtypeNames.Printed, StringComparer.Ordinal)];

    // CR 700.12. Outlaw is a grouping of subtypes.
    internal static readonly ImmutableArray<CardSubtype> Outlaws = [Assassin, Mercenary, Pirate, Rogue, Warlock];

    // CR 205.3q
    internal static readonly FrozenSet<CardSubtype> Battles = Set(Siege);

    private static FrozenSet<CardSubtype> Set(params CardSubtype[] types) => types.ToFrozenSet();

    internal static CardType? PermanentType(CardSubtype subtype)
    {
        if (Creatures.Contains(subtype)) return CardType.Creature;
        if (LandSubtypes.All.Contains(subtype)) return CardType.Land;
        if (ArtifactSubtypes.All.Contains(subtype)) return CardType.Artifact;
        if (Enchantments.Contains(subtype)) return CardType.Enchantment;
        if (Planeswalkers.Contains(subtype)) return CardType.Planeswalker;
        if (Battles.Contains(subtype)) return CardType.Battle;
        return null;
    }

    internal static bool IsPermanentSubtype(CardSubtype type) => PermanentType(type) is not null;

    // Kept at their original enum ordinals for old saves. Wastes is a card name (CR 305.6),
    // Jock and Naga are not current creature types (CR 205.3m).
    internal static bool IsLegacy(CardSubtype type) => type is Wastes or Jock or Naga;
}
