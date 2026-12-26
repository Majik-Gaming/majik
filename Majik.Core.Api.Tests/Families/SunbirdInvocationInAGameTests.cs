using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed partial class SunbirdInvocationInAGameTests(ITestOutputHelper output)
{
    private const string Invocation = "Sunbird's Invocation";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = HandCastLibraryRevealPartition.Name;
    private const int Seed = 19;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task ThePrintedReadingRevealsBeforeCastingAndRandomlyBottomsTheRest(LineReading reading)
    {
        var proof = ProofRunner.For(new TriggeredLineProof());
        await proof.Baseline(reading);
        Assert.True(await proof.KillsLineRemoval(reading));
        foreach (var mutant in proof.Mutations(reading).Cast<LineReading>())
            Assert.True(await proof.Kills(reading, mutant), mutant.Parameters);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task EverySeatSeesTheControllersReveal() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task AStolenInvocationFollowsItsController() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task ACopyWatchesOnlyItsControllerAndRevealsItsOwnLibrary() => Sweep(Variant.Copy);

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task DoubleXSurvivesTheOriginalSpellBeingCounteredAndItsSourceLeaving()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var source = game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Forest", "Grizzly Bears", "Mountain", "Hill Giant", "Island");
        var before = you.Zones.Library.CardsView.ToArray();
        GameRandomRegistry.Set(you, new GameRandom(Seed));
        var revealed = game.Record<CardRevealedEvent>();
        var original = game.Place(you, "Walking Ballista", ZoneType.Hand);
        var paid = await ScenarioKit.CastForX(game, you, original, 2, "4");
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Equal(4, firing.TriggeringAmount);

        Fx.Counter(game.Services.Stack, paid);
        game.Leave(source, ZoneType.Exile);
        game.Services.Zones.MoveCard(original, ZoneType.Graveyard, ZoneType.Hand);
        game.Script(you).QueueFromRevealed((all, legal) =>
        {
            Assert.Equal<ICard>(cards.Take(4), all);
            Assert.Equal<ICard>([cards[1], cards[3]], legal);
            return null;
        });
        await game.ResolveAsync();

        Assert.Equal<ICard>(cards.Take(4), revealed.Select(e => e.Card));
        Assert.Equal(before.Skip(4).Concat(Shuffled(cards.Take(4))), you.Zones.Library.CardsView);
        Assert.Equal(ZoneType.Hand, original.Zone);
    }

    [Fact]
    public async Task TheAnnouncedAdventureAndTheNewFreeAdventureUseTheirSpellFaces()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var shown = SeedLibrary(game, you, "Bonecrusher Giant", "Forest", "Island");
        var original = game.Place(you, "Bonecrusher Giant", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        game.SetTurn(you);
        game.AddMana(you, "1R");
        var way = CastOptions.Candidates(you, game.Context()).Single(option =>
            option.Card == original && option.Id == "adventure");
        game.Script(you).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(original, [], AlternativeCost: way.Alternative)));
        Assert.Equal(2, Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed)).TriggeringAmount);

        game.Script(you).QueueFromRevealed((all, legal) =>
        {
            Assert.Equal<ICard>(shown.Take(2), all);
            Assert.Same(shown[0], Assert.Single(legal));
            return shown[0];
        });
        game.Script(you).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        Assert.Equal<ICard>([original, shown[0]], casts.Select(cast => cast.Spell.Card));
        Assert.Equal(new[] { 2, 2 }, casts.Select(cast => cast.AnnouncedManaValue));
        Assert.Equal<ICard>(shown.Take(2), reveals.Select(reveal => reveal.Card));
        Assert.Equal(ZoneType.Exile, original.Zone);
        Assert.Equal(ZoneType.Exile, shown[0].Zone);
        Assert.Equal(16, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AFreeSpellStillRequiresItsSacrificeEvenWhenThePaidCreatureIsExiled(bool canPay)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Village Rites", "Forest", "Island", "Mountain");
        var victim = canPay ? game.Place(you, "Llanowar Elves") : null;
        var offered = false;
        var casts = game.Record<SpellCastEvent>();
        if (victim is not null)
        {
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, victim) && move.ToZone == ZoneType.Graveyard,
                (move, _) => move with { ToZone = ZoneType.Exile }));
            game.Script(you).QueueFromBattlefield(victim);
        }
        game.Script(you).QueueFromRevealed((_, eligible) =>
        {
            offered = true;
            Assert.Same(cards[0], Assert.Single(eligible));
            return cards[0];
        });

        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await game.ResolveAsync();

        Assert.Equal(canPay, offered);
        Assert.Equal(canPay ? 2 : 1, casts.Count);
        Assert.Equal(canPay ? ZoneType.Graveyard : ZoneType.Library, cards[0].Zone);
        if (victim is not null)
        {
            Assert.Equal(ZoneType.Exile, victim.Zone);
            Assert.Equal<ICard>([cards[2], cards[3]], you.Zones.Hand.CardsView);
        }
    }

    [Theory]
    [InlineData("Hill Giant", "3R", "Birgi, God of Storytelling", 3)]
    [InlineData("Colossal Dreadmaw", "4GG", "Harnfel, Horn of Bounty", 5)]
    public async Task ARevealedModalBackFaceUsesTheSamePhysicalLibraryObject(
        string handSpell, string cost, string face, int value)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var shown = SeedLibrary(game, you, "Mountain", "Birgi, God of Storytelling", "Island");
        var casts = game.Record<SpellCastEvent>();
        game.Script(you).QueueFromRevealed((all, legal) =>
        {
            Assert.Equal<ICard>(shown, all);
            Assert.Same(shown[1], Assert.Single(legal));
            return shown[1];
        });
        if (value == 5) game.Script(you).QueueMode(1);

        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, handSpell, cost);
        await game.ResolveAsync();

        Assert.Equal(2, casts.Count);
        Assert.Equal(value, casts[1].AnnouncedManaValue);
        Assert.True(Assert.IsType<Majik.Core.Spells.Spell>(casts[1].Spell).WasCastFromLibrary);
        Assert.Single(you.Zones.Battlefield.CardsView, card => card.Name == face);
        Assert.DoesNotContain(shown[1], you.Zones.Library.CardsView);
    }

    [Fact]
    public async Task AShortLibraryCanCastOneSpellAndUsesZeroForItsFreeX()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Walking Ballista", "Forest");
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(you).QueueFromRevealed((all, legal) =>
        {
            Assert.Equal<ICard>(cards, all);
            return Assert.Single(legal);
        });

        await ScenarioKit.Cast(game, you, "Hill Giant", "3R");
        await game.ResolveAsync();

        Assert.Equal<ICard>(cards, reveals.Select(reveal => reveal.Card));
        var free = Assert.Single(casts, cast => cast.Spell.Card == cards[0]);
        Assert.Equal(0, free.Spell.ChosenX);
        Assert.False(free.FromHand);
        Assert.Equal<ICard>([cards[1]], you.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ZeroManaValueAndAnEmptyLibraryProduceNoReveals(bool freeOriginal)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        if (freeOriginal) SeedLibrary(game, you, "Forest", "Island");
        var before = you.Zones.Library.CardsView.ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(you).QueueFromRevealed((_, _) => throw new InvalidOperationException("A choice needs a revealed candidate."));

        await ScenarioKit.Cast(game, you, freeOriginal ? "Ornithopter" : "Hill Giant", freeOriginal ? "0" : "3R");
        await game.ResolveAsync();

        Assert.Empty(reveals);
        Assert.Equal(before, you.Zones.Library.CardsView);
    }

    [Fact]
    public async Task AnOpponentsCastAndItsStackCopyDoNotFireYourInvocation()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Forest", "Island");
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Hill Giant", "3R");
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, you);
        await game.ResolveAsync();

        Assert.Single(casts);
        Assert.Empty(reveals);
        Assert.Equal<ICard>(cards, you.Zones.Library.CardsView);
    }

    [Fact]
    public async Task ARevealedCardThatLeavesAndReturnsIsNoLongerAvailableToTheOffer()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Grizzly Bears", "Forest", "Island");
        var old = ((Card)cards[0]).Ref;
        var casts = game.Record<SpellCastEvent>();
        game.Script(you).QueueFromRevealed((_, eligible) =>
        {
            var chosen = (Card)Assert.Single(eligible);
            game.Services.Zones.MoveCard(chosen, ZoneType.Library, ZoneType.Hand);
            game.Services.Zones.MoveCard(chosen, ZoneType.Hand, ZoneType.Library);
            you.Zones.Library.RemoveCard(chosen);
            you.Zones.Library.InsertCardAt(0, chosen);
            Assert.NotEqual(old, chosen.Ref);
            return chosen;
        });

        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await game.ResolveAsync();

        Assert.Single(casts);
        Assert.Equal<ICard>([cards[0], cards[2], cards[1]], you.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitingAndStackedForksKeepTheCounteredCastsAnnouncedValue(bool stacked)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Grizzly Bears", "Forest", "Island");
        var spell = game.Place(you, "Walking Ballista", ZoneType.Hand);
        var paid = await ScenarioKit.CastForX(game, you, spell, 1, "2");
        Fx.Counter(game.Services.Stack, paid);
        if (stacked)
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(you));

        var parent = Fork(game.Game);
        var child = Fork(parent.Game.Game);
        foreach (var (copy, script) in new[] { child, parent })
        {
            Assert.True(copy.State.IsComplete);
            var controller = copy.Game.Players.Single(player => player.Id == you.Id);
            var picked = controller.Zones.Library.CardsView.Single(card => card.InstanceId == cards[0].InstanceId);
            var remainder = (Card)controller.Zones.Library.CardsView[1];
            var before = remainder.Ref;
            var firing = Assert.IsType<TriggeredAbility>(stacked ? copy.Game.Services.Stack.Top
                : Assert.Single(copy.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Equal(2, firing.TriggeringAmount);
            script.QueueFromRevealed((shown, eligible) =>
            {
                Assert.Equal(2, shown.Count);
                return Assert.Single(eligible);
            });

            using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            Assert.Same(controller, picked.Controller);
            Assert.Equal(ZoneType.Battlefield, picked.Zone);
            Assert.NotEqual(before, remainder.Ref);
            Assert.Equal(before, ((Card)cards[1]).Ref);
            Assert.Equal<ICard>(cards, you.Zones.Library.CardsView);
        }

        (SandboxGame Game, ScriptedAgent Script) Fork(Majik.Core.Game.Game from)
        {
            ScriptedAgent? agent = null;
            var copy = SandboxGame.From(from.Players, new GameRandom(Seed), player =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                if (player.Id == you.Id) agent = script;
                return script;
            }, from.Services.Stack, from.Services.TurnState, EmbeddedCardRepository.Shared);
            return (copy, agent!);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StrictCommanderCastsTheInstalledInvocationAndItsRevealedSpell(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Invocation], EmbeddedCardRepository.Shared, seats));
        var deck = new TestSeat(Deck: [Invocation, "Island", "Forest", "Mountain"], Commanders: ["Bello, Bard of the Brambles"]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null,
            dave: seats == 4 ? deck : null, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var source = you.Zones.Library.CardsView.Single(card => card.Name == Invocation);
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "5R");
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Single(source.Abilities.OfType<TriggeredAbility>());
        await Verify(game, you, Assert.IsAssignableFrom<Permanent>(source));
    }

    private Task Sweep(Variant variant) =>
        new TriggeredLineProof().Sweep(Partition, variant, TriggeredLineProofTests.Plays, output);

    private sealed class PartitionGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Enchantment("Invocation fixture", "");
            if (frame is not null) definition.WithAbility(frame);
            var source = (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice);
            return Verify(game, game.Alice, game.Place(game.Alice, source));
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            Verify(game, table.You, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace(" from your hand", "", StringComparison.Ordinal);
            yield return line.Replace("mana value X or less", "mana value less than X", StringComparison.Ordinal);
            yield return line.Replace("without paying its mana cost", "by paying its mana cost", StringComparison.Ordinal);
            yield return line.Replace("in a random order", "in any order", StringComparison.Ordinal);
        }
    }

    private static async Task Verify(TestGame game, Player you, Permanent source)
    {
        var cards = SeedLibrary(game, you, "Forest", "Grizzly Bears", "Hill Giant", "Colossal Dreadmaw", "Island");
        var before = you.Zones.Library.CardsView.ToArray();
        GameRandomRegistry.Set(you, new GameRandom(Seed));
        var reveals = game.Record<CardRevealedEvent>();
        var casts = game.Record<SpellCastEvent>();
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(reveal =>
        {
            foreach (var viewer in game.Players)
            {
                Assert.True(HiddenZoneReveals.GrantsSight(reveal.Card, viewer));
                Assert.False(HiddenZoneReveals.GrantsSight(cards[4], viewer));
            }
        });
        game.Script(you).QueueFromRevealed((all, legal) =>
        {
            Assert.Equal<ICard>(cards.Take(4), all);
            Assert.Equal<ICard>([cards[1], cards[2]], legal);
            Assert.Equal<ICard>(cards.Take(4), reveals.Select(reveal => reveal.Card));
            var whyNot = game.Context(you).WhyNotCastWhileResolving!;
            Assert.Contains("no effect lets you cast it from the top", whyNot(you, cards[2], EffectCast.WithoutPaying(5)));
            var wrongObject = EffectCast.WithoutPaying(5).ForRevealedLibraryObject(((Card)cards[1]).Ref);
            Assert.Contains("no longer the revealed card", whyNot(you, cards[2], wrongObject));
            return cards[2];
        });

        game.SetTurn(you);
        var original = await ScenarioKit.Cast(game, you, "Hill Giant", "3R");
        await game.ResolveAsync();

        Assert.Equal<ICard>(cards.Take(4), reveals.Select(reveal => reveal.Card));
        Assert.Same(source, Assert.Single(triggers, trigger => trigger.Ability.Source == source).Ability.Source);
        Assert.Equal<ICard>([original, cards[2]], casts.Select(cast => cast.Spell.Card));
        Assert.True(casts[0].FromHand);
        Assert.False(casts[1].FromHand);
        Assert.True(Assert.IsType<Majik.Core.Spells.Spell>(casts[1].Spell).WasCastFromLibrary);
        Assert.Equal(ZoneType.Battlefield, cards[2].Zone);
        Assert.Equal(before.Skip(4).Concat(Shuffled([cards[0], cards[1], cards[3]])), you.Zones.Library.CardsView);
        foreach (var viewer in game.Players)
            Assert.False(HiddenZoneReveals.GrantsSight(cards[0], viewer));
    }

    private static ICard[] SeedLibrary(TestGame game, Player player, params string[] names)
    {
        var library = player.Zones.Library;
        var cards = names.Select(name => game.Place(player, name, ZoneType.Library)).ToArray();
        for (var i = 0; i < cards.Length; i++)
        {
            library.RemoveCard(cards[i]);
            library.InsertCardAt(i, cards[i]);
        }
        return cards;
    }

    private static IReadOnlyList<ICard> Shuffled(IEnumerable<ICard> cards)
    {
        var order = cards.ToList();
        new GameRandom(Seed).Shuffle(order);
        return order;
    }
}
