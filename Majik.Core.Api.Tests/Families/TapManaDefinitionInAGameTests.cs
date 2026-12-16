using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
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
/// #5894 — the generated "{T}: Add [mana]." cards in real games: each output is one mana ability of the card (CR 605.1a,
/// 106.1), a bundle is made whole and a choice one colour at a time, at the cases where the card is not where it was
/// built: taken (CR 108.3, 602.2), copied (CR 707.2), a new object (CR 400.7), stripped of its text (CR 305.7), in a
/// copy of the game, and at three seats as a player leaves (CR 800.4a). Per card, the family's line games play each
/// printed choice, the tap and summoning sickness.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TapManaDefinitionInAGameTests
{
    private static List<ManaAbility> Mana(ICard card) => card.Abilities.OfType<ManaAbility>().ToList();

    private static string[] Outputs(ICard card) => [.. Mana(card).Select(a => a.ManaGenerated.ToBraceString())];

    private static Task<bool> Tap(TestGame game, Player player, ICard card, string mana) =>
        game.ActAsync(player, new PriorityAction.ActivateManaAbility(card,
            Mana(card).Single(a => a.ManaGenerated.ToBraceString() == mana)));

    private static ManaCounts Counts(string mana) => ManaCounts.Of(ManaCost.Parse(mana));

    [Theory]
    [InlineData("Ancient Den", "{W}")]
    [InlineData("Great Furnace", "{R}")]
    [InlineData("Seat of the Synod", "{U}")]
    [InlineData("Tree of Tales", "{G}")]
    [InlineData("Vault of Whispers", "{B}")]
    [InlineData("Mox Emerald", "{G}")]
    [InlineData("Mox Jet", "{B}")]
    [InlineData("Mox Pearl", "{W}")]
    [InlineData("Mox Ruby", "{R}")]
    [InlineData("Mox Sapphire", "{U}")]
    [InlineData("Gumato", "{G}{G}{G}")]
    [InlineData("Nantuko Elder", "{C}{G}")]
    [InlineData("Thran Dynamo", "{C}{C}{C}")]
    [InlineData("Sisay's Ring", "{C}{C}")]
    [InlineData("Urborg Elf", "{B}|{G}|{U}")]
    [InlineData("Bloodstone Cameo", "{B}|{R}")]
    [InlineData("Lotus Guardian", "{W}|{U}|{B}|{R}|{G}")]
    [InlineData("Xenobotanist", "{W}|{U}|{B}|{R}|{G}")]
    public async Task TheGeneratedCard_HasExactlyItsPrintedOutputs_AndOneTapAddsOneOfThem(string name, string outputs)
    {
        var expected = outputs.Split('|');
        foreach (var chosen in expected)
        {
            using var game = new TestGame();
            var card = (Permanent)game.Place(game.Alice, name);
            ((Card)card).Definition.Should().NotBeNull($"{name} is built from its definition");
            Outputs(card).Should().Equal(expected, $"{name} has one ability for each printed output, once");
            card.ClearSummoningSickness();

            (await Tap(game, game.Alice, card, chosen)).Should().BeTrue();

            game.Alice.ManaPool.Counts.Should().Be(Counts(chosen));
            game.Bob.ManaPool.IsEmpty.Should().BeTrue();
            card.IsTapped.Should().BeTrue("{T} is the cost");
            game.Services.Stack.IsEmpty.Should().BeTrue("a mana ability does not use the stack (CR 605.3b)");
            foreach (var again in Mana(card))
                await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, again));
            game.Alice.ManaPool.Counts.Should().Be(Counts(chosen), "a tapped permanent pays {T} no more");
        }
    }

    [Fact]
    public async Task ACreatureThatJustArrived_CannotPayTheTapCost()
    {
        using var game = new TestGame();
        var elf = (Permanent)game.Enter(game.Alice, "Urborg Elf");
        await game.ResolveAsync();

        await Tap(game, game.Alice, elf, "{B}");

        game.Alice.ManaPool.IsEmpty.Should().BeTrue("CR 302.6");
        elf.IsTapped.Should().BeFalse();
    }

    // CR 601.2g, 605.3, 614.1a: pay during casting, then replace just the colored part of a single activation.
    [Fact]
    public async Task FalseDawn_PaidByTwoGeneratedSources_ReplacesOnlyTheGreenOfNantukoElder()
    {
        static LiveTable Position() => LiveTable.Create(new(Battlefield: ["Ancient Den", "Mox Sapphire", "Nantuko Elder"],
            Hand: ["False Dawn"]), new());
        var table = Position();
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var den = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Ancient Den");
        var mox = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Mox Sapphire");
        var elder = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Nantuko Elder");
        var dawn = table.In(table.Alice, ZoneType.Hand, "False Dawn");
        table.ManaAnswer = _ => new ChooseManaCommand([den.InstanceId, mox.InstanceId]);
        GameSnapshot? saved = null;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(dawn), () =>
        {
            dawn.Zone.Should().Be(ZoneType.Graveyard);
            den.IsTapped.Should().BeTrue();
            mox.IsTapped.Should().BeTrue();
            elder.IsTapped.Should().BeFalse();
            table.Alice.ManaPool.IsEmpty.Should().BeTrue();
            return new ActivateManaAbilityCommand(elder.InstanceId, "G");
        }, () =>
        {
            elder.IsTapped.Should().BeTrue();
            table.Alice.ManaPool.Counts.Should().Be(Counts("{C}{W}"));
            facade.LiveStack.Count.Should().Be(0);
            saved = facade.SaveSnapshot();
            return null;
        }));

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        replay.Alice.ManaPool.Counts.Should().Be(Counts("{C}{W}"));
        replay.GetState().Players[0].Battlefield.Cards.Where(c => c.Tapped).Select(c => c.Name)
            .Should().BeEquivalentTo("Ancient Den", "Mox Sapphire", "Nantuko Elder");
        replay.LiveStack.Count.Should().Be(0);
    }

    // CR 602.2, 108.3, 800.4a: the taken Guardian gives its mana to the player who controls it, and goes home when that
    // player leaves a game of three.
    [Fact]
    public async Task ATakenSource_PaysItsControllerOnly_AndItsOwnerAgainWhenThatPlayerLeaves()
    {
        using var game = new TestGame(carol: new());
        var guardian = (Permanent)game.Place(game.Alice, "Lotus Guardian");
        game.Services.Effects.Register(ControlEffects.Gain(guardian, game.Carol));
        guardian.Controller.Should().BeSameAs(game.Carol);

        await Tap(game, game.Alice, guardian, "{U}");
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("the owner does not control it");
        guardian.IsTapped.Should().BeFalse();

        game.SetTurn(game.Carol);
        await Tap(game, game.Carol, guardian, "{U}");
        guardian.IsTapped.Should().BeFalse("control just changed (CR 302.6)");
        guardian.ClearSummoningSickness();
        (await Tap(game, game.Carol, guardian, "{U}")).Should().BeTrue();
        game.Carol.ManaPool.Counts.Should().Be(Counts("{U}"));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();

        var concession = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Carol);
        guardian.Zone.Should().Be(ZoneType.Battlefield);
        guardian.Controller.Should().BeSameAs(game.Alice);
        Mana(guardian).Should().OnlyContain(a => a.Controller == game.Alice);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    // CR 707.2: the copy has the printed mana abilities, each once, and pays its own controller.
    [Theory]
    [InlineData("Urborg Elf", "{B}|{G}|{U}")]
    [InlineData("Gumato", "{G}{G}{G}")]
    public async Task ACopy_HasTheSameOutputsOnce_AndPaysItsController(string name, string outputs)
    {
        var expected = outputs.Split('|');
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, name);
        game.Script(game.Bob).QueueFromPile(original);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        await game.ResolveAsync();

        game.Services.Effects.Compute(clone).Name.Should().Be(name);
        Outputs(clone).Should().Equal(expected);
        clone.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        (await Tap(game, game.Bob, clone, expected[0])).Should().BeTrue();

        game.Bob.ManaPool.Counts.Should().Be(Counts(expected[0]));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        original.IsTapped.Should().BeFalse();
        Outputs(original).Should().Equal(expected);
    }

    // CR 400.7: it returns as a new object, untapped, summoning sick, with its abilities once.
    [Fact]
    public async Task ReturnedFromExile_ItIsANewObjectWithItsAbilitiesOnce()
    {
        using var game = new TestGame();
        var elf = (Permanent)game.Place(game.Alice, "Fyndhorn Elves");
        (await Tap(game, game.Alice, elf, "{G}")).Should().BeTrue();

        game.Leave(elf, ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(elf, ZoneType.Exile, ZoneType.Battlefield, game.Alice);

        Outputs(elf).Should().Equal("{G}");
        elf.IsTapped.Should().BeFalse();
        await Tap(game, game.Alice, elf, "{G}");
        elf.IsTapped.Should().BeFalse("it came back this turn (CR 302.6)");
    }

    // CR 305.7: Blood Moon makes a nonbasic artifact land a Mountain, which loses its printed ability and taps for red.
    [Theory]
    [InlineData("Ancient Den", "{W}")]
    [InlineData("Seat of the Synod", "{U}")]
    public async Task UnderBloodMoon_TheArtifactLandTapsForRedOnly_AndForItsOwnManaAfter(string name, string printed)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, name);
        var own = Mana(land).Single();
        var moon = game.Enter(game.Alice, "Blood Moon");
        await game.ResolveAsync();

        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, own));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("the Mountain has lost its printed ability");
        land.IsTapped.Should().BeFalse();
        EffectiveManaAbilities.For(land, game.Services.Effects, game.Alice).Should().ContainSingle()
            .Which.ManaGenerated.ToBraceString().Should().Be("{R}");

        game.Leave(moon, ZoneType.Graveyard);
        await game.ResolveAsync();
        (await Tap(game, game.Alice, land, printed)).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(Counts(printed));
    }

    // Copies of the game take their own choices: a fork of a fork taps another output, and neither parent moves.
    [Fact]
    public void ACopyOfTheGame_TapsItsOwnSource_AndTheParentIsUnchanged()
    {
        using var game = new TestGame();
        var elf = (Permanent)game.Place(game.Alice, "Urborg Elf");
        elf.ClearSummoningSickness();

        var first = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var firstElf = (Permanent)first.State.CardMap[elf.InstanceId];
        var second = SandboxGame.From(first.Game.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            first.Game.Services.Stack, first.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        var secondElf = (Permanent)second.State.CardMap[firstElf.InstanceId];

        using (second.Game.EnterScope())
        {
            Outputs(secondElf).Should().Equal("{B}", "{G}", "{U}");
            Mana(secondElf).Single(a => a.ManaGenerated.ToBraceString() == "{U}").Activate();
            secondElf.IsTapped.Should().BeTrue();
        }
        using (first.Game.EnterScope())
        {
            firstElf.IsTapped.Should().BeFalse();
            Mana(firstElf).Single(a => a.ManaGenerated.ToBraceString() == "{B}").Activate();
            firstElf.IsTapped.Should().BeTrue();
        }

        elf.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        Outputs(elf).Should().Equal("{B}", "{G}", "{U}");
    }

    /// <summary>The 31 cards #5894 wrote, all of them.</summary>
    private static readonly string[] Cohort =
    [
        "Ancient Den", "Bloodstone Cameo", "Drake-Skull Cameo", "Fyndhorn Elves", "Great Furnace", "Gumato",
        "Llanowar Dead", "Lotus Guardian", "Manakin", "Mox Emerald", "Mox Jet", "Mox Pearl", "Mox Ruby",
        "Mox Sapphire", "Nantuko Elder", "Princess Lucrezia", "Riven Turnbull", "Seashell Cameo",
        "Seat of the Synod", "Sisay's Ring", "Sisters of the Flame", "Skyshroud Troopers", "Sunastian Falconer",
        "Thran Dynamo", "Tigereye Cameo", "Tree of Tales", "Troll-Horn Cameo", "Urborg Elf", "Vault of Whispers",
        "Wirewood Elf", "Xenobotanist",
    ];

    // The deck check at two and three seats, and a player's game, which refuses an unproved card, builds each one.
    [Fact]
    public void EveryWrittenCard_PassesTheDeckCheck_AndAPlayersGameBuildsIt()
    {
        Cohort.Should().HaveCount(31).And.OnlyHaveUniqueItems();
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 2).Should().BeEmpty();
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 3).Should().BeEmpty();

        using var game = new TestGame(carol: new(), playersGame: true);
        foreach (var name in Cohort)
            ((Card)game.Place(game.Carol, name)).Definition.Should().NotBeNull(name);
    }

    // #5894's scale case: 100 sources of five alternatives are 500 abilities, one each, and no stack entry.
    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public async Task ManySources_HaveOneAbilityForEachOutput_AndNothingUsesTheStack(int sources)
    {
        using var game = new TestGame();
        var guardians = Enumerable.Range(0, sources)
            .Select(_ => (Permanent)game.Place(game.Alice, "Lotus Guardian")).ToList();
        guardians.ForEach(g => g.ClearSummoningSickness());

        guardians.Sum(g => Mana(g).Count).Should().Be(5 * sources);
        foreach (var guardian in guardians)
            (await Tap(game, game.Alice, guardian, "{R}")).Should().BeTrue();

        game.Alice.ManaPool.Total.Should().Be(sources);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }
}
