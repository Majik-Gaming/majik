using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// What the tests of the hand-written instant and sorcery factories checked, on the definitions that replaced them,
/// in real games: each card's characteristics, what its printed lines may target and do, and what they must not
/// reach.
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each card's characteristics, what it may target, and the libraries, "
    + "creatures and graveyards its printed lines name")]
public sealed class ReplacedSpellsInAGameTests
{
    private const string Pool = "{W}{W}{W}{W}{U}{U}{U}{U}{B}{B}{B}{B}{R}{R}{R}{R}{G}{G}{G}{G}{C}{C}{C}{C}";

    // Name | type | subtypes | cost | colours | mana value.
    public static TheoryData<string, string, string, string, string, int> Cards() => new()
    {
        { "Abrupt Decay", "Instant", "", "{B}{G}", "BG", 2 },
        { "Ancient Grudge", "Instant", "", "{1}{R}", "R", 2 },
        { "Bedevil", "Instant", "", "{B}{B}{R}", "BR", 3 },
        { "Brute Force", "Instant", "", "{R}", "R", 1 },
        { "Bull Rush", "Instant", "", "{R}", "R", 1 },
        { "Concentrate", "Sorcery", "", "{2}{U}{U}", "U", 4 },
        { "Counsel of the Soratami", "Sorcery", "", "{2}{U}", "U", 3 },
        { "Disfigure", "Instant", "", "{B}", "B", 1 },
        { "Dismember", "Instant", "", "{1}{B/P}{B/P}", "B", 3 },
        { "Divination", "Sorcery", "", "{2}{U}", "U", 3 },
        { "Dreadbore", "Sorcery", "", "{B}{R}", "BR", 2 },
        { "Faithless Looting", "Sorcery", "", "{R}", "R", 1 },
        { "Fell", "Sorcery", "", "{1}{B}", "B", 2 },
        { "Fracture", "Instant", "", "{W}{B}", "WB", 2 },
        { "Giant Growth", "Instant", "", "{G}", "G", 1 },
        { "Grasp of Darkness", "Instant", "", "{B}{B}", "B", 2 },
        { "Gut Shot", "Instant", "", "{R/P}", "R", 1 },
        { "Harmonize", "Sorcery", "", "{2}{G}{G}", "G", 4 },
        { "Heated Debate", "Instant", "", "{2}{R}", "R", 3 },
        { "Hero's Downfall", "Instant", "", "{1}{B}{B}", "B", 3 },
        { "Infuriate", "Instant", "", "{R}", "R", 1 },
        { "Jace's Ingenuity", "Instant", "", "{3}{U}{U}", "U", 5 },
        { "Last Gasp", "Instant", "", "{1}{B}", "B", 2 },
        { "Lightning Bolt", "Instant", "", "{R}", "R", 1 },
        { "Lórien Revealed", "Sorcery", "", "{3}{U}{U}", "U", 5 },
        { "Meltdown", "Sorcery", "", "{X}{R}", "R", 1 },
        { "Might of Oaks", "Instant", "", "{3}{G}", "G", 4 },
        { "Monstrous Growth", "Sorcery", "", "{1}{G}", "G", 2 },
        { "Mortify", "Instant", "", "{1}{W}{B}", "WB", 3 },
        { "Murder", "Instant", "", "{1}{B}{B}", "B", 3 },
        { "Mutagenic Growth", "Instant", "", "{G/P}", "G", 1 },
        { "Naturalize", "Instant", "", "{1}{G}", "G", 2 },
        { "Quick Study", "Instant", "", "{2}{U}", "U", 3 },
        { "Rampant Growth", "Sorcery", "", "{1}{G}", "G", 2 },
        { "Reach Through Mists", "Instant", "Arcane", "{U}", "U", 1 },
        { "Rending Volley", "Instant", "", "{R}", "R", 1 },
        { "Shatter", "Instant", "", "{1}{R}", "R", 2 },
        { "Show of Valor", "Instant", "", "{1}{W}", "W", 2 },
        { "Smelt", "Instant", "", "{R}", "R", 1 },
        { "Spatial Contortion", "Instant", "", "{1}{C}", "", 2 },
        { "Stab", "Instant", "", "{B}", "B", 1 },
        { "Stone Rain", "Sorcery", "", "{2}{R}", "R", 3 },
        { "Supreme Verdict", "Sorcery", "", "{1}{W}{W}{U}", "WU", 4 },
        { "Tainted Strike", "Instant", "", "{B}", "B", 1 },
        { "Tidings", "Sorcery", "", "{3}{U}{U}", "U", 5 },
        { "Titanic Growth", "Instant", "", "{1}{G}", "G", 2 },
        { "Vindicate", "Sorcery", "", "{1}{W}{B}", "WB", 3 },
        { "Weave Fate", "Instant", "", "{3}{U}", "U", 4 },
    };

