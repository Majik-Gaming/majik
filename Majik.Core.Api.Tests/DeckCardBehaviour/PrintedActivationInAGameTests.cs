using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.LayerMatrix;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("the text binder adds no second copy of the activations a card was built with")]
public sealed class PrintedActivationBindingGuardTests(ITestOutputHelper output)
{
    private const string Pump = "{R}: This creature gets +1/+0 until end of turn.";
    private const string MultilineGrant = "Other Dragons you control have “Flying\n" + Pump + "\nHaste.”";
    private const string InlineGrant = "Other Dragons you control have \"" + Pump + "\"";
    private const string NestedGrant = "Other Dragons you control have “{T}: Create a 1/1 red Dragon creature token with “Flying\n"
        + Pump + "” Activate only as a sorcery.”";
    private const string QuotedThreshold = "Other Dragons you control have “Flying\n8+| Haste.”";

    [Theory]
    [InlineData(MultilineGrant, 0)]
    [InlineData(InlineGrant, 0)]
    [InlineData(Pump + "\n" + MultilineGrant, 1)]
    [InlineData(MultilineGrant + "\n" + Pump, 1)]
    [InlineData(InlineGrant + "\n" + Pump, 1)]
    [InlineData(NestedGrant, 0)]
    [InlineData(Pump + "\n" + NestedGrant, 1)]
    [InlineData(NestedGrant + "\n" + Pump, 1)]
    [InlineData(QuotedThreshold + "\n" + Pump, 1)]
    [InlineData(Pump + "\n" + Pump, 2)]
    public async Task OnlyTheOwnPumpActivationsAreInstalledAndPaidFor(string oracle, int expected)
    {
        using var game = new TestGame();
        var row = new CardEntity
        {
            Name = "Quotation Fixture",
            TypeLine = "Creature — Dragon",
            OracleText = oracle,
            Power = "2",
            Toughness = "2",
        };
        var factory = new ScryfallCardFactory(new PrintedFixture(row), effects: game.Services.Effects);
        var source = (Permanent)game.Place(game.Alice, factory.Create(row.Name, game.Alice));
        var activations = source.Abilities.OfType<ActivatedAbility>().ToArray();
        activations.Should().HaveCount(expected);

        foreach (var activation in activations)
        {
            game.AddMana(game.Alice, "R");
            (await game.ActivateAsync(game.Alice, activation)).Should().BeTrue();
            game.Alice.ManaPool.IsEmpty.Should().BeTrue();
            await game.ResolveAsync();
        }
        source.GetEffectivePower().Should().Be(2 + expected);
        source.GetEffectiveToughness().Should().Be(2);
    }

