using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #4126 — a mana ability whose amount is computed when it is activated
/// ("Add {B} for each Swamp you control", devotion, Tron; CR 605.1a) reports
/// what it would make now before it is activated. With no printed seed its
/// generator is its preview, so legal actions (<c>PotentialMana</c>) and the
/// bot count it; before, it read {0} until first tapped.
/// <para>A preview is read on every inspection, so a generator must only
/// compute: it may pay nothing, ask nothing and change nothing (costs go in
/// the ability's additional-cost payer).</para>
/// </summary>
[Trait("Category", "Guard")]
[OwnCardRows("what a counted or chosen mana source shows before it is first tapped")]
public sealed class DynamicManaPreviewClassTests(ITestOutputHelper output)
{
    private static readonly EmbeddedCardRepository Repo = new();

    /// <summary>Every implemented single-faced permanent whose text adds mana.</summary>
    private static IReadOnlyList<string> PermanentsThatAddMana() =>
        ImplementedCardNames.All
            .Select(n => (Name: n, E: Repo.GetByName(n)))
            .Where(x => x.E?.TypeLine is { } tl && !tl.Contains(" // ")
                && !tl.Contains("Instant") && !tl.Contains("Sorcery")
                && (x.E.OracleText ?? "").Contains("Add ", StringComparison.Ordinal))
            .Select(x => x.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

    private static string Snapshot(LiveTable t) => string.Join("|",
        new[] { t.Alice, t.Bob }.Select(p =>
            $"{p.Name}:{p.LifeTotal}:{p.ManaPool}:{p.Zones.Hand.Count}:{p.Zones.Library.Count}:{p.Zones.Graveyard.Count}:{p.Zones.Exile.Count}:"
            + string.Join(",", p.Zones.Battlefield.GetCards().OfType<Permanent>()
                .Select(c => $"{c.Name}/{c.IsTapped}/{string.Join(";", c.Counters.All.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key}={kv.Value}"))}"))));

    /// <summary>Reading a dynamic mana ability's amount, on the battlefield of
    /// a real game, changes nothing and does not throw: the preview is safe to
    /// read from legal actions and the bot.</summary>
    [Fact]
    public void EveryDynamicManaAbility_PreviewsWithoutChangingTheGame()
    {
        var names = PermanentsThatAddMana();
        var dynamic = 0;
        var problems = new List<string>();
        foreach (var name in names)
        {
            LiveTable t;
            ICard card;
            try
            {
                t = LiveTable.Create(new Seat(Battlefield: [name, "Swamp", "Forest", "Island"]), new Seat());
                card = t.In(t.Alice, ZoneType.Battlefield, name);
            }
            catch (Exception)
            {
                continue; // not placeable as a permanent on its own (covered elsewhere)
            }
            foreach (var ability in card.Abilities.OfType<ManaAbility>().Where(a => a.IsDynamic))
            {
                dynamic++;
                var before = Snapshot(t);
                try
                {
                    _ = ability.ManaGenerated;
                    _ = ability.ManaGenerated;
                }
                catch (Exception e)
                {
                    problems.Add($"{name}: reading its amount threw {e.GetType().Name}: {e.Message}");
                    continue;
                }
                if (Snapshot(t) != before) problems.Add($"{name}: reading its amount changed the game");
            }
        }
        output.WriteLine($"{dynamic} dynamic mana abilities on {names.Count} permanents that add mana");
        dynamic.Should().BeGreaterThan(15, "the scan reaches the dynamic mana abilities");
        problems.Should().BeEmpty();
    }

    /// <summary>The amount before activation, in a typical position, is what
    /// the ability makes now (not {0} unless it really makes nothing).</summary>
    [Theory]
    [InlineData("Cabal Coffers", new[] { "Swamp", "Swamp", "Swamp" }, "{B}{B}{B}")]
    [InlineData("Cabal Coffers", new[] { "Island" }, "{0}")]
    [InlineData("Cabal Stronghold", new[] { "Swamp", "Swamp" }, "{B}{B}")]
    [InlineData("Magus of the Coffers", new[] { "Swamp", "Swamp" }, "{B}{B}")]
    [InlineData("Urza's Tower", new[] { "Urza's Mine", "Urza's Power Plant" }, "{C}{C}{C}")]
    [InlineData("Urza's Tower", new string[0], "{C}")]
    [InlineData("Urza's Mine", new[] { "Urza's Tower", "Urza's Power Plant" }, "{C}{C}")]
    [InlineData("Urza's Power Plant", new[] { "Urza's Tower", "Urza's Mine" }, "{C}{C}")]
    [InlineData("Elvish Archdruid", new[] { "Llanowar Elves" }, "{G}{G}")]
    [InlineData("Overgrown Battlement", new[] { "Wall of Roots" }, "{G}{G}")]
    [InlineData("Everflowing Chalice", new string[0], "{0}")]
    public void TheAmount_BeforeActivation_IsWhatItMakesNow(string name, string[] beside, string expected)
    {
        var t = LiveTable.Create(new Seat(Battlefield: [name, .. beside]), new Seat());
        var card = t.In(t.Alice, ZoneType.Battlefield, name);
        var ability = card.Abilities.OfType<ManaAbility>().Single(a => a.IsDynamic);
        ability.ManaGenerated.ToBraceString().Should().Be(expected);
    }

    [Theory]
    [InlineData("Cabal Coffers", "CC", "BBB")]
    [InlineData("Cabal Stronghold", "CCC", "BB")]
    public Task TheCountedMode_PaysItsPrintedCost_AndCountsOnlyTheControllersSwamps(
        string name, string payment, string expected) =>
        CheckCountedMode(name, payment, expected);

    [Fact]
    [Validates("Magus of the Coffers", 1)]
    public Task Magus_CountsBasicAndNonbasicSwamps_AndChargesTwoMana() =>
        CheckCountedMode("Magus of the Coffers", "CC", "BBB");

    private static async Task CheckCountedMode(
        string name, string payment, string expected)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, name);
        var ability = Assert.Single(source.Abilities.OfType<ManaAbility>(), a => a.IsDynamic);
        game.Place(game.Bob, "Swamp");
        game.Place(game.Carol, "Swamp");
        game.Place(game.Alice, "Island");
        var events = game.Record<Majik.Core.Events.ManaAbilityActivatedEvent>();
        var action = new PriorityAction.ActivateManaAbility(source, ability);

        game.AddMana(game.Alice, payment[1..]);
        Assert.False(ability.CanActivate());
        await game.ActAsync(game.Alice, action);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse(payment[1..])), game.Alice.ManaPool.Counts);
        Assert.False(source.IsTapped);
        Assert.Empty(events);

        Assert.True(ability.ManaGenerated.IsZero);
        game.Place(game.Alice, "Swamp");
        Assert.Equal(ManaCost.Parse("B"), ability.ManaGenerated);
        game.Place(game.Alice, "Snow-Covered Swamp");
        game.Place(game.Alice, "Watery Grave");
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        Assert.Equal(ManaCost.Parse(expected), ability.ManaGenerated);
        Assert.Empty(events);
        Assert.False(source.IsTapped);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));

        game.AddMana(game.Alice, "C");
        await game.ActAsync(game.Alice, action);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse(expected)), game.Alice.ManaPool.Counts);
        Assert.True(source.IsTapped);
        Assert.Single(events);
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.All(game.Players.Skip(1), player => Assert.True(player.ManaPool.IsEmpty));
    }

    [Fact]
    [Validates("Magus of the Coffers", 1)]
    public Task AStolenMagus_ReadsAndChargesTheNewController() =>
        CheckStolenCountedSource("Magus of the Coffers", "CC");

    [Theory]
    [InlineData("Cabal Coffers", "CC")]
    [InlineData("Cabal Stronghold", "CCC")]
    public Task CoffersOrStronghold_PaymentFollowsAControlChange(string name, string payment) =>
        CheckStolenCountedSource(name, payment);

    [Fact]
    public Task Crypt_PaymentAndGraveyardFollowAControlChange() =>
        CheckStolenCountedSource("Crypt of Agadeem", "CC");

    private static async Task CheckStolenCountedSource(string name, string payment)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Bob, name);
        source.ChangeController(game.Alice);
        source.ClearSummoningSickness();
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Alice, "Doomed Traveler", ZoneType.Graveyard);
        game.Place(game.Alice, "Viscera Seer", ZoneType.Graveyard);
        game.Place(game.Alice, "Dark Ritual", ZoneType.Graveyard);
        game.Place(game.Bob, "Dark Ritual", ZoneType.Graveyard);
        game.Place(game.Bob, "Doomed Dissenter", ZoneType.Graveyard);
        game.Place(game.Bob, "Serrated Scorpion", ZoneType.Graveyard);
        var ability = Assert.Single(source.Abilities.OfType<ManaAbility>(), a => a.IsDynamic);
        game.AddMana(game.Alice, payment);

        Assert.Equal(ManaCost.Parse("B"), ability.ManaGenerated);
        Assert.True(ability.CanActivate());
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("B")), game.Alice.ManaPool.Counts);
        Assert.True(game.Bob.ManaPool.IsEmpty);
        Assert.True(game.Carol.ManaPool.IsEmpty);
        Assert.True(source.IsTapped);
    }

    [Fact]
    [Validates("Magus of the Coffers", 1)]
    public async Task Magus_PaysForASpellDuringManaPayment()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Magus of the Coffers");
        for (var i = 0; i < 3; i++) ((Permanent)game.Place(game.Alice, "Swamp")).Tap();
        var spell = game.Place(game.Alice, "Vampire Nighthawk", ZoneType.Hand);
        game.AddMana(game.Alice, "CC");

        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.True(source.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Stack, spell.Zone);
    }

    [Fact]
    [Validates("Magus of the Coffers", 1)]
    public async Task ACopyOfMagus_UsesItsOwnTapCost_AndCanProduceZero()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Bob, "Magus of the Coffers");
        game.Place(game.Bob, "Swamp");
        game.Script(game.Alice).QueueFromPile(original);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        var ability = Assert.Single(copy.Abilities.OfType<ManaAbility>(), a => a.IsDynamic);
        game.AddMana(game.Alice, "CC");
        var action = new PriorityAction.ActivateManaAbility(copy, ability);

        Assert.False(ability.CanActivate());
        await game.ActAsync(game.Alice, action);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("CC")), game.Alice.ManaPool.Counts);
        copy.ClearSummoningSickness();
        Assert.True(ability.ManaGenerated.IsZero);
        Assert.True(ability.CanActivate());
        await game.ActAsync(game.Alice, action);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.True(copy.IsTapped);
        Assert.False(original.IsTapped);
        Assert.False(ability.CanActivate());
        Assert.Empty(game.Services.Stack.GetAll());
    }

    /// <summary>Tron assembled pays a seven-mana spell in a real game: the
    /// Tower's {C}{C}{C} and the Mine's and Power-Plant's {C}{C} are offered
    /// as the mana they make, and the spell is cast.</summary>
    [Fact]
    public async Task TronAssembled_CastsASevenManaSpell()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Karn Liberated"], Battlefield: ["Urza's Tower", "Urza's Mine", "Urza's Power Plant"], Wastes: 3),
            new Seat());
        var karn = t.In(t.Alice, ZoneType.Hand, "Karn Liberated");
        var offered = false;
        var sent = false;
        await t.RunAsync(p =>
        {
            if (sent || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            if (p.LegalActions?.CastOptions?.Any(o => o.CardInstanceId == karn.InstanceId) != true) return null;
            offered = sent = true;
            return LiveTable.Cast(karn);
        });
        t.Problems.Should().BeEmpty();
        offered.Should().BeTrue("three Tron lands make seven mana (CR 605.1a)");
        karn.Zone.Should().Be(ZoneType.Battlefield);
    }
}
