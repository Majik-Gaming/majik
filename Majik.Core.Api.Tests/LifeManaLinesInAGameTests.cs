using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5776 (step 4 of #4074) — "{T}, Pay N life: Add …" on the deck-built card
/// (CR 119.4, 119.8, 605.1a, 602.2b): the five Deserts, the artifacts and
/// creatures that print the line, and the two restricted lines it lowers with
/// their spend sentence (CR 106.6).
/// </summary>
[OwnCardRows("paying life for mana: down to zero, when life cannot be lost, on copies and under another controller")]
public sealed class LifeManaLinesInAGameTests
{
    /// <summary>Name, colour, and the sacrifice abilities the card is built
    /// with.</summary>
    public static TheoryData<string, string, int> Deserts => new()
    {
        { "Ramunap Ruins", "R", 1 },
        { "Hashep Oasis", "G", 1 },
        { "Ipnu Rivulet", "U", 1 },
        { "Ifnir Deadlands", "B", 1 }, // built by its definition: regression guard
        { "Shefet Dunes", "W", 1 },    // built by its definition: regression guard
    };

    [Theory]
    [MemberData(nameof(Deserts))]
    [Validates("Ramunap Ruins", 1)]
    [Validates("Ramunap Ruins", 2)]
    [Validates("Hashep Oasis", 1)]
    [Validates("Hashep Oasis", 2)]
    [Validates("Ipnu Rivulet", 1)]
    [Validates("Ipnu Rivulet", 2)]
    [Validates("Ifnir Deadlands", 2)]
    [Validates("Shefet Dunes", 2)]
    public async Task ADesert_PaysOneLifeForItsColor_AndItsFreeLineCostsNone(string name, string color, int sacrifices)
    {
        using var game = new TestGame(carol: new());
        var paid = game.Record<LifePaidEvent>();
        var desert = (Permanent)game.Place(game.Alice, name);
        var other = (Permanent)game.Place(game.Alice, name);

        await Activate(game, game.Alice, desert, Paying(desert, color));

        AssertPaid(game, game.Alice, desert, life: 19, color);
        Assert.Equal((1, game.Alice), (Assert.Single(paid).Amount, paid[0].Player));

        var free = Assert.Single(other.Abilities.OfType<ManaAbility>(), a => a.ExtraCost is null);
        await Activate(game, game.Alice, other, free);
        Assert.Equal(19, game.Alice.LifeTotal);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse(color + "C")), game.Alice.ManaPool.Counts);

        // The sacrifice ability is untouched, and neither mana line is one of them.
        Assert.Equal(2, desert.Abilities.OfType<ManaAbility>().Count());
        Assert.Equal(sacrifices, desert.Abilities.OfType<ActivatedAbility>().Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Ramunap Ruins", 2)]
    [Validates("Ramunap Ruins", 3)]
    public async Task RamunapsSacrificeAbility_StillResolves_PaidByItsOwnLifeMana(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var mana = (Permanent)game.Place(game.Alice, "Ramunap Ruins");
        var damage = (Permanent)game.Place(game.Alice, "Ramunap Ruins");
        await Activate(game, game.Alice, mana, Paying(mana, "R"));
        game.AddMana(game.Alice, "RCC");

        game.Script(game.Alice).QueueChoice(_ => [damage]);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(damage.Abilities.OfType<ActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, damage.Zone);
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(20, opponent.LifeTotal));
        await game.ResolveAsync();

        Assert.Equal(19, game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(18, opponent.LifeTotal));
    }

    public static TheoryData<string, int, string> Permanents
    {
        get
        {
            var data = new TheoryData<string, int, string>();
            foreach (var (name, life, colors) in new[]
            {
                ("Staff of Compleation", 2, "WUBRG"),
                ("Myr Convert", 2, "WUBRG"),
                ("Vesper Ghoul", 1, "WUBRG"),
                ("Haunted Screen", 1, "GUR"),
                ("Blightsoil Druid", 1, "G"),
            })
                foreach (var color in colors) data.Add(name, life, color.ToString());
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Permanents))]
    [Validates("Staff of Compleation", 2)]
    [Validates("Myr Convert", 2)]
    [Validates("Vesper Ghoul", 1)]
    [Validates("Haunted Screen", 2)]
    [Validates("Blightsoil Druid", 1)]
    public async Task APermanent_PaysItsPrintedLifeForOneMana_AsAPayment_NotDamage(string name, int life, string color)
    {
        using var game = new TestGame(carol: new());
        var paid = game.Record<LifePaidEvent>();
        var card = (Permanent)game.Place(game.Alice, name);
        var ability = Paying(card, color);
        Assert.Equal((life, 0, true), (ability.ExtraCost!.Life, ability.ExtraCost.DamageToController, ability.TapsAsCost));

        await Activate(game, game.Alice, card, ability);

        AssertPaid(game, game.Alice, card, 20 - life, color);
        Assert.Equal(life, Assert.Single(paid).Amount);

        // Tapped, it pays nothing more.
        await Activate(game, game.Alice, card, ability);
        Assert.Equal(20 - life, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData("Ramunap Ruins", 1, "R")]
    [InlineData("Vesper Ghoul", 1, "B")]
    [InlineData("Staff of Compleation", 2, "B")]
    [InlineData("Myr Convert", 2, "G")]
    [Validates("Ramunap Ruins", 2)]
    [Validates("Vesper Ghoul", 1)]
    [Validates("Staff of Compleation", 2)]
    [Validates("Myr Convert", 2)]
    public async Task LifeIsPaidDownToZero_ThenThePlayerLoses(string name, int life, string color)
    {
        using var game = new TestGame(new(Life: life), carol: new());
        var card = (Permanent)game.Place(game.Alice, name);

        await Activate(game, game.Alice, card, Paying(card, color));

        Assert.Equal(0, game.Alice.LifeTotal); // CR 119.4
        Assert.True(card.IsTapped);
        game.CheckStateBasedActions(); // CR 704.5a
        Assert.True(game.Alice.HasLost);
    }

    [Theory]
    [InlineData("Ramunap Ruins", 0, "R")]
    [InlineData("Ifnir Deadlands", 0, "B")] // regression guard
    [InlineData("Vesper Ghoul", 0, "B")]
    [InlineData("Staff of Compleation", 1, "B")]
    [InlineData("Myr Convert", 1, "G")]
    [InlineData("Blightsoil Druid", 0, "G")]
    [Validates("Ramunap Ruins", 2)]
    [Validates("Vesper Ghoul", 1)]
    [Validates("Staff of Compleation", 2)]
    [Validates("Myr Convert", 2)]
    [Validates("Blightsoil Druid", 1)]
    public async Task WithTooLittleLife_TheActivationIsRefused_AndNothingIsCharged(string name, int life, string color)
    {
        using var game = new TestGame(carol: new());
        var card = (Permanent)game.Place(game.Alice, name);
        var ability = Paying(card, color);
        game.Alice.LoseLife(20 - life);

        Assert.False(ability.CanActivate());
        await Activate(game, game.Alice, card, ability);

        AssertNothingPaid(game.Alice, card, life);
    }

    [Fact]
    [Validates("Ramunap Ruins", 1)]
    [Validates("Ramunap Ruins", 2)]
    public void AtZeroLife_OnlyTheFreeLineCanBeActivated()
    {
        using var game = new TestGame(carol: new());
        var ruins = (Permanent)game.Place(game.Alice, "Ramunap Ruins");
        game.Alice.LoseLife(20);

        // CR 119.4 — 0 life can pay 0, and nothing more.
        Assert.False(Paying(ruins, "R").CanActivate());
        Assert.True(Assert.Single(ruins.Abilities.OfType<ManaAbility>(), a => a.ExtraCost is null).CanActivate());
    }

    [Theory]
    [InlineData("Ramunap Ruins", "R")]
    [InlineData("Staff of Compleation", "W")]
    [InlineData("Vesper Ghoul", "W")]
    [InlineData("Blightsoil Druid", "G")]
    [Validates("Ramunap Ruins", 2)]
    [Validates("Staff of Compleation", 2)]
    [Validates("Vesper Ghoul", 1)]
    [Validates("Blightsoil Druid", 1)]
    public async Task APlayerWhoCantLoseLife_CantPayIt(string name, string color)
    {
        using var game = new TestGame(carol: new());
        var card = (Permanent)game.Place(game.Alice, name);
        var ability = Paying(card, color);
        CantLoseLife(game, game.Alice);

        Assert.False(ability.CanActivate()); // CR 119.8
        await Activate(game, game.Alice, card, ability);

        AssertNothingPaid(game.Alice, card, 20);
    }

    [Theory]
    [InlineData("Ramunap Ruins", 1, "R")]
    [InlineData("Ifnir Deadlands", 1, "B")]
    [InlineData("Shefet Dunes", 1, "W")] // regression guard
    [InlineData("Staff of Compleation", 2, "G")]
    [InlineData("Vesper Ghoul", 1, "U")]
    [InlineData("Myr Convert", 2, "R")]
    [InlineData("Blightsoil Druid", 1, "G")]
    [InlineData("Haunted Screen", 1, "U")]
    [InlineData("Hashep Oasis", 1, "G")]
    [InlineData("Ipnu Rivulet", 1, "U")]
    [Validates("Ramunap Ruins", 2)]
    [Validates("Ifnir Deadlands", 2)]
    [Validates("Shefet Dunes", 2)]
    [Validates("Staff of Compleation", 2)]
    [Validates("Vesper Ghoul", 1)]
    [Validates("Myr Convert", 2)]
    [Validates("Blightsoil Druid", 1)]
    [Validates("Haunted Screen", 2)]
    [Validates("Hashep Oasis", 2)]
    [Validates("Ipnu Rivulet", 2)]
    public async Task AfterAControlChange_AtFourSeats_TheNewControllerPays(string name, int life, string color)
    {
        using var game = new TestGame(carol: new(Deck: ["Mountain"]), dave: new());
        var card = (Permanent)game.Place(game.Bob, name);
        var ability = Paying(card, color);
        card.ChangeController(game.Carol);
        // The old controller's own life is not what pays (CR 119.4, 119.8).
        CantLoseLife(game, game.Bob);
        await game.RunTurnAsync(game.Carol, 3);
        game.SetTurn(game.Carol, turn: 3);
        var before = game.Players.Select(p => p.LifeTotal).ToArray();

        await Activate(game, game.Bob, card, ability);
        Assert.False(card.IsTapped);
        await Activate(game, game.Carol, card, ability);

        Assert.Same(game.Carol, ability.Controller);
        before[2] -= life;
        Assert.Equal(before, game.Players.Select(p => p.LifeTotal));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse(color)), game.Carol.ManaPool.Counts);
        Assert.All(new[] { game.Alice, game.Bob, game.Players[3] }, p => Assert.True(p.ManaPool.IsEmpty));
        Assert.True(card.IsTapped);
    }

    [Theory]
    [InlineData("Vesper Ghoul", 1)]
    [InlineData("Myr Convert", 2)]
    [InlineData("Blightsoil Druid", 1)]
    [Validates("Vesper Ghoul", 1)]
    [Validates("Myr Convert", 2)]
    [Validates("Blightsoil Druid", 1)]
    public async Task ACreature_CannotPayUntilItCanTap(string name, int life)
    {
        using var game = new TestGame(new(Deck: ["Mountain"]), carol: new());
        var card = (Permanent)await game.EnterAsync(game.Alice, name);
        var ability = Paying(card, "G");

        await Activate(game, game.Alice, card, ability); // CR 302.6
        AssertNothingPaid(game.Alice, card, 20);

        await game.RunTurnAsync(game.Alice, 3);
        game.SetTurn(game.Alice, turn: 3);
        await Activate(game, game.Alice, card, ability);
        AssertPaid(game, game.Alice, card, 20 - life, "G");
    }

    [Theory]
    [InlineData("Sculpting Steel", "Staff of Compleation", 2)]
    [InlineData("Clone", "Vesper Ghoul", 1)]
    [InlineData("Clone", "Blightsoil Druid", 1)]
    [InlineData("Sculpting Steel", "Myr Convert", 2)]
    [InlineData("Sculpting Steel", "Haunted Screen", 1)]
    [Validates("Staff of Compleation", 2)]
    [Validates("Vesper Ghoul", 1)]
    [Validates("Blightsoil Druid", 1)]
    [Validates("Myr Convert", 2)]
    [Validates("Haunted Screen", 2)]
    public async Task ACopyThatEnters_PaysItsControllersLife(string copier, string original, int life)
    {
        using var game = new TestGame(new(Deck: ["Mountain"]), carol: new());
        var donor = (Permanent)game.Place(game.Bob, original);
        game.Script(game.Alice).QueueFromPile(donor);
        var copy = (Permanent)await game.EnterAsync(game.Alice, copier);
        await game.ResolveAsync();
        Assert.Equal(original, copy.GetEffectiveName());
        await game.RunTurnAsync(game.Alice, 3);
        game.SetTurn(game.Alice, turn: 3);
        var color = original == "Haunted Screen" ? "R" : "G";

        await Activate(game, game.Alice, copy, Paying(copy, color));

        Assert.Equal((20 - life, 20), (game.Alice.LifeTotal, game.Bob.LifeTotal));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse(color)), game.Alice.ManaPool.Counts);
        Assert.Equal((true, false), (copy.IsTapped, donor.IsTapped));
        Assert.True(game.Bob.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData("Ramunap Ruins", "R")]
    [InlineData("Hashep Oasis", "G")]
    [InlineData("Ipnu Rivulet", "U")]
    [Validates("Ramunap Ruins", 2)]
    [Validates("Hashep Oasis", 2)]
    [Validates("Ipnu Rivulet", 2)]
    public async Task APermanentThatBecomesACopy_HasTheAbilityAsItsOwn(string original, string color)
    {
        using var game = new TestGame(carol: new());
        var donor = (Permanent)game.Place(game.Bob, original);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, bears, donor, expiresAtEndOfTurn: true);
        var ability = Paying(bears, color);
        Assert.Same(bears, ability.Source);

        await Activate(game, game.Alice, bears, ability);

        Assert.Equal((19, 20), (game.Alice.LifeTotal, game.Bob.LifeTotal));
        Assert.Equal((true, false), (bears.IsTapped, donor.IsTapped));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse(color)), game.Alice.ManaPool.Counts);
    }

    [Theory]
    [InlineData("Ramunap Ruins", "Goblin Guide", true, 19)]     // {R}: a life pays for it.
    [InlineData("Ramunap Ruins", "Sol Ring", true, 20)]         // {1}: {C} is free. // regression guard
    [InlineData("Vesper Ghoul", "Llanowar Elves", true, 19)]
    [InlineData("Staff of Compleation", "Llanowar Elves", true, 18)]
    [Validates("Ramunap Ruins", 2)]
    [Validates("Vesper Ghoul", 1)]
    [Validates("Staff of Compleation", 2)]
    public async Task PayingForASpell_ChargesLifeOnlyWhenItsManaIsNeeded(string source, string spell, bool cast, int life)
    {
        using var game = new TestGame();
        game.Place(game.Alice, source);
        var card = game.Place(game.Alice, spell, ZoneType.Hand);

        Assert.Equal(cast, await game.CastAsync(game.Alice, card));

        Assert.Equal(ZoneType.Stack, card.Zone);
        Assert.Equal(life, game.Alice.LifeTotal);
    }

    // Regression guard: passes without this change.
    [Theory]
    [InlineData("Ramunap Ruins", "Goblin Guide", 0)]
    [InlineData("Staff of Compleation", "Llanowar Elves", 1)]
    [Validates("Ramunap Ruins", 2)]
    [Validates("Staff of Compleation", 2)]
    public async Task ASpellThatNeedsLifeThePlayerLacks_IsNotCast(string source, string spell, int life)
    {
        using var game = new TestGame();
        var permanent = (Permanent)game.Place(game.Alice, source);
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        game.Alice.LoseLife(20 - life);

        Assert.False(await game.CastAsync(game.Alice, card));

        Assert.Equal(ZoneType.Hand, card.Zone);
        AssertNothingPaid(game.Alice, permanent, life);
    }

    [Fact]
    [Validates("Gnarlroot Trapper", 1)]
    public async Task GnarlrootsMana_CastsAnElfCreature_AndNothingElse()
    {
        using var game = new TestGame(carol: new());
        var trapper = (Permanent)game.Place(game.Alice, "Gnarlroot Trapper");
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var elves = game.Place(game.Alice, "Llanowar Elves", ZoneType.Hand);

        await Activate(game, game.Alice, trapper, Paying(trapper, "G"));
        Assert.Equal(19, game.Alice.LifeTotal);

        Assert.False(await game.CastAsync(game.Alice, growth, bears)); // CR 106.6
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("G")), game.Alice.ManaPool.Counts);
        Assert.True(await game.CastAsync(game.Alice, elves));
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData("control")]
    [InlineData("copy")]
    [InlineData("too little life")]
    [Validates("Gnarlroot Trapper", 1)]
    public async Task GnarlrootsManaAbility_FollowsItsController_AndItsCopy(string edge)
    {
        using var game = new TestGame(new(Deck: ["Mountain"]), new(Deck: ["Mountain"]), carol: new());
        var trapper = (Permanent)game.Place(game.Bob, "Gnarlroot Trapper");
        var payer = game.Alice;
        if (edge == "control") trapper.ChangeController(game.Alice);
        else if (edge == "copy")
        {
            game.Script(game.Alice).QueueFromPile(trapper);
            trapper = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        }
        else payer = game.Bob;
        await game.RunTurnAsync(payer, 3);
        game.SetTurn(payer, turn: 3);
        if (edge == "too little life") payer.LoseLife(20);
        var life = payer.LifeTotal;
        var elves = game.Place(payer, "Llanowar Elves", ZoneType.Hand);

        await Activate(game, payer, trapper, Paying(trapper, "G"));

        if (edge == "too little life")
        {
            AssertNothingPaid(payer, trapper, life);
            return;
        }
        Assert.Equal(life - 1, payer.LifeTotal);
        Assert.True(await game.CastAsync(payer, elves));
    }

    [Fact]
    [Validates("Untaidake, the Cloud Keeper", 2)]
    public async Task UntaidakesTwoColorless_CastLegendarySpellsOnly_WithNoRider()
    {
        using var game = new TestGame(carol: new());
        var keeper = (Permanent)game.Place(game.Alice, "Untaidake, the Cloud Keeper");
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);
        var heart = game.Place(game.Alice, "Heart of Kiran", ZoneType.Hand); // legendary, {2}
        var ability = Assert.Single(keeper.Abilities.OfType<ManaAbility>());
        Assert.Null(ability.Rider);

        await Activate(game, game.Alice, keeper, ability);

        Assert.Equal((18, true), (game.Alice.LifeTotal, keeper.IsTapped));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("CC")), game.Alice.ManaPool.Counts);
        Assert.False(await game.CastAsync(game.Alice, stone)); // CR 106.6
        Assert.True(await game.CastAsync(game.Alice, heart));
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData("control", 2, true)]
    [InlineData("too little life", 1, false)] // regression guard
    [InlineData("copy", 2, true)]
    [Validates("Untaidake, the Cloud Keeper", 2)]
    public async Task Untaidake_FollowsItsController_AndItsCopy(string edge, int life, bool pays)
    {
        using var game = new TestGame(carol: new());
        var keeper = (Permanent)game.Place(game.Bob, "Untaidake, the Cloud Keeper");
        if (edge == "control") keeper.ChangeController(game.Alice);
        else
        {
            var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            CopyEffects.RegisterCopy(game.Services.Effects, bears, keeper, expiresAtEndOfTurn: true);
            keeper = bears;
        }
        game.Alice.LoseLife(20 - life);

        await Activate(game, game.Alice, keeper, Assert.Single(keeper.Abilities.OfType<ManaAbility>()));

        Assert.Equal(pays ? life - 2 : life, game.Alice.LifeTotal);
        Assert.Equal(pays ? ManaCounts.Of(ManaCost.Parse("CC")) : ManaCounts.Of(ManaCost.Zero), game.Alice.ManaPool.Counts);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Fact]
    [Validates("Ramunap Ruins", 2)]
    public void AForkPaysWithItsOwnLife_AndLeavesTheLiveGameAlone()
    {
        using var game = new TestGame(carol: new());
        var ruins = (Permanent)game.Place(game.Alice, "Ramunap Ruins");

        var fork = GameStateCloner.Clone(game.Players);
        var forked = (Permanent)fork.CardMap[ruins.InstanceId];
        var forkedAlice = fork.PlayerFor(game.Alice);
        using (forkedAlice.Game!.EnterScope())
            Paying(forked, "R").Activate();

        Assert.Equal((19, true), (forkedAlice.LifeTotal, forked.IsTapped));
        Assert.Equal((20, false), (game.Alice.LifeTotal, ruins.IsTapped));
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    // ── Cabal Coffers (built by its definition before this step: regression
    // guards, claiming no line while #5026 is open) ──

    // Regression guard: passes without this change.
    [Theory]
    [InlineData(3, "BBB")]
    [InlineData(1, "B")]
    [InlineData(0, "")]
    public async Task Coffers_SpendsTwo_ForOneBlackPerSwamp(int swamps, string mana)
    {
        using var game = new TestGame(carol: new());
        var coffers = (Permanent)game.Place(game.Alice, "Cabal Coffers");
        for (var i = 0; i < swamps; i++) game.Place(game.Alice, "Swamp");
        game.Place(game.Bob, "Swamp");
        game.AddMana(game.Alice, "CC");
        var ability = Assert.Single(coffers.Abilities.OfType<ManaAbility>());
        var expected = swamps == 0 ? ManaCost.Zero : ManaCost.Parse(mana);

        // Reading what it would make pays and taps nothing (CR 605.2).
        Assert.Equal(expected, ability.ManaGenerated);
        Assert.Equal((false, ManaCounts.Of(ManaCost.Parse("CC"))), (coffers.IsTapped, game.Alice.ManaPool.Counts));

        await Activate(game, game.Alice, coffers, ability);

        Assert.True(coffers.IsTapped);
        Assert.Equal(ManaCounts.Of(expected), game.Alice.ManaPool.Counts);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    // Regression guard: passes without this change.
    [Theory]
    [InlineData("one floating")]
    [InlineData("copy")]
    public Task Coffers_RefusesAShortPayment_AndItsCopyCountsItsControllersSwamps(string edge) =>
        CoffersPays(edge);

    // CR 109.5, 605.3 — #5936: the new controller checks and pays with their own pool.
    [Fact]
    public Task Coffers_AfterAControlChange_SpendsItsNewControllersMana() => CoffersPays("control");

    private static async Task CoffersPays(string edge)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var coffers = (Permanent)game.Place(game.Bob, "Cabal Coffers");
        foreach (var _ in Enumerable.Range(0, 3)) game.Place(game.Bob, "Swamp");
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Swamp");
        if (edge == "control") coffers.ChangeController(game.Alice);
        else if (edge == "copy")
        {
            var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            CopyEffects.RegisterCopy(game.Services.Effects, bears, coffers, expiresAtEndOfTurn: true);
            coffers = bears;
        }
        var player = edge == "one floating" ? game.Bob : game.Alice;
        game.AddMana(player, edge == "one floating" ? "C" : "CC");

        await Activate(game, player, coffers, Assert.Single(coffers.Abilities.OfType<ManaAbility>()));

        Assert.Equal(ManaCounts.Of(ManaCost.Parse(edge == "one floating" ? "C" : "BB")), player.ManaPool.Counts);
        Assert.Equal(edge != "one floating", coffers.IsTapped);
    }

    private static ManaAbility Paying(Permanent card, string color) =>
        Assert.Single(card.Abilities.OfType<ManaAbility>(),
            a => a.ExtraCost is { Life: > 0 } && a.ManaGenerated == ManaCost.Parse(color));

    private static Task<bool> Activate(TestGame game, Player player, Permanent source, ManaAbility ability) =>
        game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, ability));

    private static void CantLoseLife(TestGame game, Player player) =>
        game.Services.Replacements.Register<LifeLossIntent>(new LambdaReplacement<LifeLossIntent>(
            (loss, _) => ReferenceEquals(loss.Target, player), (_, _) => null, prohibition: true));

    private static void AssertPaid(TestGame game, Player player, Permanent card, int life, string color)
    {
        Assert.Equal(life, player.LifeTotal);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse(color)), player.ManaPool.Counts);
        Assert.True(card.IsTapped);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Empty(game.Services.Stack.GetAll()); // CR 605.3b — no response window
        Assert.All(game.Players.Where(p => p != player), p => Assert.Equal((20, true), (p.LifeTotal, p.ManaPool.IsEmpty)));
    }

    private static void AssertNothingPaid(Player player, Permanent card, int life)
    {
        Assert.Equal(life, player.LifeTotal);
        Assert.False(card.IsTapped);
        Assert.True(player.ManaPool.IsEmpty);
    }
}