    private sealed class PrintedFixture(CardEntity row) : ICardRepository
    {
        public CardEntity? GetByName(string name) => name == row.Name ? row : null;
        public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) =>
            names.Contains(row.Name, StringComparer.Ordinal) ? [row] : [];
        public bool IsImplemented(string name) => name == row.Name;
        public IReadOnlyList<CardEntity> Search(string? q, bool implementedOnly, int limit,
            IReadOnlyList<string>? colors = null, IReadOnlyList<string>? types = null, IReadOnlyList<int>? cmcBuckets = null) =>
            throw new NotSupportedException();
        public void SetImplemented(string name, bool value) => throw new NotSupportedException();
    }

    [Fact]
    public async Task AStationThresholdDoesNotGiveTheUnstationedSourceAnActivation()
    {
        const string name = "Debris Field Crusher";
        var table = LiveTable.Create(
            new Seat(Battlefield: [name, "Grizzly Bears", "Mountain", "Mountain"]), new Seat());
        using var facade = table.Facade;
        var ship = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
        var bearer = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var pump = Assert.Single(ship.AbilitiesOfEveryFace.OfType<ConditionalSelfGrant>()
            .Where(grant => grant.ChargeThreshold == 8).Select(grant => grant.Ability).OfType<ActivatedAbility>());
        var label = Assert.IsType<string>(pump.Label);
        ship.Counters.Add(CounterType.Charge, 7);

        var seen = 0;
        await table.RunAsync(prompt =>
        {
            if (seen == 3 || prompt.LegalActions is not { } legal) return null;
            var available = seen == 1;

            // CR 702.184a, 722.2a: Station itself is printed above the symbol. Only the pump follows the charge counters.
            var active = ship.EffectiveAbilities.OfType<ActivatedAbility>().ToArray();
            var station = Assert.Single(active, a => a.Definition is ActivatedAbilityDef frame && Station.Is(frame));
            Guid[] expected = available ? [station.Id, pump.Id] : [station.Id];
            Assert.Equal(expected.Order(), active.Select(a => a.Id).Order());
            Assert.Equal(expected.Select(id => (Guid?)id).Order(),
                Look.At(table, ship).Abilities.Where(a => a.Kind == PriorityLegalActions.ActivatedKind).Select(a => a.Id).Order());

            var offers = legal.ActivatableAbilities.Where(a => a.PermanentInstanceId == ship.InstanceId).ToArray();
            Assert.All(offers, a => Assert.Contains(a.AbilityId, expected));
            Assert.Equal(available, offers.Any(a => a.AbilityId == pump.Id));
            Assert.All((legal.UnavailableAbilities ?? []).Where(a => a.PermanentInstanceId == ship.InstanceId),
                a => Assert.Equal(station.Id, a.AbilityId));

            var granted = GrantedActivatedAbilities.For([ship], bearer, table.Alice, bearer, EmbeddedCardRepository.Shared.GetByName)
                .OfType<ActivatedAbility>().ToArray();
            Assert.Equal(expected.Length, granted.Length);
            Assert.Equal(available, granted.Any(a => a.Definition == pump.Definition || a.GrantedFrom?.Text == label));

            if (seen == 0) ship.Counters.Add(CounterType.Charge, 1);
            else if (available) ship.Counters.Remove(CounterType.Charge, 1);
            seen++;
            return null;
        });

        table.Problems.Should().BeEmpty();
        Assert.Equal(3, seen);
    }

    [Fact]
    public void AnUnregisteredNameBindsRepeatedCostsInPrintedOrder()
    {
        using var game = new TestGame();
        var bearer = game.Place(game.Alice, "Grizzly Bears");
        var row = new CardEntity { Name = "Unregistered printed bearer", TypeLine = "Creature — Bear" };
        var lines = new[]
        {
            "{U}: Unregistered printed bearer gains shroud until end of turn.",
            "{U}: Unregistered printed bearer gets +0/+1 until end of turn.",
            "{U}: Unregistered printed bearer gains flying until end of turn.",
        };
        row.OracleText = string.Join('\n', lines);
        OracleActivatedAbilityBinder.BindPrinted(bearer, row, game.Alice);
        bearer.Abilities.OfType<ActivatedAbility>().Select(a => a.Label).Should().Equal(lines);
    }

    [Fact]
    public void APrintedLandGrantWithReminderTextBindsOnceAcrossBothReaders()
    {
        using var game = new TestGame();
        var land = game.Place(game.Alice, "Forest");
        const string grant = "{1}, {T}: Creatures you control gain lifelink until end of turn.";
        var row = new CardEntity
        {
            Name = "Unregistered land", TypeLine = "Land",
            OracleText = "{T}: Add {G}.\n" + grant + " (Damage dealt by a source with lifelink also causes its controller to gain that much life.)",
        };
        OracleActivatedAbilityBinder.BindPrinted(land, row, game.Alice);
        LandActivatedAbilityBinder.Bind(land, row, game.Alice, game.Services.Effects);
        land.Abilities.OfType<ActivatedAbility>().Where(a => a is not IManaAbility)
            .Should().ContainSingle().Which.Label.Should().Be(grant);
    }

    [Theory]
    [InlineData("Ezuri, Renegade Leader", 2)]
    [InlineData("Pia Nalaar", 2)]
    [InlineData("Vault of the Archangel", 1)]
    public void ExistingNonmanaActivationsAreNotDuplicated(string name, int printedCount)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name);
        card.Abilities.OfType<ActivatedAbility>().Where(a => a is not IManaAbility)
            .Should().HaveCount(printedCount);
    }

    // CR 113.2c, 602.1: compare the whole frame, including cost and target, once per
    // printed occurrence. A different activation at the same price cannot satisfy it.
    [Fact]
    public void EveryMigratedCardHasExactlyOneAbilityPerPrintedFrame()
    {
        using var game = new TestGame();
        var checkedCards = 0;
        var checkedLines = 0;
        // CR 702.122a: "Crew N" is a keyword line with an activated ability; its frame is the crew family's.
        var crew = new CrewFamily();
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue))
        {
            if (row.OracleText is not { } text || ImplementedCardNames.HasRealFactory(row.Name)) continue;
            var usesEndOfTurn = text.Contains(" until end of turn.", StringComparison.Ordinal)
                && OracleActivatedAbilityBinder.HasMultiplePrintedActivations(text);
            var expected = PrintedLines.Of(row)
                .TakeWhile(p => !p.Text.StartsWith("STATION ", StringComparison.Ordinal) && !p.Text.Contains("+ |", StringComparison.Ordinal))
                .Where(LineText.IsUnconditional)
                .Select(p => p.Text.StartsWith("Crew ", StringComparison.Ordinal) && crew.Read(row, p) is { } reading
                    ? (Text: $"Crew {reading.Parameters}", Frame: (ActivatedAbilityDef?)crew.Define(reading)!.Value[0])
                    : (p.Text, Frame: !p.Text.Contains(':') ? null : PumpUntilEndOfTurnFamily.ReadFrame(row, p)
                    ?? CombatRestrictionThisTurnFamily.ReadFrame(row, p.Text)
                    ?? AttackPermissionThisTurnFamily.ReadFrame(row, p.Text)
                    ?? (ActivatedSelfBlockingFamily.EndsWithEffect(p.Text)
                        || RegenerateSelfFamily.IsLine(row, p.Text)
                        || (usesEndOfTurn && p.Text.EndsWith(" until end of turn.", StringComparison.Ordinal))
                        ? Grammar.Engine.ReadLine<ActivatedAbilityDef>(p, row, out _) : null)
                    ?? (SimpleActivationFamily.ReadSharedFrame(row, p) is { Effect: EffectDef.PutIntoLibrary } placement
                        ? placement : null)))
                .Where(p => p.Frame is not null).ToList();
            if (expected.Count == 0 || game.Game.CreateCard(game.Alice, row.Name) is not Permanent source) continue;
            // #4558 omits crew only for an undefined star. Still compare all other activations
            // and check that such a Vehicle did not acquire an unexpected crew frame.
            if ((row.Power == "*" && source.CharacteristicPowerToughness?.Power is null)
                || (row.Toughness == "*" && source.CharacteristicPowerToughness?.Toughness is null))
                expected.RemoveAll(e => IsCrew(e!));
            var actual = source.AbilitiesOnUpFace.Select(a => a switch
            {
                Majik.Core.Effects.ConditionalSelfGrant { Ability: ActivatedAbility child } grant => (grant.Text, child.Definition),
                ActivatedAbility activation => (activation.Label, activation.Definition),
                _ => default,
            }).Where(pair => pair.Definition is ActivatedAbilityDef)
                .Select(pair => (pair.Item1!, Frame: (ActivatedAbilityDef?)pair.Definition));
            // The text build installs a keyword line's crew before the card's other activations, so each kind is compared in its own order.
            static bool IsCrew((string, ActivatedAbilityDef? Frame) pair) => pair.Frame?.Effect is EffectDef.BecomeCrewed;
            actual.Where(a => IsCrew(a)).Should().Equal(expected.Where(e => IsCrew(e!)), row.Name);
            actual.Where(a => !IsCrew(a)).Should().Equal(expected.Where(e => !IsCrew(e!)), row.Name);
            checkedCards++;
            checkedLines += expected.Count;
        }
        output.WriteLine($"{checkedLines} printed frames on {checkedCards} text-built cards");
        checkedLines.Should().BeGreaterThan(100);
    }
}

