using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6420 — the generated "{1}, {T}: Add [mana]." cards in real games: the {1} is paid from the pool and the whole output is
/// made (CR 605.1a, 602.2b, 106.1), and without it nothing is tapped (CR 118.3); in a spell's payment (CR 601.2g), a
/// cancelled cast (CR 734.1), taken (CR 602.2), copied (CR 707.2), a new object (CR 400.7), stripped of its text
/// (CR 305.7), in a copy of the game and at three seats as a player leaves (CR 800.4a). Per card, the family's line games
/// play each printed choice and each colour that pays.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class PaidManaDefinitionInAGameTests
{
    private const string AnyColor = "{W}|{U}|{B}|{R}|{G}";

    /// <summary>The 13 cards #6420 wrote: the free outputs, then those that cost {1}.</summary>
    private static readonly (string Name, string Free, string Paid)[] Cohort =
    [
        ("Darkwater Catacombs", "", "{U}{B}"),
        ("Desolate Mire", "", "{W}{B}"),
        ("Ferrous Lake", "", "{U}{R}"),
        ("Helionaut", "", AnyColor),
        ("Mana Prism", "{C}", AnyColor),
        ("Mossfire Valley", "", "{R}{G}"),
        ("Overflowing Basin", "", "{G}{U}"),
        ("Sea Scryer", "{C}", "{U}"),
        ("Shadowblood Ridge", "", "{B}{R}"),
        ("Skycloud Expanse", "", "{W}{U}"),
        ("Sungrass Prairie", "", "{G}{W}"),
        ("Sunscorched Divide", "", "{R}{W}"),
        ("Viridescent Bog", "", "{B}{G}"),
    ];

    public static TheoryData<string, string, string> Cards()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var (name, free, paid) in Cohort) data.Add(name, free, paid);
        return data;
    }

    private static List<ManaAbility> Mana(ICard card) => card.Abilities.OfType<ManaAbility>().ToList();

    // "{U}{B}" for a free ability, "{1}:{U}{B}" for one with a mana price.
    private static string Shown(ManaAbility ability) => ability.ExtraCost?.Mana is { } price
        ? $"{price.ToBraceString()}:{ability.ManaGenerated.ToBraceString()}"
        : ability.ManaGenerated.ToBraceString();

    // The order of the symbols in one bundle means nothing (CR 106.4): the engine writes them in one order.
    private static string Canonical(string mana) => ManaCost.Parse(mana).ToBraceString();

    private static string[] Printed(string free, string paid) =>
    [
        .. free.Split('|', StringSplitOptions.RemoveEmptyEntries),
        .. paid.Split('|').Select(output => "{1}:" + Canonical(output)),
    ];

    private static Task<bool> Activate(TestGame game, Player player, ICard card, string shown) =>
        game.ActAsync(player, new PriorityAction.ActivateManaAbility(card, Ability(card, shown)));

    private static ManaAbility Ability(ICard card, string shown)
    {
        var price = shown.Contains(':') ? "{1}:" : "";
        var wanted = price + Canonical(shown[price.Length..]);
        return Mana(card).Single(a => Shown(a) == wanted);
    }

    private static ManaCounts Counts(string mana) => ManaCounts.Of(ManaCost.Parse(mana));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task TheGeneratedCard_HasItsPrintedAbilitiesOnce_AndOneGenericBuysTheWholeOutput(string name, string free, string paid)
    {
        var outputs = paid.Split('|');
        foreach (var chosen in outputs)
        {
            using var game = new TestGame();
            var card = (Permanent)game.Place(game.Alice, name);
            ((Card)card).Definition.Should().NotBeNull($"{name} is built from its definition");
            Mana(card).Select(Shown).Should().Equal(Printed(free, paid), $"{name} has each printed ability once, in order");
            card.ClearSummoningSickness();
            game.AddMana(game.Alice, "C");

            (await Activate(game, game.Alice, card, "{1}:" + chosen)).Should().BeTrue();

            game.Alice.ManaPool.Counts.Should().Be(Counts(chosen), "the {1} is spent once and the output is added whole");
            game.Bob.ManaPool.IsEmpty.Should().BeTrue();
            card.IsTapped.Should().BeTrue("{T} is part of the cost");
            game.Services.Stack.IsEmpty.Should().BeTrue("a mana ability does not use the stack (CR 605.3b)");
        }
    }

    // CR 118.3, 602.2b: with nothing in the pool the price is not paid, and the source cannot pay it with its own {T}.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task WithNoOtherFunding_NothingIsTappedAndNothingIsMade(string name, string free, string paid)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name);
        card.ClearSummoningSickness();

        foreach (var output in paid.Split('|'))
            await Activate(game, game.Alice, card, "{1}:" + output);

        game.Alice.ManaPool.IsEmpty.Should().BeTrue($"{name} cannot fund itself");
        card.IsTapped.Should().BeFalse();
        if (free.Length == 0) return;

        // Its own {C} is in the pool only once it is tapped, and then it cannot pay {T} again.
        await Activate(game, game.Alice, card, free);
        foreach (var output in paid.Split('|'))
            await Activate(game, game.Alice, card, "{1}:" + output);
        game.Alice.ManaPool.Counts.Should().Be(Counts(free));
    }

    [Theory]
    [InlineData("Helionaut", "{1}:{R}")]
    [InlineData("Sea Scryer", "{1}:{U}")]
    public async Task ACreatureThatJustArrived_CannotPayTheTapCost(string name, string ability)
    {
        using var game = new TestGame();
        var creature = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();
        game.AddMana(game.Alice, "C");

        await Activate(game, game.Alice, creature, ability);

        game.Alice.ManaPool.Counts.Should().Be(Counts("{C}"), "CR 302.6: the price stays in the pool");
        creature.IsTapped.Should().BeFalse();
    }

    // CR 601.2g, 605.3: a filter pays a spell's two colours with another land's {1}, whether the engine or the player picks.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ASpellsCost_IsPaidThroughTheFilterLand(bool thePlayerNamesTheSources, bool taxed)
    {
        // CR 601.2f: Thalia adds one to the spell. The filter still costs exactly one.
        var table = LiveTable.Create(new(Battlefield: taxed ? ["Wastes", "Forest", "Sunscorched Divide"] : ["Wastes", "Sunscorched Divide"],
            Hand: ["Lightning Helix"]), new(Battlefield: taxed ? ["Thalia, Guardian of Thraben"] : []));
        using var facade = table.Facade;
        var wastes = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Wastes");
        var divide = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Sunscorched Divide");
        var helix = table.In(table.Alice, ZoneType.Hand, "Lightning Helix");
        if (thePlayerNamesTheSources)
            table.ManaAnswer = _ => new ChooseManaCommand([wastes.InstanceId, divide.InstanceId]);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(helix)));

        table.Problems.Should().BeEmpty();
        helix.Zone.Should().Be(ZoneType.Graveyard);
        table.Alice.LifeTotal.Should().Be(23);
        wastes.IsTapped.Should().BeTrue();
        divide.IsTapped.Should().BeTrue();
        if (taxed) ((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Forest")).IsTapped.Should().BeTrue();
        table.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    // CR 605.3a, 602.2b, 734.1: the Sailor needs {3}{U}. Only the filter supplies blue.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PayingForAnotherAbility_UsesTheFilterOnlyOnCommit(bool cancel)
    {
        var table = LiveTable.Create(new(Battlefield: ["Spectral Sailor", "Wastes", "Forest", "Plains", "Darkwater Catacombs"]), new());
        using var facade = table.Facade;
        var sailor = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Spectral Sailor");
        var draw = sailor.EffectiveAbilities.OfType<IActivatedAbility>().Single();
        var wastes = table.In(table.Alice, ZoneType.Battlefield, "Wastes");
        var filter = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Darkwater Catacombs");
        var asked = 0;
        if (cancel) table.ManaAnswer = _ => { asked++; return new CancelCastCommand(); };
        ManaCounts? remaining = null;

        await table.RunAsync(table.InMain(
            () => new ActivateManaAbilityCommand(wastes.InstanceId, "C"),
            () => new ActivateAbilityCommand(sailor.InstanceId, draw.Id),
            () => { remaining = table.Alice.ManaPool.Counts; return null; }));

        table.Problems.Should().BeEmpty();
        asked.Should().Be(cancel ? 1 : 0);
        remaining.Should().Be(cancel ? Counts("{C}") : default(ManaCounts));
        filter.IsTapped.Should().Be(!cancel);
        table.Alice.Zones.Hand.GetCards().Count().Should().Be(cancel ? 0 : 1);
    }

    // CR 614.1a, 106.4: the Sphere replaces the output, leaving the cost intact.
    [Fact]
    public async Task DampingSphere_ReplacesBothColorsButStillChargesOne()
    {
        using var game = new TestGame();
        var filter = (Permanent)game.Place(game.Alice, "Darkwater Catacombs");
        game.Place(game.Bob, "Damping Sphere");
        game.AddMana(game.Alice, "G");

        (await Activate(game, game.Alice, filter, "{1}:{U}{B}")).Should().BeTrue();

        filter.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(Counts("{C}"));
    }

    // CR 605.3c, 601.2g: no filter can start a chain on its own. With a feeder a short payment suffices.
    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void AutoPayment_WithManyFilters_NeedsAnIndependentFirstMana(int count)
    {
        using var game = new TestGame();
        for (var i = 0; i < count; i++) game.Place(game.Alice, "Darkwater Catacombs");
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        var cost = ManaCost.Parse("{U}{B}");

        ManaPaymentResolver.ResetSearchStates();
        resolver.CanAutoPay(game.Alice, cost).Should().BeFalse();
        game.Place(game.Alice, "Wastes");
        resolver.CanAutoPay(game.Alice, cost).Should().BeTrue();
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().BeLessThanOrEqualTo(2 * count);
    }

    // CR 734.1: the cast is backed out at the payment, and neither the filter nor the land that would pay it is tapped.
    [Fact]
    public async Task ACancelledCast_LeavesTheFilterAndItsFundingUntapped()
    {
        var table = LiveTable.Create(new(Battlefield: ["Wastes", "Sunscorched Divide"], Hand: ["Lightning Helix"]), new());
        using var facade = table.Facade;
        var helix = table.In(table.Alice, ZoneType.Hand, "Lightning Helix");
        var asked = 0;
        table.ManaAnswer = _ => { asked++; return new CancelCastCommand(); };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(helix)));

        table.Problems.Should().BeEmpty();
        asked.Should().Be(1);
        helix.Zone.Should().Be(ZoneType.Hand);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(land => !land.IsTapped);
        table.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task ASavedGame_ReplaysTheSamePayment()
    {
        static LiveTable Position() =>
            LiveTable.Create(new(Battlefield: ["Wastes", "Sunscorched Divide"], Hand: ["Lightning Helix"]), new());
        var table = Position();
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var wastes = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Wastes");
        var divide = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Sunscorched Divide");
        var helix = table.In(table.Alice, ZoneType.Hand, "Lightning Helix");
        table.ManaAnswer = _ => new ChooseManaCommand([wastes.InstanceId, divide.InstanceId]);
        GameSnapshot? saved = null;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(helix), () =>
        {
            saved = facade.SaveSnapshot();
            return null;
        }));

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        replay.GetState().Players[0].Battlefield.Cards.Where(c => c.Tapped).Select(c => c.Name)
            .Should().BeEquivalentTo("Wastes", "Sunscorched Divide");
        replay.GetState().Players[0].Life.Should().Be(table.Alice.LifeTotal);
        replay.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    // CR 602.2, 108.3, 800.4a: the taken Helionaut takes its price from, and gives its mana to, the player who controls it,
    // and goes home when that player leaves a game of three.
    [Fact]
    public async Task ATakenSource_IsPaidByItsController_AndByItsOwnerAgainWhenThatPlayerLeaves()
    {
        using var game = new TestGame(carol: new());
        var helionaut = (Permanent)game.Place(game.Alice, "Helionaut");
        game.Services.Effects.Register(ControlEffects.Gain(helionaut, game.Carol));
        helionaut.Controller.Should().BeSameAs(game.Carol);
        game.AddMana(game.Alice, "C");

        await Activate(game, game.Alice, helionaut, "{1}:{U}");
        game.Alice.ManaPool.Counts.Should().Be(Counts("{C}"), "the owner does not control it");
        helionaut.IsTapped.Should().BeFalse();

        game.SetTurn(game.Carol);
        helionaut.ClearSummoningSickness();
        game.AddMana(game.Carol, "C");
        (await Activate(game, game.Carol, helionaut, "{1}:{U}")).Should().BeTrue();
        game.Carol.ManaPool.Counts.Should().Be(Counts("{U}"));

        var concession = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Carol);
        helionaut.Controller.Should().BeSameAs(game.Alice);
        Mana(helionaut).Should().HaveCount(5).And.OnlyContain(a => a.Controller == game.Alice);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    // CR 707.2: the copy has the printed abilities with their price, each once, and its controller pays it.
    [Theory]
    [InlineData("Sea Scryer", "{C}", "{U}")]
    [InlineData("Helionaut", "", AnyColor)]
    public async Task ACopy_HasTheSameAbilitiesAndPrice_AndItsControllerPays(string name, string free, string paid)
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, name);
        game.Script(game.Bob).QueueFromPile(original);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        await game.ResolveAsync();

        game.Services.Effects.Compute(clone).Name.Should().Be(name);
        Mana(clone).Select(Shown).Should().Equal(Printed(free, paid));
        clone.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "C");
        var chosen = paid.Split('|')[0];
        (await Activate(game, game.Bob, clone, "{1}:" + chosen)).Should().BeTrue();

        game.Bob.ManaPool.Counts.Should().Be(Counts(chosen));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        original.IsTapped.Should().BeFalse();
        Mana(original).Select(Shown).Should().Equal(Printed(free, paid));
    }

    // CR 400.7: it returns as a new object, untapped, with its abilities once.
    [Fact]
    public async Task ReturnedFromExile_ItIsANewObjectWithItsAbilitiesOnce()
    {
        using var game = new TestGame();
        var prism = (Permanent)game.Place(game.Alice, "Mana Prism");
        game.AddMana(game.Alice, "C");
        (await Activate(game, game.Alice, prism, "{1}:{G}")).Should().BeTrue();

        game.Leave(prism, ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(prism, ZoneType.Exile, ZoneType.Battlefield, game.Alice);

        Mana(prism).Select(Shown).Should().Equal(Printed("{C}", AnyColor));
        prism.IsTapped.Should().BeFalse();
    }

    // CR 305.7: Blood Moon makes a filter land a Mountain, which loses the printed ability and taps for red.
    [Fact]
    public async Task UnderBloodMoon_TheFilterLandTapsForRedOnly_AndFiltersAfter()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Darkwater Catacombs");
        var own = Mana(land).Single();
        var moon = game.Enter(game.Alice, "Blood Moon");
        await game.ResolveAsync();
        game.AddMana(game.Alice, "C");

        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, own));
        game.Alice.ManaPool.Counts.Should().Be(Counts("{C}"), "the Mountain has lost its printed ability");
        land.IsTapped.Should().BeFalse();
        EffectiveManaAbilities.For(land, game.Services.Effects, game.Alice).Should().ContainSingle()
            .Which.ManaGenerated.ToBraceString().Should().Be("{R}");

        game.Leave(moon, ZoneType.Graveyard);
        await game.ResolveAsync();
        (await Activate(game, game.Alice, land, "{1}:{U}{B}")).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(Counts("{U}{B}"));
    }

    // Copies of the game pay from their own pools: a copy of a copy takes another colour, and neither parent moves.
    [Fact]
    public void ACopyOfTheGame_PaysFromItsOwnPool_AndTheParentIsUnchanged()
    {
        using var game = new TestGame();
        var prism = (Permanent)game.Place(game.Alice, "Mana Prism");
        game.AddMana(game.Alice, "C");

        var first = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var firstPrism = (Permanent)first.State.CardMap[prism.InstanceId];
        var second = SandboxGame.From(first.Game.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            first.Game.Services.Stack, first.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        var secondPrism = (Permanent)second.State.CardMap[firstPrism.InstanceId];

        using (second.Game.EnterScope())
        {
            Mana(secondPrism).Select(Shown).Should().Equal(Printed("{C}", AnyColor));
            // Activate pays the price and returns the mana for its caller to add.
            Ability(secondPrism, "{1}:{U}").Activate().ToBraceString().Should().Be("{U}");
            secondPrism.IsTapped.Should().BeTrue();
            secondPrism.Controller!.ManaPool.IsEmpty.Should().BeTrue("its own {C} paid");
        }
        using (first.Game.EnterScope())
        {
            firstPrism.IsTapped.Should().BeFalse();
            firstPrism.Controller!.ManaPool.Counts.Should().Be(Counts("{C}"));
            Ability(firstPrism, "{1}:{B}").Activate().ToBraceString().Should().Be("{B}");
            firstPrism.Controller!.ManaPool.IsEmpty.Should().BeTrue();
        }

        prism.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Counts.Should().Be(Counts("{C}"));
    }

    // The deck check at two and three seats, and a player's game, which refuses an unproved card, builds each one.
    [Fact]
    public void EveryWrittenCard_PassesTheDeckCheck_AndAPlayersGameBuildsIt()
    {
        var names = Cohort.Select(card => card.Name).ToArray();
        names.Should().HaveCount(13).And.OnlyHaveUniqueItems();
        CardPlayability.RefusedIn(names, EmbeddedCardRepository.Shared, seats: 2).Should().BeEmpty();
        CardPlayability.RefusedIn(names, EmbeddedCardRepository.Shared, seats: 3).Should().BeEmpty();

        using var game = new TestGame(carol: new(), playersGame: true);
        foreach (var name in names)
            ((Card)game.Place(game.Carol, name)).Definition.Should().NotBeNull(name);
    }

    // #6420's scale case: 100 mixed sources keep one ability for each output, and each is paid for one {1}.
    [Fact]
    public async Task AHundredMixedSources_EachTakeOneGeneric()
    {
        using var game = new TestGame();
        var sources = Enumerable.Range(0, 100)
            .Select(i => Cohort[i % Cohort.Length])
            .Select(card => (Card: (Permanent)game.Place(game.Alice, card.Name), card.Free, card.Paid))
            .ToList();
        sources.Sum(source => Mana(source.Card).Count).Should().Be(sources.Sum(s => Printed(s.Free, s.Paid).Length));

        var expected = 0;
        foreach (var (card, _, paid) in sources)
        {
            var output = paid.Split('|')[0];
            card.ClearSummoningSickness();
            game.AddMana(game.Alice, "C");
            var before = game.Alice.ManaPool.Total;
            (await Activate(game, game.Alice, card, "{1}:" + output)).Should().BeTrue();
            var made = output.Count(symbol => symbol == '{');
            expected += made;
            (game.Alice.ManaPool.Total - before).Should().Be(made - 1, card.Name);
        }

        game.Alice.ManaPool.Total.Should().Be(expected);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }
}
