using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"A Klingon or Warrior", "a creature or planeswalker", "a nontoken Elf or Berserker": the two nouns of an entry or
/// death event, on the cards that are defined with them (CR 603.2, 603.6a, 603.10a, 702.73a, 205.3).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TwoNounTriggersInAGameTests(ITestOutputHelper output)
{
    private const string Healer = "Indelicate Healer"; // itself or another Klingon or Warrior: your creatures gain lifelink
    private const string Liliana = "Liliana the Faultless"; // another creature or planeswalker: you gain 1 life
    private const string Avenger = "Skemfar Avenger"; // another nontoken Elf or Berserker dies: you draw and lose 1
    private const string Klingon = "Warship Flight Crew"; // a Klingon Pilot
    private const string Warrior = "Elvish Warrior"; // an Elf Warrior
    private const string KlingonWarrior = "Defense Force Aggressor";
    private const string Changeling = "Woodland Changeling";
    private const string Elf = "Llanowar Elves";
    private const string Berserker = "Raging Goblin"; // a Goblin Berserker
    private const string Bear = "Grizzly Bears";

    private static TestGame Seats(int seats = 2) => new(
        bob: new(), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);

    private static Permanent Put(TestGame game, Player owner, string name) => (Permanent)game.Place(owner, name);

    private static Permanent Enter(TestGame game, Player by, string name) => (Permanent)game.Enter(by, name);

    private static int Waiting(TestGame game) => game.Services.Triggers.PendingCount;

    private static bool Lifelinks(Permanent creature) => CombatAbilities.HasKeyword(creature, "Lifelink");

    private static Permanent Token(TestGame game, Permanent original, Player by)
    {
        using var scope = game.Game.EnterScope();
        return TokenFactory.CreateCopies(original, by, 1, game.Services.Zones).Single();
    }

    private static void Die(TestGame game, params Permanent[] dying)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. dying.Select(card => new ZoneMove(card, ZoneType.Graveyard, card.Owner!))]);
    }

    private static void Library(TestGame game, Player owner, int cards = 6)
    {
        for (var i = 0; i < cards; i++) game.Place(owner, Bear, ZoneType.Library);
    }

    // The whole card at two and four seats: its own entry, each way of being one of the two nouns, and no other.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HealerAnswersItselfAKlingonAWarriorAndAChangeling(int seats)
    {
        using var game = Seats(seats);
        var healer = Enter(game, game.Alice, Healer);
        Waiting(game).Should().Be(1, "its own entry");
        await game.ResolveAsync();
        Lifelinks(healer).Should().BeTrue();

        foreach (var name in new[] { Klingon, Warrior, KlingonWarrior, Changeling })
        {
            var entrant = Enter(game, game.Alice, name);
            Waiting(game).Should().Be(1, $"{name} fires it once");
            await game.ResolveAsync();
            Lifelinks(entrant).Should().BeTrue(name);
        }

        Token(game, Put(game, game.Bob, Warrior), game.Alice);
        Waiting(game).Should().Be(1, "a Warrior token");
        await game.ResolveAsync();

        Enter(game, game.Alice, Bear);
        Enter(game, game.Bob, KlingonWarrior);
        Enter(game, game.Players[seats - 1], Warrior);
        Waiting(game).Should().Be(0, "neither noun, or not yours");
    }

    // CR 611.2c: the creatures that gain lifelink are those there as the ability resolves; CR 514.2: until the turn ends.
    [Fact]
    public async Task TheHealersLifelinkIsFixedAsItResolves()
    {
        using var game = Seats();
        var healer = Put(game, game.Alice, Healer);
        var theirs = Put(game, game.Bob, Bear);
        Enter(game, game.Alice, Warrior);
        await game.ResolveAsync();
        var later = Enter(game, game.Alice, Bear);
        (Lifelinks(healer), Lifelinks(later), Lifelinks(theirs)).Should().Be((true, false, false));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LilianaGainsLifeForACreatureOrAPlaneswalkerAndGivesHexproof(int seats)
    {
        using var game = Seats(seats);
        var liliana = Put(game, game.Alice, Liliana);
        var bear = Enter(game, game.Alice, Bear);
        Waiting(game).Should().Be(1);
        await game.ResolveAsync();
        Enter(game, game.Alice, "Jace Beleren");
        Waiting(game).Should().Be(1, "a planeswalker");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);

        Enter(game, game.Alice, "Sol Ring");
        Enter(game, game.Bob, Bear);
        Waiting(game).Should().Be(0, "neither type, or not yours");

        game.SetTurn(game.Alice);
        Library(game, game.Alice);
        game.Place(game.Alice, Bear, ZoneType.Hand);
        game.AddMana(game.Alice, "{1}");
        liliana.HasSummoningSickness = false;
        (await game.ActivateAsync(game.Alice, liliana.Abilities.OfType<IActivatedAbility>().Single(), bear)).Should().BeTrue();
        await game.ResolveAsync();
        (CombatAbilities.HasKeyword(bear, "Hexproof"), CombatAbilities.HasKeyword(liliana, "Hexproof")).Should().Be((true, false));
    }

    // CR 603.2: one filter and one firing for what is both of the two types. On its controller's turn this planeswalker is a
    // creature as it enters with its loyalty (CR 603.6d).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatIsACreatureAndAPlaneswalkerEntersOnce(bool herTurn)
    {
        using var game = Seats();
        game.SetTurn(herTurn ? game.Alice : game.Bob);
        Put(game, game.Alice, Liliana);
        var kaito = Enter(game, game.Alice, "Kaito, Bane of Nightmares");
        (CurrentCharacteristics.HasType(kaito, CardType.Creature), CurrentCharacteristics.HasType(kaito, CardType.Planeswalker)).Should().Be((herTurn, true));
        Waiting(game).Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AvengerDrawsForANontokenElfOrBerserkerThatDies(int seats)
    {
        using var game = Seats(seats);
        Library(game, game.Alice);
        var avenger = Put(game, game.Alice, Avenger);
        var elf = Put(game, game.Alice, Elf);
        var token = Token(game, elf, game.Alice);
        var berserker = Put(game, game.Alice, Berserker);
        var bear = Put(game, game.Alice, Bear);
        var theirs = Put(game, game.Bob, Elf);

        Die(game, token, bear, theirs);
        Waiting(game).Should().Be(0, "a token, neither noun, or not yours");
        Die(game, elf);
        Die(game, berserker);
        Waiting(game).Should().Be(2);
        await game.ResolveAsync();
        (game.Alice.LifeTotal, game.Alice.Zones.Hand.GetCards().Count()).Should().Be((18, 2));

        Die(game, avenger);
        Waiting(game).Should().Be(0, "another is not itself");
    }

    // CR 603.10a, 613.1d: the types are those the creature last had on the battlefield, given or lost by an effect.
    [Theory]
    [InlineData(Bear, false, 0)]
    [InlineData(Bear, true, 1)]
    [InlineData(Changeling, false, 1)]
    [InlineData(Elf, false, 1)]
    [InlineData(Elf, true, 0)]
    public void TheTypesAreThoseItLastHad(string name, bool changed, int firings)
    {
        using var game = Seats();
        Put(game, game.Alice, Avenger);
        var creature = Put(game, game.Alice, name);
        if (changed)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Effects.Register(name == Bear
                ? TypeEffects.AddSubtype(creature, CardSubtype.Elf)
                : TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(creature));
        }

        Die(game, creature);
        Waiting(game).Should().Be(firings);
    }

    // CR 603.10a: a source that dies with them looks back and sees each of the two, and not the token or itself.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAvengerThatDiesWithTheTwoSeesEachOfThem(int seats)
    {
        using var game = Seats(seats);
        Library(game, game.Alice);
        var avenger = Put(game, game.Alice, Avenger);
        var elf = Put(game, game.Alice, Elf);
        Die(game, avenger, elf, Token(game, elf, game.Alice), Put(game, game.Alice, Berserker));
        Waiting(game).Should().Be(2);
        await game.ResolveAsync();
        (game.Alice.LifeTotal, game.Alice.Zones.Hand.GetCards().Count()).Should().Be((18, 2));
    }

    // CR 109.5, 603.3a: "you control" is asked of who controlled the creature as it died, not of its owner.
    [Fact]
    public async Task AStolenElfDiesForWhoControlledIt()
    {
        using var game = Seats(3);
        Library(game, game.Bob);
        Put(game, game.Alice, Avenger);
        Put(game, game.Bob, Avenger);
        var elf = Put(game, game.Alice, Elf);
        game.Services.Effects.Register(ControlEffects.Gain(elf, game.Bob));
        game.CheckStateBasedActions();
        Die(game, elf);
        Waiting(game).Should().Be(1);
        await game.ResolveAsync();
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20, 19));
    }

    // CR 603.3a, 707.2: the firing is for the controller the source has; a token copy of it watches for itself.
    [Fact]
    public async Task AStolenHealerAndItsCopyEachAnswerTheNewController()
    {
        using var game = Seats(3);
        var healer = Put(game, game.Alice, Healer);
        Token(game, healer, game.Alice);
        await game.ResolveAsync();
        game.Services.Effects.Register(ControlEffects.Gain(healer, game.Bob));
        game.CheckStateBasedActions();
        Enter(game, game.Alice, Warrior);
        Waiting(game).Should().Be(1, "only the copy is still hers");
        await game.ResolveAsync();
        var his = Enter(game, game.Bob, Warrior);
        Waiting(game).Should().Be(1);
        await game.ResolveAsync();
        Lifelinks(his).Should().BeTrue();
    }

    // CR 400.7: what left before the resolution gains nothing; the ability still resolves.
    [Fact]
    public async Task TheHealersAbilityResolvesWithoutTheHealer()
    {
        using var game = Seats();
        var healer = Put(game, game.Alice, Healer);
        var warrior = Enter(game, game.Alice, Warrior);
        game.Leave(healer, ZoneType.Exile);
        await game.ResolveAsync();
        Lifelinks(warrior).Should().BeTrue();
        game.Services.Stack.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ACopyOfTheGameCarriesTheFiring(int seats)
    {
        using var game = Seats(seats);
        Put(game, game.Alice, Liliana);
        Enter(game, game.Alice, Bear);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: game.Services.Stack, liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);

        fork.State.Players.Select(p => p.LifeTotal).Should().Equal([21, .. Enumerable.Repeat(20, seats - 1)]);
        game.Alice.LifeTotal.Should().Be(20);
    }

    // CR 603.3: a game saved while the firing waits on the stack is replayed to the same firing.
    [Fact]
    public async Task ASaveAtTheTriggerReplaysItAtThreeSeats()
    {
        static LiveTable Build() => LiveTable.Create(
            new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Forest", "Forest", Liliana]), new Seat(), new Seat());
        var table = Build();
        var spell = table.In(table.Alice, ZoneType.Hand, Bear);
        GameSnapshot? saved = null;
        table.CancelPrompt = _ =>
        {
            if (saved is null && spell.Zone == ZoneType.Battlefield && table.Facade.LiveStack.Count == 1)
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(table.Facade.SaveSnapshot()));
            return false;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull("the trigger waited on the stack at a priority");
        using var copy = await GameFacade.FromSnapshot(saved!, () => Build().Facade).WaitAsync(HangGuard.Bound);
        copy.LiveStack.Count.Should().Be(1);
        while (copy.LiveStack.Count > 0)
        {
            var seat = copy.Seats.First(p => copy.RemoteAgentOf(p.Id).HasPending);
            await copy.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        }

        copy.Seats.Select(p => p.LifeTotal).Should().Equal(table.Facade.Seats.Select(p => p.LifeTotal));
        copy.Seats[0].LifeTotal.Should().Be(21);
    }

    // Plan "Performance": the second noun is one more type test for what the filter reaches. The bytes are printed beside
    // those of one noun; the firings are asserted.
    [Fact]
    public void FortyTokensAreAskedOfFortyTwoNounWatchers()
    {
        foreach (var filter in new[] { ObjectFilter.Is(CardSubtype.Klingon), KlingonOrWarrior })
        {
            using var game = Seats();
            for (var i = 0; i < 40; i++)
                game.Place(game.Alice, Listener(game.Alice, new TriggerDef.ObjectEnters(TriggerPlayer.You, filter)));
            var bear = Put(game, game.Alice, Bear);
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            using (game.Game.EnterScope()) TokenFactory.CreateCopies(bear, game.Alice, 40, game.Services.Zones);
            output.WriteLine($"{filter.GetType().Name}: {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KiB");
            Waiting(game).Should().Be(0);
        }
    }

    private static ObjectFilter KlingonOrWarrior => ObjectFilter.Is(CardSubtype.Klingon) | ObjectFilter.Is(CardSubtype.Warrior);

    private static Card Listener(Player owner, TriggerDef trigger) =>
        (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Watcher", "")
            .WithAbility(new TriggeredAbilityDef(trigger, new EffectDef.GainLife(new QuantityDef.Fixed(1)))).Build(), owner);
}