    [Theory]
    [MemberData(nameof(Cards))]
    public void TheCard_IsPrintedAsItIs_AndHasNoAbilityItDoesNotPrint(
        string name, string type, string subtypes, string cost, string colors, int manaValue)
    {
        using var game = new TestGame();
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);

        card.Name.Should().Be(name);
        card.Should().BeOfType(type == "Instant" ? typeof(Instant) : typeof(Sorcery));
        card.ManaCost.Should().Be(cost);
        card.ManaCostValue.TotalValue.Should().Be(manaValue);
        var spell = SpellDefinitionResolverFactory.Create(game.Services.Cards, game.Services)!(card, game.Alice, null);
        spell.Should().NotBeNull();
        spell!.HasVariableX.Should().Be(cost.Contains("{X}", StringComparison.Ordinal));
        card.Owner.Should().BeSameAs(game.Alice);
        card.Controller.Should().BeSameAs(game.Alice);
        card.Subtypes.Select(s => s.ToString()).Should().BeEquivalentTo(
            subtypes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        CardColors.GetColors(card).Should().BeEquivalentTo(colors.Select(Color));
        card.Abilities.OfType<ActivatedAbility>().Count().Should().Be(name == "Lórien Revealed" ? 1 : 0);
        card.Abilities.OfType<IManaAbility>().Should().BeEmpty();
        card.Abilities.OfType<TriggeredAbility>().Should().BeEmpty();
    }

    private static ManaColor Color(char symbol) => symbol switch
    {
        'W' => ManaColor.White,
        'U' => ManaColor.Blue,
        'B' => ManaColor.Black,
        'R' => ManaColor.Red,
        _ => ManaColor.Green,
    };

