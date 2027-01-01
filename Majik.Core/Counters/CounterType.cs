namespace Majik.Core.Counters;

/// <summary>
/// CR 122 — named counter types. P/T-modifying counters (+1/+1, -1/-1)
/// have built-in semantics in the layer system; other types are opaque
/// markers consumed by card-specific abilities (Charge, Loyalty, Quest, …).
/// Free-form string allows cards to introduce new types without changing
/// an enum.
/// </summary>
public sealed record CounterType(string Name)
{
    public static readonly CounterType PlusOnePlusOne = new("+1/+1");
    public static readonly CounterType MinusOneMinusOne = new("-1/-1");

    /// <summary>
    /// CR 122.1g — toughness-only -0/-1 counter (Wall of Roots cost-counter
    /// shape, Phyrexian Furnace's stress cycle, etc.). Power is unaffected;
    /// toughness is reduced by 1 per counter via layer 7c. Does NOT
    /// participate in the +1/+1 / -1/-1 cancellation SBA (CR 704.5q —
    /// that pair-off rule is named to those two types only).
    /// </summary>
    public static readonly CounterType MinusZeroMinusOne = new("-0/-1");
    public static readonly CounterType MinusZeroMinusTwo = new("-0/-2");
    public static readonly CounterType Loyalty = new("Loyalty");
    public static readonly CounterType Lore = new("Lore");
    public static readonly CounterType Age = new("Age");
    public static readonly CounterType Charge = new("Charge");
    public static readonly CounterType Muster = new("Muster");
    public static readonly CounterType Rally = new("Rally");

    /// <summary>CR 122.1. An opaque gold counter, distinct from a Treasure token or another named counter.</summary>
    public static readonly CounterType Gold = new("Gold");
    public static readonly CounterType Defense = new("Defense");
    public static readonly CounterType Poison = new("Poison");

    /// <summary>
    /// CR 107.14 / CR 122 — Experience counters. A player-scoped counter
    /// (counters on PLAYERS, not permanents) accumulated by cards that read
    /// "you get an experience counter" (Commander 2015 / 2018: Mizzix of the
    /// Izmagnus, Daxos the Returned, Saskia the Unyielding, …). The payoff
    /// scales off the player's experience-counter count. Stored on
    /// <see cref="Majik.Core.Players.Player"/> alongside Poison and Energy,
    /// never on a permanent.
    /// </summary>
    public static readonly CounterType Experience = new("Experience");

    /// <summary>
    /// CR 122.1 — Time counters. Used by Suspend (CR 702.62), Vanishing
    /// (CR 702.63), Fading (CR 702.32), and similar timed-exile / fade
    /// mechanics. Each tick removes one counter; reaching zero triggers
    /// the mechanic's payoff (Suspend casts the card without paying its
    /// mana cost).
    /// </summary>
    public static readonly CounterType Time = new("Time");

    /// <summary>
    /// CR 711 / CR 122.1 — Level counters. Placed by the Level up keyword
    /// (CR 702.87 — "{cost}: Put a level counter on this. Level up only as a
    /// sorcery.") on leveler cards (Rise of the Eldrazi: Joraga Treespeaker,
    /// Transcendent Master, …). The accumulated level-counter count selects
    /// the creature's active level band (CR 107.8 — the {LEVEL N1-N2} /
    /// {LEVEL N3+} static abilities each set the creature's base P/T and
    /// abilities while its count is inside that band's range). Modeled by
    /// <see cref="Majik.Core.Effects.PtEffects.LevelBands"/> (the P/T half) plus
    /// per-band ability grants wired by the leveler's factory.
    /// </summary>
    public static readonly CounterType Level = new("Level");

    /// <summary>
    /// CR 122 — Void counters. Card-specific marker used by Dauthi
    /// Voidwalker (Modern Horizons 2). When an opponent's card would go
    /// to a graveyard, it is exiled with a void counter instead; removing
    /// a void counter is the cost for casting that exiled card without
    /// paying its mana cost.
    /// </summary>
    public static readonly CounterType Void = new("Void");

    /// <summary>
    /// CR 122 — Burden counters. Card-specific marker used by The One Ring
    /// (Tales of Middle-earth). At the beginning of its controller's upkeep
    /// The One Ring's controller loses life equal to the number of burden
    /// counters on it; activating its {T} adds a burden counter and then
    /// draws a card for each burden counter on it.
    /// </summary>
    public static readonly CounterType Burden = new("Burden");

