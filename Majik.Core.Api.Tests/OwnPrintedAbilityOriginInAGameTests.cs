using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.LayerMatrix;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// What a permanent has under a symbol it prints (a station symbol, CR 722.2a; max speed, CR 702.178a; a level
/// symbol, CR 711.2a) is its own: the snapshot does not say an effect added it. What an effect gives it, its own
/// included (CR 613.1f), still says so.
/// </summary>
[Trait("Category", "LayerMatrix")]
[Trait("Category", "Guard")]
[OwnCardRows("what the snapshot says added each keyword and ability a card has under its own symbols")]
public sealed class OwnPrintedAbilityOriginInAGameTests
{
    private static LiveTable Table(int seats, Seat alice, Seat? bob = null) => seats == 4
        ? LiveTable.Create(alice, bob ?? new Seat(), new Seat(), new Seat())
        : LiveTable.Create(alice, bob ?? new Seat());

    private static async Task<CardSnapshotDto> ShownAsync(LiveTable t, ICard card, Action arrange)
    {
        CardSnapshotDto? shown = null;
        arrange();
        await t.RunAsync(Look.InMain(t, () => { shown = Look.At(t, card); return null; }));
        t.Problems.Should().BeEmpty();
        return shown!;
    }

    private static void Charge(LiveTable t, ICard ship, int count) =>
        ((Permanent)ship).Counters.Add(CounterType.Charge, count);

    private static void Native(CardSnapshotDto card)
    {
        card.KeywordDetails!.Where(k => k.Added || k.AddedByCardId != null || !string.IsNullOrEmpty(k.AddedByCardName))
            .Should().BeEmpty($"{card.Name}'s keywords are printed on it");
        card.Abilities.Where(a => a.Added || a.AddedByCardId != null || !string.IsNullOrEmpty(a.AddedByCardName))
            .Should().BeEmpty($"{card.Name}'s abilities are printed on it");
    }

