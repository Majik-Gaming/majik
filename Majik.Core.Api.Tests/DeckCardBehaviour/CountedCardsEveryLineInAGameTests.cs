using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// Every printed line of the cards #6936 made playable, seen to act in a real game on the real card: a card is playable only when
/// all of its lines work (owner, 2026-12-22). A line this class has no game for fails it. The count lines are played here clause by
/// clause; an evergreen line plays its family's by-name games for each keyword it prints.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CountedCardsEveryLineInAGameTests
{
    private const string Lands = "A Forest, A Darksteel Citadel | B Forest, A Darksteel Relic";
    private const string Creatures = "A Hill Giant, A Memnite | B Hill Giant, A Darksteel Relic";
    private const string Artifacts = "A Darksteel Relic, A Memnite | B Darksteel Relic, A Hill Giant";
    private const string Swamps = "A Swamp, A Snow-Covered Swamp | B Swamp, A Forest";
    private const string Domain = "A Forest, A Swamp, A Island, A Mountain, A Plains | A Forest, B Island";
    private const string MySpells = "A:graveyard Shock, A:graveyard Divination | B:graveyard Shock, A:graveyard Hill Giant";
    private const string MyDead = "A:graveyard Hill Giant, A:graveyard Memnite | B:graveyard Hill Giant, A:graveyard Shock";

    /// <summary>Size with nothing else counted (itself included when its line counts it), what each counted thing adds, and
    /// "counted | not counted": whose, where (the battlefield when unsaid; "on" is attached to the card, "off" to another), what.</summary>
    private static readonly Dictionary<string, (int P, int T, int DP, int DT, string Board)> Counts = new(StringComparer.Ordinal)
    {
        ["Adelbert Steiner"] = (2, 1, 1, 1, "A Swiftfoot Boots, A Swiftfoot Boots | B Swiftfoot Boots, A Darksteel Relic"),
        ["Akiri, Line-Slinger"] = (0, 3, 1, 0, Artifacts),
        ["Aura Gnarlid"] = (2, 2, 1, 1, "A:on Flight, B:off Flight | A Swiftfoot Boots"),
        ["Battle Squadron"] = (1, 1, 1, 1, Creatures),
        ["Borderland Behemoth"] = (4, 4, 4, 4, "A Hill Giant, A Hill Giant | B Hill Giant, A Memnite"),
        ["Burrowguard Mentor"] = (1, 1, 1, 1, Creatures),
        ["Cantivore"] = (0, 0, 1, 1, "A:graveyard Flight, B:graveyard Pacifism | A:graveyard Shock, A:off Flight"),
        ["Cephalopod Sentry"] = (1, 5, 1, 0, Artifacts),
        ["Champion of the Flame"] = (1, 1, 2, 2, "A:on Flight, A:on Swiftfoot Boots | A:off Flight, A Swiftfoot Boots"),
        ["Cognivore"] = (0, 0, 1, 1, "A:graveyard Shock, B:graveyard Murder | A:graveyard Divination"),
        ["Coiling Woodworm"] = (0, 1, 1, 0, "A Forest, B Forest, A Snow-Covered Forest | A Swamp"),
        ["Collective Drone"] = (1, 2, 1, 0, "A Memnite, A Ornithopter | A Darksteel Relic, A Hill Giant, B Memnite"),
        ["Crowd of Cinders"] = (1, 1, 1, 1, "A Walking Corpse, A Typhoid Rats | B Walking Corpse, A Swamp"),
        ["Dakkon Blackblade"] = (0, 0, 1, 1, Lands),
        ["Dakmor Sorceress"] = (0, 4, 1, 0, Swamps),
        ["Dread Slag"] = (9, 9, -4, -4, "A:hand Shock, A:hand Shock | B:hand Shock, A:graveyard Shock"),
        ["Drift of the Dead"] = (0, 0, 1, 1, "A Snow-Covered Swamp, A Snow-Covered Forest | B Snow-Covered Swamp, A Swamp"),
        ["Drove of Elves"] = (1, 1, 1, 1, "A Grizzly Bears, A Llanowar Elves | B Grizzly Bears, A Forest"),
        ["Enigma Drake"] = (0, 4, 1, 0, MySpells),
        ["Faerie Swarm"] = (1, 1, 1, 1, "A Storm Crow, A Merfolk of the Pearl Trident | B Storm Crow, A Island"),
        ["Filigree Attendant"] = (1, 3, 1, 0, Artifacts),
        ["Flora Colossus"] = (0, 0, 1, 1, Lands),
        ["Freedom Fighter Recruit"] = (1, 2, 1, 0, Creatures),
        ["Geist-Honored Monk"] = (3, 3, 1, 1, Creatures), // its own two Spirits
        ["Goblin Gaveleer"] = (1, 1, 2, 0, "A:on Swiftfoot Boots, A:on Swiftfoot Boots | A:on Flight, A Swiftfoot Boots"),
        ["Guidelight Synergist"] = (1, 4, 1, 0, Artifacts),
        ["Haughty Djinn"] = (0, 4, 1, 0, MySpells),
        ["Heedless One"] = (1, 1, 1, 1, "A Llanowar Elves, B Llanowar Elves | A Grizzly Bears"),
        ["Horde of Boggarts"] = (1, 1, 1, 1, "A Hill Giant, A Goblin Piker | B Hill Giant, A Mountain"),
        ["Kavu Scout"] = (0, 2, 1, 0, Domain),
        ["Keldon Warlord"] = (1, 1, 1, 1, "A Hill Giant, A Memnite | A Wall of Stone, B Hill Giant, A Darksteel Relic"),
        ["Kithkin Rabble"] = (1, 1, 1, 1, "A Elite Vanguard, A Elite Vanguard | B Elite Vanguard, A Plains"),
        ["Krovikan Mist"] = (1, 1, 1, 1, "A Phantasmal Bear, B Phantasmal Bear | A Storm Crow"),
        ["Living Lies of Loki"] = (1, 3, 1, 0, "A Phantasmal Bear, A Phantasmal Bear | B Phantasmal Bear, A Storm Crow"),
        ["Magnivore"] = (0, 0, 1, 1, "A:graveyard Divination, B:graveyard Divination | A:graveyard Shock"),
        ["Mirkwood Pathmaker"] = (0, 0, 1, 1, Lands),
        ["Mogg Squad"] = (3, 3, -1, -1, "A Memnite, B Memnite | A Darksteel Relic"),
        ["Molimo, Maro-Sorcerer"] = (0, 0, 1, 1, Lands),
        ["Mortivore"] = (0, 0, 1, 1, "A:graveyard Hill Giant, B:graveyard Memnite | A:graveyard Shock"),
        ["Nightmare"] = (0, 0, 1, 1, Swamps),
        ["Nightstalker Engine"] = (0, 3, 1, 0, MyDead),
        ["Nim Shrieker"] = (0, 1, 1, 0, Artifacts),
        ["Nishoba Brawler"] = (0, 3, 1, 0, Domain),
        ["Pestilence Rats"] = (0, 3, 1, 0, "A Typhoid Rats, B Typhoid Rats | A Memnite"),
        ["Rabid Wombat"] = (0, 1, 2, 2, "A:on Flight, A:on Flight | A:off Flight, A:on Swiftfoot Boots"),
        ["Reckless One"] = (1, 1, 1, 1, "A Goblin Piker, B Goblin Piker | A Hill Giant"),
        ["Revenant"] = (0, 0, 1, 1, MyDead),
        ["Seraph of the Masses"] = (1, 1, 1, 1, Creatures),
        ["Serpent of the Endless Sea"] = (0, 0, 1, 1, "A Island, A Island | B Island, A Swamp"),
        ["Sima Yi, Wei Field Marshal"] = (0, 4, 1, 0, Swamps),
        ["Snow Villiers"] = (1, 3, 1, 0, Creatures),
        ["Soulsurge Elemental"] = (1, 1, 1, 0, Creatures),
        ["Spellheart Chimera"] = (0, 3, 1, 0, MySpells),
        ["Sylvan Yeti"] = (0, 4, 1, 0, "A:hand Shock, A:hand Shock | B:hand Shock, A:graveyard Shock"),
        ["Terravore"] = (0, 0, 1, 1, "A:graveyard Forest, B:graveyard Swamp | A:graveyard Shock, A Forest"),
        ["Uril, the Miststalker"] = (5, 5, 2, 2, "A:on Flight, A:on Flight | A:off Flight, A:on Swiftfoot Boots"),
        ["Wayfaring Giant"] = (1, 3, 1, 1, Domain),
    };

    private static readonly HashSet<string> CombatKeywords = new(StringComparer.Ordinal)
        { "flying", "trample", "vigilance", "first strike", "lifelink", "menace", "haste", "defender" };

    public static TheoryData<string> Cards() => [.. Counts.Keys];

    [Fact]
    public void TheCardsPrintOneHundredAndFourLines() =>
        Assert.Equal((57, 104), (Counts.Count, Counts.Keys.Sum(name => LinesOf(name).Count)));

    [Theory]
    [MemberData(nameof(Cards))]
    // The combat games declare what the rules refuse, and assert each refusal.
    [ExpectsContainedFault]
    public async Task EveryPrintedLineActs(string name)
    {
        Assert.Null(CardImplementation.RefusalOf(name));
        foreach (var line in LinesOf(name)) await Play(name, line);
    }

    private static List<string> LinesOf(string name) =>
        [.. PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!).Where(l => l.Number > 0).Select(l => l.Text)];

    private static async Task Play(string name, string line)
    {
        var words = line.ToLowerInvariant().Split(", ");
        if (words.All(CombatKeywords.Contains))
        {
            foreach (var keyword in words) await CombatKeywordLinesInAGameTests.Plays(name, keyword);
            return;
        }
        await (line switch
        {
            "Hexproof" => StaticKeywordProof.Plays(name, Variant.Plain),
            "Fear" => Fear(name),
            "Partner" => PartnerGame.Plays(name, Variant.Plain),
            "Convoke" => Convoke(name),
            "{B}: Regenerate this creature." => Regenerates(name),
            "When this creature dies, draw a card." => DiesAndDraws(name),
            "When this creature enters, create two 1/1 white Spirit creature tokens with flying." => EntersWithSpirits(name),
            "Instant and sorcery spells you cast cost {1} less to cast." => SpellsCostLess(name),
            "Creatures with power less than this creature's power can't block it." => LesserPowerCannotBlock(name),
            "This creature can't attack unless defending player controls an Island." => AttacksOnlyAnIsland(name),
            _ when line.Contains("equal to the number of ", StringComparison.Ordinal)
                || line.Contains(" for each ", StringComparison.Ordinal) => Counted(name),
            _ => throw new InvalidOperationException($"{name} has no game for: {line}"),
        });
    }

    // CR 208.2a, 604.3, 611.3a: cast for its printed cost, it follows what its line counts and nothing else, and deals that damage.
    private static async Task Counted(string name)
    {
        using var game = NewGame();
        var (p, t, dp, dt, board) = Counts[name];
        var sides = board.Split(" | ");
        var counted = sides[0].Split(", ");
        var first = counted[0].Contains(":on ", StringComparison.Ordinal) ? null : Put(game, counted[0], null);
        var card = await Cast(game, name);
        var things = 1;
        first ??= Put(game, counted[0], card);
        Is(counted[0]);

        foreach (var other in sides[1].Split(", "))
        {
            Put(game, other, card);
            Is("not counted: " + other);
        }

        var last = first;
        foreach (var thing in counted.Skip(1))
        {
            last = Put(game, thing, card);
            things++;
            Is(thing);
        }

        if (things > 1)
        {
            game.Services.Zones.MoveCard(last, last.Zone, ZoneType.Exile);
            things--;
            Is("one leaves");
        }

        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        if (LinesOf(name).Contains("Defender")) return;
        var fought = await KeywordLines.Fight(game, game.Alice, [card]);
        Assert.True(card.GetEffectivePower() > 0, name);
        Assert.Equal(card.GetEffectivePower(), fought.DealtBy(card, game.Bob));

        void Is(string why) => Assert.Equal($"{why}: {p + things * dp}/{t + things * dt}",
            $"{why}: {card.GetEffectivePower()}/{card.GetEffectiveToughness()}");
    }

    // CR 702.36b: only an artifact or a black creature blocks it.
    private static async Task Fear(string name)
    {
        await ColorEvasionProof.PlayNamed(name, Variant.Plain);
        await ColorEvasionProof.PlayNamed(name, Variant.Plain, artifact: true);
        using var game = NewGame();
        var card = Ready(game, name);
        Assert.True(ColorEvasionProof.CheckOffer(game, game.Bob, card, (Permanent)game.Place(game.Bob, "Walking Corpse")));
        Assert.False(ColorEvasionProof.CheckOffer(game, game.Bob, card, (Permanent)game.Place(game.Bob, "Hill Giant")));
    }

    // CR 702.51a: a creature pays for one generic mana or one of its color.
    private static Task Convoke(string name) => ConvokeProofTests.CastByName(name, Variant.Plain);

    // CR 701.19a: the shield replaces one destruction, and the next one is not replaced.
    private static async Task Regenerates(string name)
    {
        using var game = NewGame();
        game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        var card = Ready(game, name);
        Assert.False(await game.ActivateAsync(game.Alice, card.Abilities.OfType<IActivatedAbility>().Single()), "nothing pays {B}");
        game.AddMana(game.Alice, "{B}");
        Assert.True(await game.ActivateAsync(game.Alice, card.Abilities.OfType<IActivatedAbility>().Single()));
        await game.ResolveAsync();
        await Murder(game, card);
        Assert.Equal((ZoneType.Battlefield, true), (card.Zone, card.IsTapped));
        await Murder(game, card);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    private static async Task DiesAndDraws(string name)
    {
        using var game = NewGame();
        var card = Ready(game, name);
        var library = game.Alice.Zones.Library.Count;
        await Murder(game, card);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal((1, library - 1), (game.Alice.Zones.Hand.Count, game.Alice.Zones.Library.Count));
    }

    private static async Task EntersWithSpirits(string name)
    {
        using var game = NewGame();
        await Cast(game, name);
        var spirits = game.Alice.Zones.Battlefield.CardsView.OfType<Creature>().Where(c => c.IsToken).ToList();
        Assert.Equal(2, spirits.Count);
        Assert.All(spirits, spirit =>
        {
            Assert.Equal((1, 1), (spirit.GetEffectivePower(), spirit.GetEffectiveToughness()));
            Assert.True(spirit.HasSubtype(CardSubtype.Spirit));
            Assert.Equal([ManaColor.White], CardColors.GetColors(spirit));
            Assert.False(ColorEvasionProof.CheckOffer(game, game.Bob, spirit, (Permanent)game.Place(game.Bob, "Hill Giant")));
            Assert.True(ColorEvasionProof.CheckOffer(game, game.Bob, spirit, (Permanent)game.Place(game.Bob, "Storm Crow")));
        });
    }

    // CR 601.2f: an instant and a sorcery of its controller cost {1} less; a creature spell and an opponent's do not.
    private static async Task SpellsCostLess(string name)
    {
        Assert.False(await Pays("Grizzly Bears", "{G}", you: true));
        Assert.False(await Pays("Divination", "{1}{U}", you: false));
        Assert.False(await Pays("Divination", "{U}", you: true));
        Assert.True(await Pays("Divination", "{1}{U}", you: true));
        Assert.True(await Pays("Murder", "{B}{B}", you: true));

        async Task<bool> Pays(string spell, string mana, bool you)
        {
            using var game = NewGame();
            Ready(game, name);
            var giant = game.Place(game.Bob, "Hill Giant");
            var player = you ? game.Alice : game.Bob;
            game.SetTurn(player);
            var card = game.Place(player, spell, ZoneType.Hand);
            game.AddMana(player, mana);
            var hand = player.Zones.Hand.Count;
            if (!await game.CastAsync(player, card, spell == "Murder" ? [giant] : [])) return false;
            await game.ResolveAsync();
            Assert.Equal(spell == "Murder" ? ZoneType.Graveyard : ZoneType.Battlefield, giant.Zone);
            Assert.Equal(spell == "Murder" ? hand - 1 : hand + 1, player.Zones.Hand.Count);
            return true;
        }
    }

    // CR 509.1b: the rule reads the power it has as blockers are declared.
    private static async Task LesserPowerCannotBlock(string name)
    {
        using var game = NewGame();
        var card = Ready(game, name);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Assert.False(ColorEvasionProof.CheckOffer(game, game.Bob, card, (Permanent)game.Place(game.Bob, "Memnite")));
        Assert.True(ColorEvasionProof.CheckOffer(game, game.Bob, card, bears));
        Put(game, "A:on Swiftfoot Boots", card);
        Assert.True(ColorEvasionProof.CheckOffer(game, game.Bob, card, bears));
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        ((Permanent)game.Place(game.Alice, "Flight")).AttachTo(giant); // power 3, and no flying for the card itself
        Assert.False(ColorEvasionProof.CheckOffer(game, game.Bob, card, bears));
        await ColorEvasionProof.Fight(game, game.Alice, game.Bob, card, giant, mayBlock: true);
    }

    private static async Task AttacksOnlyAnIsland(string name)
    {
        using var game = NewGame();
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Island");
        var card = Ready(game, name);
        Assert.False(ConditionalCombatRestrictionInAGameTests.CanAttack(game, card), "only its own controller has an Island");
        game.Place(game.Bob, "Island");
        Assert.True(ConditionalCombatRestrictionInAGameTests.CanAttack(game, card));
        var fought = await KeywordLines.Fight(game, game.Alice, [card]);
        Assert.Equal(2, fought.DealtBy(card, game.Bob));
    }

    private static async Task Murder(TestGame game, Permanent target)
    {
        game.AddMana(game.Bob, "{1}{B}{B}");
        Assert.True(await game.CastAsync(game.Bob, game.Place(game.Bob, "Murder", ZoneType.Hand), target));
        await game.ResolveAsync();
    }

    // As a player gets it (#4884): a card that is not proved is refused.
    private static TestGame NewGame() =>
        new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library), playersGame: true);

    private static Creature Ready(TestGame game, string name)
    {
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, card);
        card.ClearSummoningSickness();
        return card;
    }

    private static async Task<Creature> Cast(TestGame game, string name)
    {
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!);
        Assert.True(await game.CastAsync(game.Alice, card), $"{name} is cast for its printed cost");
        await game.ResolveAsync();
        // CR 702.51a: what a creature tapped for convoke pays for is left in the pool.
        var convoked = game.Alice.Zones.Battlefield.CardsView.OfType<Creature>().Count(c => c.IsTapped);
        Assert.Equal((ZoneType.Battlefield, convoked), (card.Zone, game.Alice.ManaPool.Total));
        return card;
    }

    private static Card Put(TestGame game, string thing, Permanent? card)
    {
        var space = thing.IndexOf(' ', StringComparison.Ordinal);
        var where = thing[..space].Split(':');
        var player = where[0] == "A" ? game.Alice : game.Bob;
        var place = where.ElementAtOrDefault(1);
        var put = game.Place(player, thing[(space + 1)..], place switch
        {
            "graveyard" => ZoneType.Graveyard,
            "hand" => ZoneType.Hand,
            _ => ZoneType.Battlefield,
        });
        if (place == "on") ((Permanent)put).AttachTo(card!);
        if (place == "off") ((Permanent)put).AttachTo((Permanent)game.Place(game.Bob, "Wall of Stone"));
        return put;
    }
}
