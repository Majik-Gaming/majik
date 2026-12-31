using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(BattlefieldSpellPriceFamily.FamilyName)]
[Trait("NotAGuard", "plays printed prices on each card and in selected game positions")]
public sealed partial class BattlefieldSpellPricesInAGameTests
{
    private sealed record Witness(string Spell, string Price, bool OpposingSource = false,
        bool SecondSpell = false, bool OpponentsTurn = false, bool Tapped = false, string[]? Graveyard = null);

    [Fact]
    public void RacersScoreboardWrapsThePrintedDiscountInAGrant()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Racers' Scoreboard");
        Assert.NotNull(card);
        var line = Assert.Single(PrintedLines.Of(card), line => line.RecordText.StartsWith("Max speed — ", StringComparison.Ordinal));
        var grant = new MaxSpeedGrantFamily();
        var reading = Assert.IsType<LineReading>(grant.Read(card, line.RecordText));
        var frame = Assert.IsType<MaxSpeedDef>(Assert.Single(grant.DefineOn(card, reading)!.Value));
        Assert.IsType<CostModifierDef>(Assert.Single(frame.Abilities));
    }

    [Theory]
    [InlineData("Boast")]
    [InlineData("II")]
    [InlineData("II, III")]
    public void ARestrictionPrefixIsNotAnAbilityWord(string prefix) =>
        Assert.False(StaticClause.TryStripLabel($"{prefix} — Spells you cast cost {{1}} less to cast.", out _, out _));

    private static readonly IReadOnlyDictionary<string, Witness> Witnesses = new Dictionary<string, Witness>(StringComparer.Ordinal)
    {
        ["Alabaster Leech"] = new("Silvercoat Lion", "{1}{W}{W}"),
        ["Andradite Leech"] = new("Walking Corpse", "{1}{B}{B}"),
        ["Arcane Melee"] = new("Divination", "{U}", true),
        ["Aura of Silence"] = new("Alpha Myr", "{4}", true),
        ["Centaur Omenreader"] = new("Craw Wurm", "{2}{G}{G}", Tapped: true),
        ["Chill"] = new("Goblin Piker", "{3}{R}", true),
        ["Defense Grid"] = new("Inspiration", "{6}{U}", OpposingSource: true, OpponentsTurn: true),
        ["Derelor"] = new("Walking Corpse", "{1}{B}{B}"),
        ["Edgewalker"] = new("Keepers of the Faith", "{1}{W}"),
        ["Feroz's Ban"] = new("Grizzly Bears", "{3}{G}", true),
        ["Geist-Fueled Scarecrow"] = new("Grizzly Bears", "{2}{G}"),
        ["Geyser Drake"] = new("Inspiration", "{2}{U}", OpponentsTurn: true),
        ["Glowrider"] = new("Divination", "{3}{U}", true),
        ["God-Pharaoh's Statue"] = new("Memnite", "{2}", true),
        ["Grand Arbiter Augustin IV"] = new("Memnite", "{1}", true),
        ["Gran-Gran"] = new("Divination", "{1}{U}", Graveyard: ["Introduction to Prophecy", "Pest Summoning", "Spirit Summoning"]),
        ["Helm of Awakening"] = new("Grizzly Bears", "{G}", true),
        ["Herald of Slaanesh"] = new("Lady Orca", "{3}{B}{R}"),
        ["High Seas"] = new("Goblin Anarchomancer", "{1}{R}{G}", true),
        ["Highspire Bell-Ringer"] = new("Grizzly Bears", "{G}", SecondSpell: true),
        ["Irini Sengir"] = new("Glorious Anthem", "{3}{W}{W}", true),
        ["It That Heralds the End"] = new("Bane of Bala Ged", "{6}"),
        ["Jade Leech"] = new("Grizzly Bears", "{1}{G}{G}"),
        ["Jhoira's Familiar"] = new("Alpha Myr", "{1}"),
        ["Krosan Drover"] = new("Craw Wurm", "{2}{G}{G}"),
        ["Lodestone Golem"] = new("Grizzly Bears", "{2}{G}", true),
        ["Melek, Reforged Researcher"] = new("Opportunity", "{1}{U}{U}", Graveyard: ["Opt"]),
        ["Naiad of Hidden Coves"] = new("Inspiration", "{2}{U}", OpponentsTurn: true),
        ["Raging Battle Mouse"] = new("Grizzly Bears", "{G}", SecondSpell: true),
        ["Ragemonger"] = new("Canyon Minotaur", "{3}"),
        ["Ruby Leech"] = new("Goblin Piker", "{1}{R}{R}"),
        ["Sapphire Leech"] = new("Wind Drake", "{2}{U}{U}"),
        ["Shadow in the Warp"] = new("Craw Wurm", "{2}{G}{G}"),
        ["Spectacle Mage"] = new("Opportunity", "{3}{U}{U}"),
        ["Sphere of Resistance"] = new("Memnite", "{1}", true),
        ["Squeeze"] = new("Divination", "{5}{U}", true),
        ["Stone Calendar"] = new("Grizzly Bears", "{G}"),
        ["Thalia, Guardian of Thraben"] = new("Sol Ring", "{2}", true),
        ["Thalia, the Survivor"] = new("Sol Ring", "{2}", true),
        ["Thorn of Amethyst"] = new("Sol Ring", "{2}", true),
        ["Urza's Filter"] = new("The Lady of the Mountain", "{2}{R}{G}", true),
        ["Uthros Psionicist"] = new("Centaur Courser", "{G}", SecondSpell: true),
        ["Vryn Wingmare"] = new("Sol Ring", "{2}", true),
        ["Warden of Evos Isle"] = new("Wind Drake", "{1}{U}"),
        ["Watcher of the Spheres"] = new("Wind Drake", "{1}{U}"),
    };

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, 2), canPlay: CanPlay);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    internal static bool Selects(CardEntity card) => CanPlay(card.Name)
        && NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    private const string GraveyardDiscount = "Spells you cast from your graveyard cost {1} less to cast.";

    private static bool HasGraveyardDiscount(string name) =>
        EmbeddedCardRepository.Shared.GetByName(name) is { } card
        && PrintedLines.Of(card).Any(line => line.Text == GraveyardDiscount);

    private static bool CanPlay(string name) => Witnesses.ContainsKey(name) || name == "Boreal Elemental"
        || HasGraveyardDiscount(name) || TargetPriceReleaseGames.CoversSource(name);

    public static TheoryData<string, int> Cards()
    {
        var rows = new TheoryData<string, int>();
        var graveyardDiscounts = EmbeddedCardRepository.SharedRows
            .Where(card => HasGraveyardDiscount(card.Name) && NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null)
            .Select(card => card.Name);
        foreach (var name in Witnesses.Keys.Concat(graveyardDiscounts))
        {
            rows.Add(name, 2);
            rows.Add(name, 4);
        }
        return rows;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task PrintedPricesAreQuotableAndPayable(string name, int seats) => Play(name, seats);

    private static async Task Play(string name, int seats)
    {
        if (TargetPriceReleaseGames.CoversSource(name))
        {
            await TargetPriceReleaseGames.PlaySource(name, seats);
            return;
        }
        if (name == "Boreal Elemental")
        {
            await new TargetSpellPriceInAGameTests().BorealElementalTaxesSpellsAimedAtIt(seats);
            return;
        }
        if (HasGraveyardDiscount(name))
        {
            await PlayGraveyardDiscount(name, seats);
            return;
        }
        var witness = Witnesses[name];
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var caster = game.Alice;
        var controller = witness.OpposingSource ? game.Players[^1] : caster;
        if (witness.Graveyard is { } buried)
            foreach (var card in buried) game.Place(controller, card, ZoneType.Graveyard);
        if (witness.SecondSpell)
        {
            Assert.True(await game.CastAsync(caster, game.Place(caster, "Memnite", ZoneType.Hand)));
            await game.ResolveAsync();
        }
        if (witness.OpponentsTurn) game.SetTurn(game.Bob);
        var source = PutFromText(game, controller, name);
        if (witness.Tapped) ((Permanent)source).Tap();
        var spell = game.Place(caster, witness.Spell, ZoneType.Hand);
        Assert.Equal(witness.Price, Quote(game, caster, spell));
        object[] targets = witness.Spell is "Inspiration" or "Opportunity" ? [caster] : [];
        var mana = ManaCost.Parse(witness.Price);
        var lastUnit = mana.Generic > 0 ? "{1}" : witness.Price[^3..];
        game.AddMana(caster, mana.Generic > 0 ? mana.WithGeneric(mana.Generic - 1).ToBraceString() : witness.Price[..^3]);
        Assert.False(await game.CastAsync(caster, spell, targets));
        Assert.Equal(ZoneType.Hand, spell.Zone);
        game.AddMana(caster, lastUnit);
        Assert.True(await game.CastAsync(caster, spell, targets));
        Assert.True(caster.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.True(spell.Zone is ZoneType.Battlefield or ZoneType.Graveyard);
        if (name == "Watcher of the Spheres")
            Assert.Equal(3, ((Permanent)source).GetEffectivePower());
    }

    private static async Task PlayGraveyardDiscount(string name, int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        PutFromText(game, you, name);
        var buried = game.Place(you, "Deep Analysis", ZoneType.Graveyard);
        var inHand = game.Place(you, "Deep Analysis", ZoneType.Hand);
        Assert.Equal("{3}{U}", Quote(game, you, inHand));
        var offer = Assert.Single(CastOptions.Candidates(you, game.Context(you)),
            option => option.Card == buried && option.Kind == CastOptions.FlashbackKind);
        Assert.Equal("{U}", offer.ManaCost.ToBraceString());

        var cast = new PriorityAction.CastSpell(buried, [], AlternativeCost: offer.Alternative);
        Assert.False(await game.ActAsync(you, cast));
        game.AddMana(you, "{U}");
        game.Script(you).QueueTargets([you]);
        Assert.True(await game.ActAsync(you, cast));
        Assert.True(you.ManaPool.IsEmpty);
        Assert.Equal(17, you.LifeTotal);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, buried.Zone);

        var escaping = game.Place(you, "Sweet Oblivion", ZoneType.Graveyard);
        for (var i = 0; i < 4; i++) game.Place(you, "Forest", ZoneType.Graveyard);
        var escape = Assert.Single(CastOptions.Candidates(you, game.Context(you)),
            option => option.Card == escaping && option.Kind == CastOptions.EscapeKind);
        Assert.Equal("{2}{U}", escape.ManaCost.ToBraceString());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheAnnouncedHybridColorsDetermineTheReduction(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        PutFromText(game, you, "Ragemonger");
        PutFromText(game, you, "Ragemonger");
        var reckoner = game.Place(you, "Boros Reckoner", ZoneType.Hand);
        Assert.False(await game.CastAsync(you, reckoner));
        game.AddMana(you, "{W}");
        Assert.True(await game.CastAsync(you, reckoner));
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, reckoner.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AThresholdDiscountReadsTheAnnouncedX(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        PutFromText(game, you, "Spectacle Mage");
        var spring = game.Place(you, "Mind Spring", ZoneType.Hand);
        game.AddMana(you, "{2}{U}{U}");
        game.Script(you).QueueX(3);

        Assert.True(await game.CastAsync(you, spring));
        Assert.True(you.ManaPool.IsEmpty);
        var handSize = you.Zones.Hand.Count;
        await game.ResolveAsync();
        Assert.Equal(handSize + 3, you.Zones.Hand.Count);
    }

    [Theory]
    [SecondEffectCase]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.Copy)]
    public void OpponentTaxFollowsTheCurrentSourceAtFourSeats(Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library, atLeast: 4);
        var table = Table.Of(game);
        var original = (Permanent)PutFromText(game, table.Owner, "Thalia, the Survivor");
        var source = table.TakeNow(original);
        foreach (var caster in game.Players)
        {
            var ring = game.Place(caster, "Sol Ring", ZoneType.Hand);
            var expected = ReferenceEquals(caster, table.You) ? "{1}" : "{2}";
            Assert.Equal(expected, CostReduction.TotalCost(ring, caster, game.Players).ToBraceString());
        }
        game.Leave(source, ZoneType.Exile);
        var next = game.Place(game.Players[^1], "Sol Ring", ZoneType.Hand);
        Assert.Equal("{1}", CostReduction.TotalCost(next, game.Players[^1], game.Players).ToBraceString());
    }

    [Fact]
    [SecondEffectCase]
    public async Task ASpellKeywordDiscountReadsTheChosenFace()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        PutFromText(game, you, "Warden of Evos Isle");
        var spell = game.Place(you, "Whirlwing Stormbrood // Dynamic Soar", ZoneType.Hand);
        var bear = game.Place(you, "Grizzly Bears");
        Assert.Equal("{3}{U}", Quote(game, you, spell));
        var omen = Assert.Single(CastOptions.Candidates(you, game.Context(you)),
            option => option.Card == spell && option.Alternative is AdventureAlternativeCost);
        Assert.Equal("{2}{G}", omen.ManaCost.ToBraceString());
        game.AddMana(you, "{2}{G}");
        game.Script(you).QueueTargets([bear]);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AlternativeCost: omen.Alternative)));
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(5, ((Permanent)bear).GetEffectivePower());
    }

    [Fact]
    public async Task SacrificingTheTaxSourceForManaDoesNotRepriceTheSpell()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var thalia = PutFromText(game, you, "Thalia, Guardian of Thraben");
        var altar = game.Place(you, "Phyrexian Altar");
        var ring = game.Place(you, "Sol Ring", ZoneType.Hand);
        Assert.Equal("{2}", Quote(game, you, ring));
        game.AddMana(you, "{1}");
        game.Script(you).QueueManaFrom(altar);
        game.Script(you).QueueChoice(candidates => [candidates.Single(card => ReferenceEquals(card, thalia))]);

        Assert.True(await game.CastAsync(you, ring));
        Assert.Equal(ZoneType.Graveyard, thalia.Zone);
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, ring.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThaliaFromPrintedDataTaxesNoncreatureSpells(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var caster = game.Alice;
        PutFromText(game, game.Bob, "Thalia, Guardian of Thraben");
        var creature = game.Place(caster, "Memnite", ZoneType.Hand);
        var artifact = game.Place(caster, "Sol Ring", ZoneType.Hand);
        game.AddMana(caster, "{1}");

        Assert.Equal("{0}", Quote(game, caster, creature));
        Assert.Equal("{2}", Quote(game, caster, artifact));
        Assert.False(await game.CastAsync(caster, artifact));
        Assert.True(await game.CastAsync(caster, creature));
        await game.ResolveAsync();
        game.AddMana(caster, "{1}");
        Assert.True(await game.CastAsync(caster, artifact));
        Assert.True(caster.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, artifact.Zone);
    }

    private static Card PutFromText(TestGame game, Player controller, string name)
    {
        if (NamedCardFactory.DeclaredDefinitionOf(name) is not null) return game.Place(controller, name);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.GenerateReplacing(row);
        Assert.True(result.Card is not null, string.Join("\n", result.Refusals));
        var permanent = (Card)DefinitionBuild.Build(result.Card!.Definition, controller);
        game.Place(controller, permanent);
        return permanent;
    }

    private static string Quote(TestGame game, Player caster, Card card, string kind = CastOptions.NormalKind) =>
        Assert.Single(CastOptions.Candidates(caster, game.Context(caster)),
            option => option.Card == card && option.Kind == kind).ManaCost.ToBraceString();
}