    /// <summary>
    /// CR 122 / CR 106.13 — Energy counter marker for the printed
    /// "Aether Hub enters with an energy counter on it" oracle text
    /// (Kaladesh). Energy as a spendable resource is player-scoped on
    /// <see cref="Majik.Core.Players.Player.EnergyCounters"/>; this
    /// permanent-scoped marker exists only so the on-card counter is
    /// observable on Aether Hub's <see cref="CounterCollection"/> for
    /// inspection / shape tests. The gameplay-relevant gain (controller
    /// gets {E}) happens via <see cref="Majik.Core.Players.Player.GainEnergy"/>
    /// in the ETB effect — the on-card counter is bookkeeping only.
    /// </summary>
    public static readonly CounterType Energy = new("Energy");

    /// <summary>
    /// CR 122 — Quest counters. Card-specific marker used by the
    /// "Ascension" enchantment cycle (Zendikar; Bloodchief Ascension,
    /// Luminarch Ascension, …). Each Ascension's gated upkeep / end-step
    /// trigger places one quest counter when its intervening-if latch
    /// holds; the Ascension's payoff ability unlocks once it accumulates
    /// the printed threshold (three for Bloodchief, four for Luminarch).
    /// Engine-level semantics are opaque — the gameplay payoff each
    /// Ascension grants is encoded by the corresponding factory.
    /// </summary>
    public static readonly CounterType Quest = new("Quest");

    /// <summary>
    /// CR 122 — Stasis counters. Card-specific marker used by Static Prison
    /// (Modern Horizons 3). Static Prison's ETB places one stasis counter
    /// for each energy the controller has after gaining {E}{E}; while
    /// Static Prison has at least one stasis counter on it, "Permanents
    /// enter tapped" (CR 614.1c). Each upkeep removes one stasis counter
    /// — when it hits zero, the global tap-replacement automatically
    /// deactivates (the gate consults the live count).
    /// </summary>
    public static readonly CounterType Stasis = new("Stasis");

    /// <summary>
    /// CR 122.1h. One or more finality counters on a permanent redirect
    /// its move from the battlefield to a graveyard to exile instead.
    /// The game registers this rule through
    /// <see cref="Majik.Core.Effects.FinalityCounterReplacement"/>.
    /// </summary>
    public static readonly CounterType Finality = new("Finality");

    /// <summary>
    /// CR 122 — Mining counters. Card-specific marker used by Gemstone Mine
    /// (Weatherlight / reprints). Gemstone Mine enters with three mining
    /// counters; its mana ability removes one mining counter as a cost, and
    /// the land sacrifices itself once no mining counters remain. The
    /// counter is an opaque marker — no built-in P/T or ability semantics.
    /// </summary>
    public static readonly CounterType Mining = new("Mining");

    /// <summary>
    /// CR 122 — Fate counters. Card-specific marker used by Oblivion Stone
    /// (Mirrodin). Oblivion Stone's first activated ability puts a fate
    /// counter on each nonland permanent; its second destroys each nonland
    /// permanent without a fate counter on it, then removes all fate
    /// counters from all permanents. The counter is purely a marker —
    /// no built-in P/T or ability semantics.
    /// </summary>
    public static readonly CounterType Fate = new("Fate");

    /// <summary>
    /// CR 122 — Luck counters. Card-specific marker used by Gemstone Caverns
    /// (Coldsnap). If Gemstone Caverns is in a player's opening hand and that
    /// player is not the starting player, they may begin the game with it on
    /// the battlefield with a luck counter on it (CR 103.5-style opening-hand
    /// action). While Gemstone Caverns has a luck counter on it, its
    /// "{T}: Add {C}" mana ability instead produces one mana of any color.
    /// The counter is an opaque marker — no built-in P/T or ability semantics;
    /// the conditional mana production is encoded by
    /// <see cref="Majik.Core.CardData.Factories.GemstoneCavernsFactory"/>.
    /// </summary>
    public static readonly CounterType Luck = new("Luck");

    /// <summary>
    /// CR 122.1g — Stun counters. "If a permanent with a stun counter on it
    /// would become untapped, instead remove a stun counter from it." (Kaito,
    /// Bane of Nightmares' −2 puts two stun counters on a tapped creature.)
    /// The on-permanent counter is modelled here as an opaque marker
    /// observable on the permanent's <see cref="CounterCollection"/>; the
    /// untap-replacement is wired in <c>TurnDriver.UntapStep</c> — a permanent
    /// with a stun counter does not untap during its controller's untap step;
    /// one stun counter is removed instead (one untap step per counter).
    /// </summary>
    public static readonly CounterType Stun = new("Stun");

    /// <summary>CR 122.1c. One or more shield counters protect a permanent from damage and destruction by effects.</summary>
    public static readonly CounterType Shield = new("Shield");