    // A game in which Alice holds the spell, has mana, and Bob controls one of each kind of permanent.
    private static (TestGame Game, Card Spell) Holding(string name)
    {
        var game = new TestGame();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, Pool);
        return (game, spell);
    }

    private const string Kinds = "Grizzly Bears|Child of Night|Rakdos Guildmage|Ornithopter|Bone Saw|Glorious Anthem|Jace Beleren|Forest";

    // Spell | the permanents it may target, of the list above.
    [Theory]
    [InlineData("Abrupt Decay", "Grizzly Bears|Child of Night|Rakdos Guildmage|Ornithopter|Bone Saw|Glorious Anthem|Jace Beleren")]
    [InlineData("Murder", "Grizzly Bears|Child of Night|Rakdos Guildmage|Ornithopter")]
    [InlineData("Fell", "Grizzly Bears|Child of Night|Rakdos Guildmage|Ornithopter")]
    [InlineData("Dreadbore", "Grizzly Bears|Child of Night|Rakdos Guildmage|Ornithopter|Jace Beleren")]
    [InlineData("Hero's Downfall", "Grizzly Bears|Child of Night|Rakdos Guildmage|Ornithopter|Jace Beleren")]
    [InlineData("Bedevil", "Grizzly Bears|Child of Night|Rakdos Guildmage|Ornithopter|Bone Saw|Jace Beleren")]
    [InlineData("Mortify", "Grizzly Bears|Child of Night|Rakdos Guildmage|Ornithopter|Glorious Anthem")]
    [InlineData("Naturalize", "Ornithopter|Bone Saw|Glorious Anthem")]
    [InlineData("Fracture", "Ornithopter|Bone Saw|Glorious Anthem|Jace Beleren")]
    [InlineData("Shatter", "Ornithopter|Bone Saw")]
    [InlineData("Smelt", "Ornithopter|Bone Saw")]
    [InlineData("Ancient Grudge", "Ornithopter|Bone Saw")]
    [InlineData("Stone Rain", "Forest")]
    [InlineData("Vindicate", Kinds)]
    public async Task ARemovalSpell_DestroysEachKindItNames_AndTargetsNoOther(string name, string legal)
    {
        var expected = legal.Split('|');

        foreach (var chosen in expected)
        {
            var (game, spell) = Holding(name);
            using var _ = game;
            var permanents = Kinds.Split('|').Select(kind => (Permanent)game.Place(game.Bob, kind)).ToList();
            var target = permanents.Single(p => p.Name == chosen);
            var offered = new List<string>();
            game.Script(game.Alice).OtherTargets = request =>
            {
                offered.AddRange(request.CandidatesIn(game.Context(game.Alice)).OfType<Permanent>().Select(p => p.Name));
                return [target];
            };

            (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
            await game.ResolveAsync();

            offered.Should().BeEquivalentTo(expected, "CR 115.1 — only what the text names may be targeted");
            target.Zone.Should().Be(ZoneType.Graveyard, $"{name} destroys {chosen} (CR 701.8a)");
            game.Bob.Zones.Graveyard.GetCards().Should().Contain(target);
            permanents.Where(p => p != target).Should().OnlyContain(p => p.Zone == ZoneType.Battlefield);
            spell.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData("Abrupt Decay", "Glorious Anthem")]
    [InlineData("Murder", "Grizzly Bears")]
    [InlineData("Shatter", "Bone Saw")]
    [InlineData("Vindicate", "Forest")]
    [InlineData("Stone Rain", "Forest")]
    [InlineData("Lightning Bolt", "Grizzly Bears")]
    [InlineData("Giant Growth", "Grizzly Bears")]
    [InlineData("Last Gasp", "Grizzly Bears")]
    [InlineData("Dismember", "Grizzly Bears")]
    [InlineData("Tainted Strike", "Grizzly Bears")]
    public async Task ATargetThatHasLeft_IsNotReached(string name, string kind)
    {
        var (game, spell) = Holding(name);
        using var _ = game;
        var target = (Permanent)game.Place(game.Bob, kind);
        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();

        game.Leave(target, ZoneType.Exile);
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Exile, "CR 608.2b — its target is illegal, so nothing happens to it");
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(20);
    }

    // Spell | the creature | its power and toughness before | after.
    [Theory]
    [InlineData("Brute Force", "Grizzly Bears", 5, 5)]
    [InlineData("Bull Rush", "Grizzly Bears", 4, 2)]
    [InlineData("Giant Growth", "Grizzly Bears", 5, 5)]
    [InlineData("Infuriate", "Grizzly Bears", 5, 4)]
    [InlineData("Might of Oaks", "Grizzly Bears", 9, 9)]
    [InlineData("Monstrous Growth", "Grizzly Bears", 6, 6)]
    [InlineData("Mutagenic Growth", "Grizzly Bears", 4, 4)]
    [InlineData("Show of Valor", "Grizzly Bears", 4, 6)]
    [InlineData("Titanic Growth", "Grizzly Bears", 6, 6)]
    [InlineData("Spatial Contortion", "Craw Wurm", 9, 1)]
    [InlineData("Disfigure", "Craw Wurm", 4, 2)]
    [InlineData("Stab", "Craw Wurm", 4, 2)]
    [InlineData("Last Gasp", "Craw Wurm", 3, 1)]
    [InlineData("Grasp of Darkness", "Colossal Dreadmaw", 2, 2)]
    [InlineData("Dismember", "Colossal Dreadmaw", 1, 1)]
    [InlineData("Tainted Strike", "Grizzly Bears", 3, 2)]
    public async Task APump_ChangesItsTargetOnly_UntilTheTurnEnds(string name, string creature, int power, int toughness)
    {
        var library = Enumerable.Repeat("Forest", 8).ToArray();
        using var game = new TestGame(alice: new(Deck: library), bob: new(Deck: library));
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, Pool);
        var target = (Creature)game.Place(game.Alice, creature);
        var other = (Creature)game.Place(game.Alice, creature);
        var printed = (target.Power, target.Toughness);

        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        await game.ResolveAsync();

        (target.Power, target.Toughness).Should().Be((power, toughness));
        (other.Power, other.Toughness).Should().Be(printed);

        await game.RunTurnAsync(game.Alice);

        (target.Power, target.Toughness).Should().Be(printed, "CR 514.2 — until end of turn");
    }

    // CR 704.5f — the two that a creature of exactly that toughness does not survive.
    [Theory]
    [InlineData("Disfigure")]
    [InlineData("Stab")]
    [InlineData("Last Gasp")]
    public async Task AShrink_KillsACreatureItsSize(string name)
    {
        var (game, spell) = Holding(name);
        using var _ = game;
        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");

        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task TaintedStrike_GivesInfect_UntilTheTurnEnds()
    {
        var library = Enumerable.Repeat("Forest", 8).ToArray();
        using var game = new TestGame(alice: new(Deck: library), bob: new(Deck: library));
        var spell = game.Place(game.Alice, "Tainted Strike", ZoneType.Hand);
        game.AddMana(game.Alice, "{B}");
        var target = (Creature)game.Place(game.Alice, "Grizzly Bears");

        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        await game.ResolveAsync();
        game.Services.Effects.Compute(target).Keywords.Should().Contain("Infect");
        await game.RunTurnAsync(game.Alice);

        game.Services.Effects.Compute(target).Keywords.Should().NotContain("Infect");
    }

    // CR 107.4f — a Phyrexian symbol may be paid with 2 life.
    [Theory]
    [InlineData("Gut Shot", "", 18)]
    [InlineData("Gut Shot", "{R}", 20)]
    [InlineData("Mutagenic Growth", "", 18)]
    [InlineData("Mutagenic Growth", "{G}", 20)]
    [InlineData("Dismember", "{C}", 16)]
    [InlineData("Dismember", "{C}{B}{B}", 20)]
    public async Task APhyrexianCost_IsPaidWithManaOrLife(string name, string mana, int life)
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        var target = game.Place(game.Bob, "Craw Wurm");

        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(life);
    }

    [Theory]
    [InlineData("Lightning Bolt", 3)]
    [InlineData("Gut Shot", 1)]
    public async Task ABurnSpell_DamagesAPlayer_ACreature_OrAPlaneswalker(string name, int damage)
    {
        foreach (var kind in new[] { "player", "creature", "planeswalker" })
        {
            var (game, spell) = Holding(name);
            using var _ = game;
            var wurm = (Creature)game.Place(game.Bob, "Craw Wurm");
            var jace = (Planeswalker)await game.EnterAsync(game.Bob, "Jace Beleren");
            var loyalty = jace.Loyalty;
            object target = kind switch { "player" => game.Bob, "creature" => wurm, _ => jace };

            (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
            await game.ResolveAsync();

            game.Bob.LifeTotal.Should().Be(kind == "player" ? 20 - damage : 20);
            wurm.Damage.Should().Be(kind == "creature" ? damage : 0);
            if (kind == "planeswalker" && loyalty <= damage)
                jace.Zone.Should().Be(ZoneType.Graveyard, "CR 120.3c, 704.5i — damage removes loyalty");
            else
                jace.Loyalty.Should().Be(kind == "planeswalker" ? loyalty - damage : loyalty, "CR 120.3c");
        }
    }

    // Spell | how many it draws.
    [Theory]
    [InlineData("Concentrate", 3)]
    [InlineData("Counsel of the Soratami", 2)]
    [InlineData("Divination", 2)]
    [InlineData("Harmonize", 3)]
    [InlineData("Jace's Ingenuity", 3)]
    [InlineData("Lórien Revealed", 3)]
    [InlineData("Quick Study", 2)]
    [InlineData("Reach Through Mists", 1)]
    [InlineData("Tidings", 4)]
    [InlineData("Weave Fate", 2)]
    public async Task ADrawSpell_DrawsItsNumberFromTheTop_AndAShortLibraryLosesTheGame(string name, int drawn)
    {
        foreach (var size in new[] { drawn + 1, drawn - 1, 0 }.Distinct())
        {
            var names = new[] { "Grizzly Bears", "Ornithopter", "Forest", "Plains", "Island", "Swamp" }.Take(size).ToArray();
            using var game = new TestGame(alice: new(Deck: names));
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, Pool);
            var top = game.Alice.Zones.Library.GetCards().ToList();

            (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
            await game.ResolveAsync();

            game.Alice.Zones.Hand.GetCards().Should().Equal(top.Take(drawn));
            game.Alice.Zones.Library.Count.Should().Be(Math.Max(0, size - drawn));
            game.Alice.HasLost.Should().Be(size < drawn, "CR 704.5b");
        }
    }

    [Fact]
    public async Task LorienRevealed_IslandcyclingFindsAnIsland_AndIsDiscarded()
    {
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears", "Island", "Forest"]));
        var card = (Card)game.Place(game.Alice, "Lórien Revealed", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{C}");
        card.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword).Should().Contain(["Islandcycling", "Cycling"]);

        (await game.ActivateAsync(game.Alice, card.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Island");
        game.Alice.Zones.Library.Count.Should().Be(2);
    }

    // CR 702.34a — cast from the graveyard for the flashback cost, then exiled.
    private static Task<bool> Flashback(TestGame game, Card card, string mana) => game.ActAsync(game.Alice,
        new PriorityAction.CastSpell(card, [], AlternativeCost: new FlashbackAlternativeCost(
            mana.Length == 0 ? ManaCost.Zero : ManaCost.Parse(mana))));

    [Theory]
    [InlineData("Ancient Grudge", "{G}")]
    [InlineData("Faithless Looting", "{2}{R}")]
    public async Task AFlashbackSpell_IsCastFromTheGraveyardForItsCost_AndExiled(string name, string cost)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Island", "Swamp", "Plains"]));
        var card = (Card)game.Place(game.Alice, name, ZoneType.Graveyard);
        game.Place(game.Bob, "Bone Saw");
        game.SetTurn(game.Alice);
        var fromHand = new FlashbackAlternativeCost(ManaCost.Parse(cost));
        game.AddMana(game.Alice, cost);
        if (name == "Ancient Grudge") game.Script(game.Alice).QueueTargets([game.Bob.Zones.Battlefield.GetCards().Single()]);

        (await Flashback(game, card, cost)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("the flashback cost was paid whole");
        var again = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        fromHand.CanCastFor(again, game.Alice).Should().BeFalse("flashback casts only from the graveyard");
    }

    // Draws two, then discards two of the player's choice; an empty library loses (CR 704.5b).
    [Theory]
    [InlineData(3, 2)]
    [InlineData(3, 0)]
    [InlineData(1, 1)]
    [InlineData(0, 0)]
    public async Task FaithlessLooting_DrawsTwo_ThenDiscardsTwoItChooses(int library, int held)
    {
        var deck = new[] { "Forest", "Island", "Swamp" }.Take(library).ToArray();
        using var game = new TestGame(alice: new(Deck: deck));
        var spell = game.Place(game.Alice, "Faithless Looting", ZoneType.Hand);
        var kept = Enumerable.Range(0, held).Select(_ => game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand)).ToList();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{R}");
        var drawn = game.Alice.Zones.Library.GetCards().Take(2).ToList();
        // One it held and one it drew, where it has both: any card of the hand may go.
        var chosen = (held > 0 ? kept.Take(1).Concat(drawn.Take(1)) : drawn).ToList();
        foreach (var card in chosen) game.Script(game.Alice).QueueFromHand(card);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().HaveCount(Math.Max(0, held + drawn.Count - 2));
        game.Alice.Zones.Graveyard.GetCards().Should().BeEquivalentTo(chosen.Append(spell));
        game.Alice.HasLost.Should().Be(library < 2);
    }

    // Only a basic land card is found, and it enters tapped; with none, nothing does.
    [Theory]
    [InlineData("Forest", true)]
    [InlineData("Grizzly Bears", false)]
    public async Task RampantGrowth_PutsABasicLandOntoTheBattlefieldTapped(string found, bool basic)
    {
        using var game = new TestGame(alice: new(Deck: ["Stomping Ground", found, "Ornithopter"]));
        var spell = game.Place(game.Alice, "Rampant Growth", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{C}{G}");

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        var entered = game.Alice.Zones.Battlefield.GetCards().OfType<Land>().ToList();
        entered.Select(l => l.Name).Should().Equal(basic ? ["Forest"] : []);
        entered.Should().OnlyContain(l => l.IsTapped);
        game.Alice.Zones.Library.Count.Should().Be(basic ? 2 : 3);
    }

    // CR 701.8a, 702.12b — every player's artifacts of mana value X or less, and nothing else.
    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    public async Task Meltdown_DestroysEveryArtifactOfManaValueXOrLess_AtEverySeat(int seats, int x)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var (game, spell) = Holding("Meltdown");
        using var _ = game;
        string[] none = ["Ornithopter", "Bone Saw", "Treasure Vault"], two = ["Azorius Signet"];
        var low = game.Players.SelectMany(player => (x < 2 ? none : [.. none, .. two])
            .Select(name => (Permanent)game.Place(player, name))).ToList();
        var kept = game.Players.SelectMany(player => (x < 2 ? two : []).Concat(new[] { "Dreamstone Hedron", "Grizzly Bears", "Glorious Anthem", "Forest", "Darksteel Myr" })
            .Select(name => (Permanent)game.Place(player, name))).ToList();
        game.Script(game.Alice).QueueX(x);
        var mana = game.Alice.ManaPool.Total;

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Players.Should().HaveCount(seats);
        game.Alice.ManaPool.Total.Should().Be(mana - x - 1, "CR 107.3a — X is paid");
        low.Should().OnlyContain(p => p.Zone == ZoneType.Graveyard);
        kept.Should().OnlyContain(p => p.Zone == ZoneType.Battlefield);
    }
}