    public static TheoryData<string, int, int, string[]> Stations()
    {
        var data = new TheoryData<string, int, int, string[]>();
        foreach (var seats in new[] { 2, 4 })
        {
            data.Add("Lumen-Class Frigate", seats, 2, []);
            data.Add("Lumen-Class Frigate", seats, 12, ["Flying", "Lifelink"]);
            data.Add("Galvanizing Sawship", seats, 3, ["Flying", "Haste"]);
            data.Add("Galvanizing Sawship", seats, 9, ["Flying", "Haste"]);
            data.Add("U.S.S. Defiant, Tough Little Ship", seats, 5, ["Flying", "Hexproof"]);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Stations))]
    public async Task Rule722_2a_WhatAStationCardHasAtItsNumberIsItsOwn(string name, int seats, int counters, string[] keywords)
    {
        var t = Table(seats, new Seat(Battlefield: [name]));
        var ship = t.In(t.Alice, ZoneType.Battlefield, name);

        var shown = await ShownAsync(t, ship, () => Charge(t, ship, counters));

        shown.KeywordDetails!.Select(k => k.Name).Should().Contain(keywords.Append("Station"));
        shown.Abilities.Should().HaveCountGreaterThan(1, "the symbol's abilities are there");
        Native(shown);
    }

    [Theory]
    [InlineData("Muraganda Raceway", 2)]
    [InlineData("Muraganda Raceway", 4)]
    [InlineData("Amonkhet Raceway", 2)]
    [InlineData("Amonkhet Raceway", 4)]
    [InlineData("Endrider Catalyzer", 2)]
    [InlineData("Endrider Catalyzer", 4)]
    public async Task Rule702_178a_WhatAMaxSpeedLineGivesIsTheCardsOwn(string name, int seats)
    {
        var t = Table(seats, new Seat(Battlefield: [name]));
        var card = t.In(t.Alice, ZoneType.Battlefield, name);

        var shown = await ShownAsync(t, card, () => SpeedRules.Change(t.Alice, 4));

        shown.Abilities.Should().Contain(a => a.Kind != "Static" && a.Description.Contains("{"),
            "the max speed ability is there");
        Native(shown);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule711_2a_WhatALevelBandGivesTheLevellerIsItsOwn(int seats)
    {
        var t = Table(seats, new Seat(Battlefield: ["Joraga Treespeaker"]));
        var card = t.In(t.Alice, ZoneType.Battlefield, "Joraga Treespeaker");

        var shown = await ShownAsync(t, card, () => ((Permanent)card).Counters.Add(CounterType.Level, 1));

        shown.Abilities.Should().HaveCountGreaterThan(1, "the band's mana ability is there");
        Native(shown);
    }

    // CR 613.1f — the ability the {LEVEL 5+} band gives the leveller is a group effect of its own, an Elf among Elves.
    [Fact]
    public async Task AGroupEffectUnderALevelSymbolStillAddsToItsOwnCard()
    {
        var t = Table(2, new Seat(Battlefield: ["Joraga Treespeaker"]));
        var card = t.In(t.Alice, ZoneType.Battlefield, "Joraga Treespeaker");

        var shown = await ShownAsync(t, card, () => ((Permanent)card).Counters.Add(CounterType.Level, 5));

        shown.Abilities.Should().ContainSingle(a => a.Added).Which.AddedByCardId.Should().Be(card.InstanceId);
    }

    // CR 613.1f — "Artifact creatures you control have flying" under the symbol: an effect, on the ship as on others.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGroupEffectUnderAStationSymbolStillAddsToItsOwnShip(int seats)
    {
        var t = Table(seats, new Seat(Battlefield: ["Borg Scout Sphere"]));
        var ship = t.In(t.Alice, ZoneType.Battlefield, "Borg Scout Sphere");

        var shown = await ShownAsync(t, ship, () => Charge(t, ship, 6));

        var flying = shown.KeywordDetails!.Single(k => k.Name == "Flying");
        (flying.Added, flying.AddedByCardId).Should().Be((true, (Guid?)ship.InstanceId));
        shown.Abilities.Where(a => a.Kind == "Static").Should().NotBeEmpty().And.OnlyContain(a => !a.Added);
    }

    // CR 613.1f — printed prose "as long as ..., this creature has ..." is a static ability whose effect adds.
    [Fact]
    public async Task AnAsLongAsLineStillAdds()
    {
        var t = Table(2, new Seat(Battlefield: ["Serra Ascendant"]));
        var card = t.In(t.Alice, ZoneType.Battlefield, "Serra Ascendant");

        var shown = await ShownAsync(t, card, () => t.Alice.GainLife(20));

        var flying = shown.KeywordDetails!.Single(k => k.Name == "Flying");
        (flying.Added, flying.AddedByCardId).Should().Be((true, (Guid?)card.InstanceId));
        shown.KeywordDetails!.Single(k => k.Name == "Lifelink").Added.Should().BeFalse();
    }

    [Fact]
    public async Task AKeywordACardGivesItselfByAnEffectStillSaysSo()
    {
        var t = Table(2, new Seat(Battlefield: ["Dragon Whisperer", "Mountain"]));
        var card = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Dragon Whisperer");
        CardSnapshotDto? shown = null;

        await t.RunAsync(Look.InMain(t,
            () => new ActivateAbilityCommand(card.InstanceId, card.Abilities.OfType<ActivatedAbility>().First().Id),
            () => { shown = Look.At(t, card); return null; }));

        t.Problems.Should().BeEmpty();
        var flying = shown!.KeywordDetails!.Single(k => k.Name == "Flying");
        (flying.Added, flying.AddedByCardId).Should().Be((true, (Guid?)card.InstanceId));
    }

    // CR 613.7 — a keyword the card prints under its symbol is its own, whatever gave it first.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AKeywordGivenBeforeTheNumberIsStillTheShipsOwnAtIt(int seats)
    {
        var t = Table(seats, new Seat(Battlefield: ["Levitation", "Galvanizing Sawship"]));
        var ship = t.In(t.Alice, ZoneType.Battlefield, "Galvanizing Sawship");

        var shown = await ShownAsync(t, ship, () => Charge(t, ship, 3));

        shown.KeywordDetails!.Select(k => k.Name).Should().Contain("Flying");
        Native(shown);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AShipThatLosesAllAbilitiesShowsNoneFromItsSymbol(int seats)
    {
        var t = Table(seats, new Seat(Battlefield: ["Galvanizing Sawship"]), BoardMoves.BobWithTrickster);
        var ship = t.In(t.Alice, ZoneType.Battlefield, "Galvanizing Sawship");
        CardSnapshotDto? shown = null;
        Charge(t, ship, 3);

        await t.RunAsync(
            Look.InMain(t, () => null, () => { shown = Look.At(t, ship); return null; }),
            BoardMoves.BobTricksters(t, () => ship, () => true, stackMayBeBusy: true));

        t.Problems.Should().BeEmpty();
        shown!.KeywordDetails.Should().BeEmpty();
        shown.Abilities.Should().OnlyContain(a => !a.Added);
    }

    // CR 707.2 — a copy has the printed card: its symbols and what is under them are its own.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAStationCardHasWhatItCopiedAsItsOwn(int seats)
    {
        var t = Table(seats, new Seat(Hand: ["Phyrexian Metamorph"],
            Battlefield: ["Galvanizing Sawship", "Island", "Island", "Island", "Island"]));
        var ship = t.In(t.Alice, ZoneType.Battlefield, "Galvanizing Sawship");
        var metamorph = t.In(t.Alice, ZoneType.Hand, "Phyrexian Metamorph");
        t.PreferTargets.Add(ship.InstanceId);
        CardSnapshotDto? shown = null;

        await t.RunAsync(Look.InMain(t,
            () => LiveTable.Cast(metamorph),
            () => { Charge(t, metamorph, 3); return null; },
            () => { shown = Look.At(t, metamorph); return null; }));

        t.Problems.Should().BeEmpty();
        shown!.Name.Should().Be("Galvanizing Sawship");
        shown.KeywordDetails!.Select(k => k.Name).Should().Contain(["Flying", "Haste"]);
        Native(shown);
    }

    /// <summary>What no line can be read as adding: every ability and keyword is the permanent's own.</summary>
    private static void Native(TestGame game, Permanent permanent, params string[] keywords)
    {
        var origins = game.Services.Effects.OriginsOf(permanent);
        permanent.Abilities.Where(a => origins.Of(a) is not null).Should().BeEmpty();
        foreach (var keyword in keywords)
        {
            permanent.HasEffectiveKeyword(keyword).Should().BeTrue();
            origins.OfKeyword(keyword).Should().BeNull();
        }
    }

    // CR 711.2a: the frame of a definition card's level symbol, at both ends of its band and outside it.
    [Fact]
    public void WhatALevelSymbolOfADefinitionGivesIsTheCardsOwn()
    {
        using var game = new TestGame();
        var band = new LevelBandActivation(new PtEffects.Band(2, 4, 3, 3), Seq.Of<AbilityDef>(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), default, EffectDef.Grant(new Affected.ThisObject(), "Flying"), TimingDef.AnyTime)));
        var card = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Leveller", "{2}", 1, 2).WithAbility(band).Build(), game.Alice));

        foreach (var (level, has) in new[] { (1, false), (2, true), (4, true), (5, false) })
        {
            card.Counters.Add(CounterType.Level, level - card.Counters.Count(CounterType.Level));
            game.Services.Effects.SyncAbilityGrants();
            card.Abilities.OfType<ActivatedAbility>().Any().Should().Be(has, $"level {level}");
            Native(game, card);
        }
    }

    // CR 707.2, 110.2 and a game copy: the symbol is the object's own on each of them.
    [Fact]
    public void AStolenShipATokenCopyAndACopiedGameKeepItsAbilitiesItsOwn()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Levitation");
        var ship = (Permanent)game.Place(game.Alice, "Galvanizing Sawship");
        ship.Counters.Add(CounterType.Charge, 3);
        Native(game, ship, "Flying", "Haste");

        var token = TokenFactory.CreateCopies(ship, game.Bob).Single();
        game.Services.Effects.OriginsOf(token).OfKeyword("Flying").Should().BeNull();
        token.HasEffectiveKeyword("Flying").Should().BeFalse("counters are not copied");
        token.Counters.Add(CounterType.Charge, 3);
        Native(game, token, "Flying", "Haste");

        var fork = SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(1), _ => new ScriptedAgent(),
            game.Services.Stack, game.Services.TurnState);
        using (fork.Game.EnterScope())
        {
            var forked = fork.State.PlayerFor(game.Alice).Zones.Battlefield.CardsView.OfType<Permanent>()
                .Single(c => c.InstanceId == ship.InstanceId);
            var origins = forked.ActiveEffects!.OriginsOf(forked);
            forked.HasEffectiveKeyword("Haste").Should().BeTrue();
            origins.OfKeyword("Flying").Should().BeNull();
            origins.OfKeyword("Haste").Should().BeNull();
            forked.Abilities.Where(a => origins.Of(a) is not null).Should().BeEmpty();
        }

        game.Services.Effects.Register(ControlEffects.Gain(ship, game.Bob));
        ship.Controller.Should().Be(game.Bob);
        Native(game, ship, "Flying", "Haste");
    }

    // CR 613.1f: a keyword the ship has only from an effect says so below its number, is its own at it, and says so
    // again when the counters go.
    [Fact]
    public void AKeywordGivenByAnEffectIsAddedAgainWhenTheSymbolStops()
    {
        using var game = new TestGame();
        var ship = (Permanent)game.Place(game.Alice, "Galvanizing Sawship");
        ship.Counters.Add(CounterType.Charge, 3);
        // Begins after the ship's own ability, so the two are met in the other order too.
        game.Services.Effects.Register(AbilityEffects.Grant(ship, "Flying"));
        Native(game, ship, "Flying", "Haste");

        ship.Counters.Remove(CounterType.Charge, 1);
        ship.HasEffectiveKeyword("Haste").Should().BeFalse();
        game.Services.Effects.OriginsOf(ship).OfKeyword("Flying").Should().NotBeNull();

        ship.Counters.Add(CounterType.Charge, 1);
        Native(game, ship, "Flying", "Haste");
    }

    // CR 708.2a, 613.1f: a ship without its own abilities has flying only from the effect that gives it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AShipThatHasLostItsSymbolHasAnEffectsKeywordAsAdded(bool faceDown)
    {
        using var game = new TestGame();
        var ship = (Permanent)game.Place(game.Alice, "Galvanizing Sawship");
        ship.Counters.Add(CounterType.Charge, 3);
        if (faceDown) ship.MarkFaceDown();
        else game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(ship));
        ship.HasEffectiveKeyword("Flying").Should().BeFalse();
        Native(game, ship);

        game.Services.Effects.Register(AbilityEffects.Grant(ship, "Flying"));

        ship.HasEffectiveKeyword("Flying").Should().BeTrue();
        ship.HasEffectiveKeyword("Haste").Should().BeFalse();
        game.Services.Effects.OriginsOf(ship).OfKeyword("Flying").Should().NotBeNull();
    }

    private static readonly Regex SymbolLine = new(@"^(\d+\+ \||Max speed —|LEVEL \d)", RegexOptions.Multiline);
    private static readonly Regex LevelSymbol = new(@"^LEVEL (\d+)", RegexOptions.Multiline);
    private static readonly Regex LevelBands = new(@"^(?=LEVEL \d)", RegexOptions.Multiline);
    private static readonly Regex Reminder = new(@"\([^)]*\)");

    /// <summary>A line whose own effect can add to the card that prints it (CR 613.1f).</summary>
    private static readonly Regex AddsByEffect = new(@"\byou control (have|has|gain)\b|\bas long as\b|^During your turn,");

    /// <summary>Every pool card with a symbol, with its charge counters and its controller's speed full and at each of
    /// its level symbols: a new card that shows what it prints as added fails here. Only what a line of the card adds
    /// by its own effect may say so: a keyword that line names, or the ability it quotes.</summary>
    [Fact]
    public async Task EveryPoolCardsOwnSymbolsShowNothingAsAdded()
    {
        var cards = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(c => c.OracleText is { } text && SymbolLine.IsMatch(text)
                && !c.TypeLine.Contains("Instant", StringComparison.Ordinal)
                && !c.TypeLine.Contains("Sorcery", StringComparison.Ordinal))
            .DistinctBy(c => c.Name).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        cards.Select(c => c.Name).Should().Contain(["Borg Cube", "Galvanizing Sawship", "Joraga Treespeaker", "Muraganda Raceway"]);
        var added = new List<string>();

        foreach (var printed in cards)
        {
            var text = Reminder.Replace(printed.OracleText!, "");
            var levels = LevelSymbol.Matches(text).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0);
            foreach (var level in levels)
            {
                // CR 711.2: only the band of this level is in force, so only its lines can add.
                var adding = LevelBands.Split(text)
                    .Where(part => LevelSymbol.Match(part) is not { Success: true } symbol || int.Parse(symbol.Groups[1].Value) == level)
                    .SelectMany(part => part.Split('\n')).Where(l => AddsByEffect.IsMatch(l)).ToList();
                var t = Table(2, new Seat(Battlefield: [printed.Name]));
                var card = t.In(t.Alice, ZoneType.Battlefield, printed.Name);
                var shown = await ShownAsync(t, card, () =>
                {
                    var permanent = (Permanent)card;
                    permanent.Counters.Add(CounterType.Charge, 40);
                    if (level > 0) permanent.Counters.Add(CounterType.Level, level);
                    SpeedRules.Change(t.Alice, 4);
                });
                added.AddRange((shown.KeywordDetails ?? [])
                    .Where(k => k.Added && !adding.Any(l => l.Contains(k.Name, StringComparison.OrdinalIgnoreCase)))
                    .Select(k => $"{printed.Name} ({level}): {k.Name}"));
                added.AddRange(shown.Abilities
                    .Where(a => a.Added && !adding.Any(l => l.Contains('"') || l.Contains(a.Description, StringComparison.OrdinalIgnoreCase)))
                    .Select(a => $"{printed.Name} ({level}): {a.Kind} {a.Description}"));
            }
        }

        added.Should().BeEmpty($"{cards.Count} cards were played");
    }
}