    /// <summary>
    /// CR 122 / CR 603.8 — Page counters. Card-specific marker used by
    /// Mazemind Tome (Core Set 2021). Each of Mazemind Tome's two activated
    /// abilities puts one page counter on it (Scry 1 / Draw a card); once it
    /// accumulates four or more page counters a <em>state trigger</em>
    /// (CR 603.8 — "When there are four or more page counters on this
    /// artifact, exile it. If you do, you gain 4 life.") fires and exiles
    /// the artifact for 4 life. The counter is an opaque marker — no
    /// built-in P/T or ability semantics; the threshold payoff is wired as a
    /// <see cref="Majik.Core.Definitions.TriggerDef.SelfCounterState"/>.
    /// </summary>
    public static readonly CounterType Page = new("Page");

    /// <summary>
    /// CR 122 — Nest counters. Card-specific marker used by Twitching Doll
    /// (Duskmourn). Its "{T}: Add one mana of any color. Put a nest counter on
    /// this creature." accrues nest counters; the "{T}, Sacrifice this creature:
    /// Create a 2/2 green Spider creature token with reach for each counter on
    /// this creature." sac ability mints one Spider token per counter on it
    /// (nest counters being the only counter type it ever bears). The counter
    /// is an opaque marker — no built-in P/T or ability semantics; the payoff
    /// is encoded by
    /// <see cref="Majik.Core.CardData.Factories.TwitchingDollFactory"/>.
    /// </summary>
    public static readonly CounterType Nest = new("Nest");

    /// <summary>
    /// CR 122 — Fellowship counters. Card-specific marker used by Banner of
    /// Kinship (Modern Horizons 3). The Banner enters with a fellowship counter
    /// for each creature its controller controls of the chosen creature type,
    /// and creatures the controller controls of that type get +1/+1 for each
    /// fellowship counter on the Banner. The counter is an opaque marker — no
    /// built-in P/T or ability semantics; the chosen-type anthem that scales off
    /// the count is wired by
    /// <see cref="Majik.Core.CardData.Factories.BannerOfKinshipFactory"/> via a
    /// dynamic-count <see cref="Majik.Core.Effects.PtEffects.Lord"/>.
    /// </summary>
    public static readonly CounterType Fellowship = new("Fellowship");
    /// <summary>CR 122. Ki counters are markers used by Spirit and Arcane abilities.</summary>
    public static readonly CounterType Ki = new("Ki");
    /// <summary>CR 122.1b. A keyword counter: the permanent has the keyword while it has one.</summary>
    public static readonly CounterType Flying = new("Flying");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType FirstStrike = new("First strike");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType DoubleStrike = new("Double strike");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType Deathtouch = new("Deathtouch");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType Haste = new("Haste");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType Hexproof = new("Hexproof");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType Indestructible = new("Indestructible");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType Lifelink = new("Lifelink");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType Menace = new("Menace");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType Reach = new("Reach");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType Shadow = new("Shadow");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType Trample = new("Trample");
    /// <inheritdoc cref="Flying"/>
    public static readonly CounterType Vigilance = new("Vigilance");

    /// <summary>CR 122.1. A marker with no rules meaning of its own: the cards that name it say what it is for.</summary>
    public static readonly CounterType Acorn = new("Acorn");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Blaze = new("Blaze");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Blessing = new("Blessing");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Blood = new("Blood");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Book = new("Book");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Brick = new("Brick");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Carrion = new("Carrion");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Component = new("Component");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Corpse = new("Corpse");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Credit = new("Credit");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Currency = new("Currency");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Depletion = new("Depletion");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Devotion = new("Devotion");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Doom = new("Doom");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Dream = new("Dream");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Eyeball = new("Eyeball");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Feather = new("Feather");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Feeding = new("Feeding");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Foreshadow = new("Foreshadow");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Fuse = new("Fuse");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Growth = new("Growth");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Hour = new("Hour");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Hourglass = new("Hourglass");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Infection = new("Infection");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Ingenuity = new("Ingenuity");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Oil = new("Oil");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Pain = new("Pain");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Palliation = new("Palliation");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Pin = new("Pin");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Plague = new("Plague");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Point = new("Point");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Possession = new("Possession");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Pressure = new("Pressure");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Soul = new("Soul");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Spore = new("Spore");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Stash = new("Stash");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Storage = new("Storage");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Story = new("Story");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Strife = new("Strife");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Study = new("Study");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Supply = new("Supply");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Tide = new("Tide");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Unity = new("Unity");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Verse = new("Verse");
    /// <inheritdoc cref="Acorn"/>
    public static readonly CounterType Wind = new("Wind");
    public static readonly CounterType Wish = new("Wish");
}