public sealed class PrintedActivationInAGameTests
{
    [Theory]
    [InlineData("Cromat", "UR", "flying", "Cromat")]
    [InlineData("Dragon Whisperer", "R", "flying")]
    [InlineData("Hackrobat", "B", "deathtouch")]
    [InlineData("Kavu Glider", "U", "flying")]
    [InlineData("Knight of Stromgald", "B", "first strike")]
    [InlineData("Morphling", "U", "flying")]
    [InlineData("Morphling", "U", "shroud")]
    [InlineData("Order of Leitbur", "W", "first strike")]
    [InlineData("Order of the Ebon Hand", "B", "first strike")]
    [InlineData("Order of the White Shield", "W", "first strike")]
    [InlineData("Rakdos Pit Dragon", "RR", "flying")]
    [InlineData("Savage Knuckleblade", "R", "haste")]
    [InlineData("Skyship Stalker", "R", "first strike")]
    [InlineData("Skyship Stalker", "R", "haste")]
    [InlineData("Stromgald Crusader", "B", "flying")]
    [InlineData("Thornling", "G", "haste")]
    [InlineData("Thornling", "G", "trample")]
    [InlineData("Thornling", "G", "indestructible")]
    [InlineData("Truefire Paladin", "RW", "first strike")]
    [InlineData("White Shield Crusader", "W", "flying")]
    [InlineData("Windreaver", "W", "vigilance")]
    public async Task SelectedSelfGrantSpendsItsPrintedManaAndExpires(
        string name, string mana, string keyword, string subject = "This creature")
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var cost = string.Concat(mana.Select(symbol => $"{{{symbol}}}"));
        var ability = Printed(source, $"{cost}: {subject} gains {keyword} until end of turn.");
        source.HasEffectiveKeyword(keyword).Should().BeFalse();
        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();
        source.HasEffectiveKeyword(keyword).Should().BeTrue();
        game.Services.Effects.ExpireEndOfTurn();
        source.HasEffectiveKeyword(keyword).Should().BeFalse();
    }

    // CR 107.4e, 602.2b, 611.2a. Either half of a hybrid symbol buys exactly the selected keyword.
    [Theory]
    [InlineData("W", "flying", "first strike")]
    [InlineData("B", "first strike", "flying")]
    public async Task EqualHybridCostsBuyDifferentKeywords(string mana, string chosen, string other)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Stillmoon Cavalier");
        var ability = Printed(source, "{W/B}: This creature gains " + chosen + " until end of turn.");
        game.AddMana(game.Alice, "R");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(1);
        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(1);
        await game.ResolveAsync();
        source.HasEffectiveKeyword(chosen).Should().BeTrue();
        source.HasEffectiveKeyword(other).Should().BeFalse();
        game.Services.Effects.ExpireEndOfTurn();
        source.HasEffectiveKeyword(chosen).Should().BeFalse();
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task TargetedPumpPaysManaAndTapsTheSourceWithoutDiscardingItToChannel()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Ghost-Lit Nourisher");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        source.ClearSummoningSickness();
        var ability = Printed(source, "{2}{G}, {T}: Target creature gets +2/+2 until end of turn.");
        ability.TargetRequests.Should().ContainSingle().Which.Spec.Description.Should().Be("target creature");
        game.AddMana(game.Alice, "2G");
        var land = game.Place(game.Bob, "Forest");
        (await game.ActivateAsync(game.Alice, ability, land)).Should().BeFalse();
        source.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(3);
        (await game.ActivateAsync(game.Alice, ability, target)).Should().BeTrue();
        source.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();
        target.GetEffectivePower().Should().Be(4);
        target.GetEffectiveToughness().Should().Be(4);
        source.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.ExpireEndOfTurn();
        target.GetEffectivePower().Should().Be(2);
        target.GetEffectiveToughness().Should().Be(2);
    }

    [Fact]
    public async Task SacrificedMountGrantsBothKeywordsOnlyToItsControllersCreaturesWithCounters()
    {
        using var game = new TestGame();
        var ox = (Permanent)game.Place(game.Alice, "Bulwark Ox");
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var empty = (Permanent)game.Place(game.Alice, "Hill Giant");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var land = (Permanent)game.Place(game.Alice, "Forest");
        foreach (var p in new[] { mine, theirs, land }) CountersService.Add(p, CounterType.Charge, 1);
        var ability = Printed(ox, "Sacrifice this creature: Creatures you control with counters on them gain hexproof and indestructible until end of turn.");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        ox.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        foreach (var keyword in new[] { "Hexproof", "Indestructible" })
        {
            mine.HasEffectiveKeyword(keyword).Should().BeTrue();
            new[] { empty, theirs, land }.Should().OnlyContain(p => !p.HasEffectiveKeyword(keyword));
        }
        game.Services.Effects.ExpireEndOfTurn();
        mine.HasEffectiveKeyword("Hexproof").Should().BeFalse();
        mine.HasEffectiveKeyword("Indestructible").Should().BeFalse();
    }

    [Fact]
    public async Task AGroupRestrictedByAKeywordChecksTheLiveCreatures()
    {
        using var game = new TestGame();
        const string name = "Labyrinth Raptor";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var source = (Permanent)game.Place(game.Alice, name);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var enemy = (Permanent)game.Place(game.Bob, name);
        var line = PrintedLines.Of(row).Single(p => p.Text.StartsWith("{B}{R}:")).Text;
        var frame = Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, row, out _)!;
        var ability = frame.Bind(source, game.Alice, line);
        source.AddAbility(ability);
        game.AddMana(game.Alice, "BR");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();
        source.GetEffectivePower().Should().Be(3);
        bears.GetEffectivePower().Should().Be(2);
        enemy.GetEffectivePower().Should().Be(2);
        game.Services.Effects.ExpireEndOfTurn();
        source.GetEffectivePower().Should().Be(2);
    }

    [Fact]
    public async Task AProtectionQualityCanBeACardType()
    {
        using var game = new TestGame();
        var tower = (Permanent)game.Place(game.Alice, "Tower of the Magistrate");
        var protectedCreature = game.Place(game.Alice, "Grizzly Bears");
        var artifact = game.Place(game.Bob, "Ornithopter");
        var ordinary = game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, "1");
        var ability = Printed(tower, "{1}, {T}: Target creature gains protection from artifacts until end of turn.");
        (await game.ActivateAsync(game.Alice, ability, protectedCreature)).Should().BeTrue();
        await game.ResolveAsync();
        Majik.Core.Rules.Protection.IsProtectedFrom(protectedCreature, artifact).Should().BeTrue();
        Majik.Core.Rules.Protection.IsProtectedFrom(protectedCreature, ordinary).Should().BeFalse();
        game.Services.Effects.ExpireEndOfTurn();
        Majik.Core.Rules.Protection.IsProtectedFrom(protectedCreature, artifact).Should().BeFalse();
    }

    [Fact]
    public async Task ArtifactPumpChecksTypeAndControlAtResolution()
    {
        using var game = new TestGame();
        var dragon = (Permanent)game.Place(game.Alice, "Artificer's Dragon");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var enemy = (Permanent)game.Place(game.Bob, "Artificer's Dragon");
        var power = dragon.GetEffectivePower();
        game.AddMana(game.Alice, "R");
        (await game.ActivateAsync(game.Alice, Printed(dragon, "{R}: Artifact creatures you control get +1/+0 until end of turn."))).Should().BeTrue();
        await game.ResolveAsync();
        dragon.GetEffectivePower().Should().Be(power + 1);
        bear.GetEffectivePower().Should().Be(2);
        enemy.GetEffectivePower().Should().Be(power);
        game.Services.Effects.ExpireEndOfTurn();
        dragon.GetEffectivePower().Should().Be(power);
    }

    [Fact]
    public async Task BattlefieldActivationGrantsIndestructibleToNoncreaturesWithoutExilingTheSource()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Soul of New Phyrexia");
        var mine = (Permanent)game.Place(game.Alice, "Forest");
        var theirs = (Permanent)game.Place(game.Bob, "Forest");
        game.AddMana(game.Alice, "5");
        (await game.ActivateAsync(game.Alice, Printed(source, "{5}: Permanents you control gain indestructible until end of turn."))).Should().BeTrue();
        await game.ResolveAsync();
        mine.HasEffectiveKeyword("Indestructible").Should().BeTrue();
        theirs.HasEffectiveKeyword("Indestructible").Should().BeFalse();
        source.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.ExpireEndOfTurn();
        mine.HasEffectiveKeyword("Indestructible").Should().BeFalse();
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task ProtectionCanTargetANoncreaturePermanentOnlyUnderYourControl()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Eight-and-a-Half-Tails");
        var mine = game.Place(game.Alice, "Forest");
        var theirs = game.Place(game.Bob, "Forest");
        var white = game.Place(game.Bob, "Savannah Lions");
        var green = game.Place(game.Bob, "Grizzly Bears");
        var ability = Printed(source, "{1}{W}: Target permanent you control gains protection from white until end of turn.");
        game.AddMana(game.Alice, "1W");
        (await game.ActivateAsync(game.Alice, ability, theirs)).Should().BeFalse();
        (await game.ActivateAsync(game.Alice, ability, mine)).Should().BeTrue();
        await game.ResolveAsync();
        Majik.Core.Rules.Protection.IsProtectedFrom(mine, white).Should().BeTrue();
        Majik.Core.Rules.Protection.IsProtectedFrom(mine, green).Should().BeFalse();
        game.Services.Effects.ExpireEndOfTurn();
        Majik.Core.Rules.Protection.IsProtectedFrom(mine, white).Should().BeFalse();
    }

    [Fact]
    public async Task RehomingAPrintedFrameAlsoRebuildsItsOtherActivatedLine()
    {
        using var game = new TestGame();
        var donor = game.Place(game.Alice, "Thornscape Apprentice", ZoneType.Exile);
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var cauldron = game.Place(game.Alice, "Agatha's Soul Cauldron");
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        bearer.ClearSummoningSickness();
        var abilities = GrantedActivatedAbilities.For([donor], bearer, game.Alice, cauldron,
            EmbeddedCardRepository.Shared.GetByName).OfType<ActivatedAbility>().ToList();
        abilities.Should().HaveCount(2);
        foreach (var ability in abilities) bearer.AddAbility(ability);
        var tap = abilities.Single(a => a.GrantedFrom!.Text.Contains("Tap target creature", StringComparison.Ordinal));
        game.AddMana(game.Alice, "W");
        (await game.ActivateAsync(game.Alice, tap, target)).Should().BeTrue();
        await game.ResolveAsync();
        bearer.IsTapped.Should().BeTrue();
        target.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task VehicleCanPumpBeforeItBecomesACreature()
    {
        using var game = new TestGame();
        var mech = (Permanent)game.Place(game.Alice, "Vibranium Mining Mech");
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, Printed(mech, "{2}: This Vehicle gets +1/+0 until end of turn."))).Should().BeTrue();
        await game.ResolveAsync();
        TypeEffects.RegisterLandAnimation(game.Services.Effects, mech, null, 4, 4, false);
        mech.GetEffectivePower().Should().Be(5);
        game.Services.Effects.ExpireEndOfTurn();
        mech.GetEffectivePower().Should().Be(4, "the animation persists after the pump expires");
    }

    private static ActivatedAbility Printed(Permanent source, string line) =>
        source.Abilities.OfType<ActivatedAbility>().Single(a => a.Label == line);
}
