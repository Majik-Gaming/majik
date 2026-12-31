using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Abilities;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Decisions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class TopTakeMutationTests
{
    [Fact]
    public async Task EachHostRejectsDifferentLibraryChoicesThroughAGameAssertion()
    {
        await CheckMutants(new SimpleActivationProof(), new SimpleActivationFamily(), "Vessel of Nascency");
        await CheckMutants(new SimpleActivationProof(), new SimpleActivationFamily(), "Lupinflower Village");
        await CheckMutants(new SimpleActivationProof(), new SimpleActivationFamily(), "Memorial to Unity");
        await CheckMutants(new InstructionSpellProof(), new InstructionSpellFamily(), "Peer Through Depths");
        await CheckMutants(new TriggeredLineProof(), new TriggeredLineFamily(), "Glint-Nest Crane");
        await CheckMutants(new TriggeredLineProof(), new TriggeredLineFamily(), "Glint-Nest Crane", "Equipment or Vehicle");

        static async Task CheckMutants<T>(WholeLineProof<T> proof, T family, string name, string? artifactKind = null)
            where T : WholeLineFamily, new()
        {
            var original = Assert.Single(family.LinesOf(name), line => TopTakeObserver.Match(line.Text).Success).Reading;
            if (artifactKind is not null)
            {
                Assert.Contains("an artifact card", original.Parameters);
                original = original with { Parameters = original.Parameters.Replace("an artifact card", $"an {artifactKind} card") };
                using var scene = proof.NewScene();
                proof.Arrange(original, scene);
                var before = scene.Snapshot();
                await proof.Play(original, scene);
                proof.Check(original, scene, before, scene.Snapshot());
            }
            var raw = original.Parameters[(original.Parameters.IndexOf(';') + 1)..];
            var expected = TopTakeObserver.Mutations(raw.Replace('^', ',')).ToArray();
            Assert.NotEmpty(expected);
            var mutants = proof.Mutations(original).Where(mutant =>
                expected.Contains(mutant.Parameters[(mutant.Parameters.IndexOf(';') + 1)..].Replace('^', ','))).ToArray();
            Assert.Equal(expected.Length, mutants.Length);
            foreach (var mutant in mutants)
            {
                using var scene = proof.NewScene();
                proof.Arrange(original, scene);
                var before = scene.Snapshot();
                Assert.True(await FamilyAudit.AssertionFails(async () =>
                {
                    await proof.Play(mutant, scene);
                    proof.Check(original, scene, before, scene.Snapshot());
                }), $"{name}: the game accepted {mutant.Parameters}");
            }
        }
    }
}

[OwnCardRows("public and private looks with take, decline, and no eligible card at two and four seats")]
public sealed class TopTakeGame
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AugursLookTakesOneAndOrdersTheRestPrivately(bool fourSeats)
    {
        using var game = new TestGame(carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);
        var you = game.Alice;
        var land = game.Place(you, "Forest", ZoneType.Library);
        var instant = game.Place(you, "Lightning Bolt", ZoneType.Library);
        var sorcery = game.Place(you, "Divination", ZoneType.Library);
        var outside = game.Place(you, "Preordain", ZoneType.Library);
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(you).QueueLibraryPick(options =>
        {
            Assert.Equal([instant, sorcery], options);
            return sorcery;
        });
        game.Script(you).QueueChoice(options => options.Reverse().ToArray());

        await ScenarioKit.Cast(game, you, "Augur of Bolas", "{1}{U}");
        await game.ResolveAsync();

        Assert.Equal(sorcery, Assert.Single(you.Zones.Hand.CardsView));
        Assert.Equal([outside, instant, land], you.Zones.Library.CardsView);
        var reveal = Assert.Single(reveals);
        Assert.Same(sorcery, reveal.Card);
        Assert.Null(reveal.Viewers);
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData("Grisly Salvage", "{B}{G}", false, true)]
    [InlineData("Grisly Salvage", "{B}{G}", true, true)]
    [InlineData("Peer Through Depths", "{1}{U}", false, false)]
    [InlineData("Peer Through Depths", "{1}{U}", true, false)]
    [InlineData("Ancient Stirrings", "{G}", false, false)]
    [InlineData("Ancient Stirrings", "{G}", true, false)]
    public async Task ASpellMayDeclineEvenWhenItFindsACard(string name, string mana, bool fourSeats, bool publicPrefix)
    {
        using var game = new TestGame(carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);
        var you = game.Alice;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var observer = new TopTakeObserver(game, you, row.OracleText!, decline: true);
        observer.Queue();
        var spell = await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();
        observer.Check();
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.Equal(publicPrefix ? 6 : 1, you.Zones.Graveyard.Count);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData("Augur of Bolas", "{1}{U}", "Forest")]
    [InlineData("Glint-Nest Crane", "{1}{U}", "Forest")]
    public async Task AnEntryCanDeclineAHitOrFindNothingInAShortPrefix(string name, string mana, string miss)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var look = TopTakeObserver.Match(EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!);
        var observer = new TopTakeObserver(game, you, look.Value, decline: true);
        observer.Queue();
        var source = await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();
        observer.Check();
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.Equal(ZoneType.Battlefield, source.Zone);

        foreach (var card in you.Zones.Library.CardsView.ToArray())
            you.Zones.Library.RemoveCard(card);
        var first = game.Place(you, miss, ZoneType.Library);
        var second = game.Place(you, miss, ZoneType.Library);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(you).QueueChoice(cards => cards.Reverse().ToArray());
        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();

        var pick = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>(),
            choice => choice.Context.Reason == DecisionReason.LookedAt);
        Assert.Equal([first, second], pick.Shown);
        Assert.Empty(pick.Options);
        Assert.Empty(reveals);
        Assert.Equal([second, first], you.Zones.Library.CardsView);
        Assert.Empty(you.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData("Grisly Salvage", "{B}{G}", "Lightning Bolt", true, 2)]
    [InlineData("Grisly Salvage", "{B}{G}", "Lightning Bolt", true, 5)]
    [InlineData("Peer Through Depths", "{1}{U}", "Forest", false, 5)]
    [InlineData("Ancient Stirrings", "{G}", "Grizzly Bears", false, 5)]
    public async Task MissingTheKindStillShowsAndMovesThePrefix(string name, string mana, string miss, bool publicPrefix, int count)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var prefix = Enumerable.Range(0, count).Select(_ => game.Place(you, miss, ZoneType.Library)).ToArray();
        var log = new DecisionLog();
        log.Attach(game.Game);
        var reveals = game.Record<CardRevealedEvent>();
        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();

        var choice = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>(),
            pick => pick.Context.Reason is DecisionReason.FromRevealed or DecisionReason.LookedAt);
        Assert.Empty(choice.Options);
        Assert.Equal(prefix, choice.Shown);
        Assert.Equal(publicPrefix ? count : 0, reveals.Count);
        Assert.Equal(publicPrefix ? 0 : count, you.Zones.Library.Count);
        Assert.All(prefix, card => Assert.Equal(publicPrefix ? ZoneType.Graveyard : ZoneType.Library, card.Zone));
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.False(you.HasLost);
    }

    [Theory]
    [InlineData("Grisly Salvage", "{B}{G}")]
    [InlineData("Ancient Stirrings", "{G}")]
    [InlineData("Augur of Bolas", "{1}{U}")]
    public async Task AnEmptyLibraryDoesNotCauseAChoiceRevealOrLoss(string name, string mana)
    {
        using var game = new TestGame();
        var you = game.Alice;
        Assert.Empty(you.Zones.Library.CardsView);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();

        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();

        Assert.DoesNotContain(log.Entries, entry => entry.Decision.Context.Reason
            is DecisionReason.LookedAt or DecisionReason.FromRevealed or DecisionReason.ReorderLibrary);
        Assert.Empty(reveals);
        Assert.Empty(draws);
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.False(you.HasLost);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task TheSharedSelectionOnlyRevealsAndMovesTheBoundedPrefix(int count)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var prefix = Enumerable.Range(0, count).Select(_ => game.Place(you, "Opt", ZoneType.Library)).ToArray();
        var outside = game.Place(you, "Forest", ZoneType.Library);
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var effect = new EffectDef.LookAndTakeToHand(count, new CostSpellFilter.Type(CardType.Land)) { Reveals = true };
        var definition = CardDefinition.Instant("Fixture Bounded Reveal", "{0}").Spell(_ => { }, effect).Build();
        var card = (Card)DefinitionBuild.Build(definition, you);
        game.Place(you, card, ZoneType.Hand);
        game.Script(you).QueueFromRevealed((shown, offered) =>
        {
            Assert.Equal(prefix, shown);
            Assert.Empty(offered);
            return null;
        });

        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [])));
        await game.ResolveAsync();

        Assert.Equal(prefix, reveals.Select(reveal => reveal.Card));
        Assert.All(prefix, one => Assert.Equal(ZoneType.Graveyard, one.Zone));
        Assert.Same(outside, Assert.Single(you.Zones.Library.CardsView));
        Assert.Empty(draws);
        Assert.False(you.HasLost);
    }

    [Fact]
    public async Task RandomBottomAgreesAtTheSameSeedAndVariesAcrossSeeds()
    {
        var first = await OrderAt(37);
        Assert.Equal(first, await OrderAt(37));
        Assert.True(first != await OrderAt(53) || first != await OrderAt(79));

        static async Task<string> OrderAt(int seed)
        {
            using var game = new TestGame(carol: new(), dave: new(), seed: seed);
            var you = game.Alice;
            var prefix = new[] { "Opt", "Divination", "Shock", "Consider", "Reprieve" }
                .Select(name => game.Place(you, name, ZoneType.Library)).ToArray();
            var creature = game.Place(you, "Grizzly Bears", ZoneType.Library);
            var decisions = new DecisionLog();
            decisions.Attach(game.Game);
            var reveals = game.Record<CardRevealedEvent>();
            await ScenarioKit.Cast(game, you, "Basic Conjuration", "{1}{G}{G}");
            await game.ResolveAsync();

            Assert.Same(creature, Assert.Single(you.Zones.Hand.CardsView));
            Assert.Equal(prefix.OrderBy(card => card.Name), you.Zones.Library.CardsView.OrderBy(card => card.Name));
            Assert.DoesNotContain(decisions.Entries, entry => entry.Decision.Context.Reason == DecisionReason.ReorderLibrary);
            Assert.Same(creature, Assert.Single(reveals).Card);
            return string.Join("/", you.Zones.Library.CardsView.Select(card => card.Name));
        }
    }

    [Fact]
    public async Task AncientStirringsTreatsALandThatProducesColoredManaAsColorless()
    {
        using var game = new TestGame();
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.Script(game.Alice).QueueLibraryPick(options => Assert.Single(options));

        await ScenarioKit.Cast(game, game.Alice, "Ancient Stirrings", "{G}");
        await game.ResolveAsync();

        Assert.Equal(forest, Assert.Single(game.Alice.Zones.Hand.CardsView));
    }

    [Fact]
    public async Task ChangelingQualifiesWhileInTheLibrary()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, "Forest", ZoneType.Library);
        var changeling = game.Place(you, "Woodland Changeling", ZoneType.Library);
        game.Script(you).QueueLibraryPick(options => Assert.Single(options));
        await ScenarioKit.Cast(game, you, "Courageous Outrider", "{3}{W}");
        await game.ResolveAsync();
        Assert.Equal(changeling, Assert.Single(you.Zones.Hand.CardsView));
    }

    // CR 202.2e, 702.114a, 709.4, 712.6a, 716.4: a card in a library has its front face, both halves of a split card, and no
    // Adventure. Its color indicator and devoid count there.
    [Theory]
    [InlineData("Ancient Stirrings", "{G}", "Vile Aggregate", true)]
    [InlineData("Ancient Stirrings", "{G}", "Ancestral Vision", false)]
    [InlineData("Ancient Stirrings", "{G}", "Dryad Arbor", false)]
    [InlineData("Skalla Wolf", "{3}{G}{G}", "Kitchen Finks", true)]
    [InlineData("Skalla Wolf", "{3}{G}{G}", "Forest", false)]
    [InlineData("Peer Through Depths", "{1}{U}", "Fire // Ice", true)]
    [InlineData("Peer Through Depths", "{1}{U}", "Bonecrusher Giant // Stomp", false)]
    [InlineData("Commune with Spirits", "{G}", "Kazandu Mammoth // Kazandu Valley", false)]
    [InlineData("Bond of Flourishing", "{1}{G}", "Bala Ged Recovery // Bala Ged Sanctuary", false)]
    [InlineData("Bond of Flourishing", "{1}{G}", "Divination", false)]
    [InlineData("Guru Pathik", "{2}{G}{G}", "Woodland Changeling", false)]
    [InlineData("Eclipsed Boggart", "{B}{B}{B}", "Woodland Changeling", true)]
    [InlineData("Eclipsed Boggart", "{B}{B}{B}", "Blood Crypt", true)]
    public async Task TheKindIsThatOfTheCardInTheLibrary(string name, string mana, string found, bool offered)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var card = game.Place(you, found, ZoneType.Library);
        IReadOnlyList<ICard>? options = null;
        game.Script(you).QueueLibraryPick(cards => (options = cards).FirstOrDefault());
        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();

        Assert.Equal(offered ? [card] : [], options);
        Assert.Equal(offered ? ZoneType.Hand : ZoneType.Library, card.Zone);
    }

    [Fact]
    public async Task OnlyTheTurtleHasToBeLegendaryAndItsLastControllerLooks()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = ScenarioKit.Steal(game, game.Alice, game.Carol, "Definitely Not a Turtle");
        var library = new[] { "Forest", "Horned Turtle", "Isamaru, Hound of Konda", "Archelos, Lagoon Mystic", "Opt" }
            .Select(name => game.Place(game.Carol, name, ZoneType.Library)).ToArray();
        game.Place(game.Alice, "Forest", ZoneType.Library);
        IReadOnlyList<ICard>? options = null;
        game.Script(game.Carol).QueueLibraryPick(cards => (options = cards)[1]);
        ScenarioKit.Leave(game, source);
        await game.ResolveAsync();

        Assert.Equal([library[0], library[3]], options);
        Assert.Same(library[3], Assert.Single(game.Carol.Zones.Hand.CardsView));
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
    }

    [Fact]
    public async Task TheWanderersMayDeclineAPermanent()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var row = EmbeddedCardRepository.Shared.GetByName("Boughside Wanderers")!;
        var observer = new TopTakeObserver(game, you, TopTakeObserver.Match(row.OracleText!).Value, decline: true);
        observer.Queue();
        await ScenarioKit.Cast(game, you, row.Name, row.ManaCost!);
        await game.ResolveAsync();
        observer.Check();
        Assert.Empty(you.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConcessionDuringThePickClosesItsRevealScope(bool chooserLeaves)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var you = game.Alice;
        var leaving = chooserLeaves ? you : game.Carol;
        var library = (Zone)you.Zones.Library;
        var prior = library.CardsView.ToArray();
        var picked = game.Place(you, "Grizzly Bears", ZoneType.Library);
        var misses = Enumerable.Range(0, 4).Select(_ => game.Place(you, "Opt", ZoneType.Library)).ToArray();
        ICard[] prefix = [.. misses, picked];
        library.ReorderLibraryTop([.. prefix, .. prior]);
        var moves = game.Record<CardMovedEvent>();
        Task? departure = null;
        game.Script(you).QueueFromRevealed((shown, eligible) =>
        {
            Assert.Equal(prefix, shown);
            Assert.All(prefix, card => Assert.True(HiddenZoneReveals.IsPubliclyRevealed(card)));
            Assert.Same(picked, Assert.Single(eligible));
            departure = game.Game.ConcedeWhenNextChecked(leaving);
            return picked;
        });

        await ScenarioKit.Cast(game, you, "Grisly Salvage", "{B}{G}");
        await game.ResolveAsync();
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);

        Assert.True(leaving.HasLost);
        Assert.All(prefix, card => Assert.False(HiddenZoneReveals.HasLiveGrant(card)));
        var placements = moves.Where(move => move.FromZone == ZoneType.Library
            && move.ToZone is ZoneType.Hand or ZoneType.Graveyard).ToArray();
        if (chooserLeaves) Assert.Empty(placements);
        else
        {
            Assert.Equal(prefix.Length, placements.Length);
            Assert.Same(picked, Assert.Single(you.Zones.Hand.CardsView));
            Assert.All(misses, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        }

        Assert.True(game.Services.Stack.IsEmpty);
        await game.RunTurnAsync(game.Bob);
        Assert.Equal(1, game.Bob.CardsDrawnThisTurn);
        Assert.False(game.Bob.HasLost);
    }

    [Theory]
    [InlineData(0, ZoneType.Exile)]
    [InlineData(1, ZoneType.Hand)]
    public async Task TheOwnerChoosesWhichReplacementTakesTheRemainder(int first, ZoneType destination)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        // CR 616.1: the owner decides, not the active player.
        game.SetTurn(game.Bob);
        var picked = game.Place(you, "Forest", ZoneType.Library);
        var other = game.Place(you, "Opt", ZoneType.Library);
        var exile = new RedirectRemainder(other, ZoneType.Exile);
        var returnToHand = new RedirectRemainder(other, ZoneType.Hand);
        game.Services.Replacements.Register<ZoneMoveIntent>(exile);
        game.Services.Replacements.Register<ZoneMoveIntent>(returnToHand);
        game.Script(you).QueueFromRevealed((_, choices) => Assert.Single(choices));
        game.Script(you).QueueReplacementOrder(first);

        await ScenarioKit.Cast(game, you, "Grisly Salvage", "{B}{G}");
        await game.ResolveAsync();

        Assert.Equal(2, Assert.Single(game.Script(you).ReplacementOrdersAsked).Count);
        foreach (var opponent in game.Players.Skip(1)) Assert.Empty(game.Script(opponent).ReplacementOrdersAsked);
        Assert.Contains(picked, you.Zones.Hand.CardsView);
        Assert.Equal(destination, other.Zone);
        Assert.Equal(first, returnToHand.Applications);
        Assert.Equal(1 - first, exile.Applications);
    }

    private sealed class RedirectRemainder(ICard card, ZoneType destination) : IReplacementEffect<ZoneMoveIntent>
    {
        public int Applications { get; private set; }
        public bool OneShot => false;
        public object Tag => this;
        public bool Applies(ZoneMoveIntent move, IReadOnlyList<object> history) =>
            ReferenceEquals(move.Card, card) && move is { FromZone: ZoneType.Library, ToZone: ZoneType.Graveyard };
        public ZoneMoveIntent Preview(ZoneMoveIntent move, IReadOnlyList<object> history) => move with { ToZone = destination };
        public ZoneMoveIntent Replace(ZoneMoveIntent move, IReadOnlyList<object> history)
        {
            Applications++;
            return Preview(move, history);
        }
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("Plains", null, false)]
    [InlineData("Sacred Foundry", null, false)]
    [InlineData(null, "Plains", true)]
    public async Task MonumentalHengeChecksForAPlainsOfItsOwnController(string? own, string? opposing, bool tapped)
    {
        using var game = new TestGame();
        if (own is not null) game.Place(game.Alice, own);
        if (opposing is not null) game.Place(game.Bob, opposing);
        var henge = (Permanent)game.Place(game.Alice, "Monumental Henge", ZoneType.Hand);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(henge)));

        Assert.Equal(ZoneType.Battlefield, henge.Zone);
        Assert.Equal(tapped, henge.IsTapped);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task RumbleStillMakesASpawnWhenThereIsNoPermanentToTake(int count)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var misses = Enumerable.Range(0, count).Select(_ => game.Place(you, "Opt", ZoneType.Library)).ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        await ScenarioKit.Cast(game, you, "Malevolent Rumble", "{1}{G}");
        await game.ResolveAsync();

        Assert.Equal(misses, reveals.Select(reveal => reveal.Card));
        Assert.All(misses, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.Single(you.Zones.Battlefield.CardsView, card => card is Permanent { IsToken: true }
            && card.HasSubtype(CardSubtype.Spawn));
        Assert.False(you.HasLost);
    }

    internal static async Task PlayJoined(string name, string printed, Match look, int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var you = game.Alice;
        game.Place(you, "Psychosis Crawler");
        var life = you.LifeTotal;
        var observer = new TopTakeObserver(game, you, look.Value);
        observer.Queue();
        var steps = new List<string>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand) steps.Add("take");
            if (move.ToZone == ZoneType.Battlefield && move.ArrivedCard is Permanent { IsToken: true }) steps.Add("token");
        });
        game.Services.EventBus.Subscribe<LifeChangedEvent>(change =>
        {
            if (change.Player == you) steps.Add("life");
        });
        var mana = EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!;
        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();
        observer.Check();
        var next = printed[(look.Index + look.Length)..].Trim('.', ' ');
        if (next == "You gain 3 life")
        {
            Assert.Equal(life + 3, you.LifeTotal);
            Assert.Equal(["take", "life"], steps);
        }
        else if (next == "Create a 1/1 green and white Citizen creature token")
        {
            var citizen = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Creature>(),
                card => card.IsToken && card.HasSubtype(CardSubtype.Citizen));
            Assert.Equal((1, 1), (citizen.Power, citizen.Toughness));
            Assert.Equal(new[] { ManaColor.Green, ManaColor.White }.Order(), CurrentCharacteristics.Colors(citizen).Order());
            Assert.Equal(["take", "token"], steps);
        }
        else
        {
            Assert.StartsWith("Create a 0/1 colorless Eldrazi Spawn creature token with ", next, StringComparison.Ordinal);
            var token = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Creature>(), card => card.IsToken && card.HasSubtype(CardSubtype.Eldrazi)
                    && card.HasSubtype(CardSubtype.Spawn));
            Assert.Equal(0, token.Power);
            Assert.Equal(1, token.Toughness);
            var manaAbility = Assert.Single(token.Abilities.OfType<IManaAbility>());
            Assert.Equal(ManaCost.Parse("{C}"), manaAbility.ManaGenerated);
            Assert.Equal(["take", "token"], steps);
            token.Tap();
            Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(token, manaAbility)));
            Assert.False(token.IsPresentOnBattlefield);
            Assert.True(await game.CastAsync(you, game.Place(you, "Sol Ring", ZoneType.Hand)));
            await game.ResolveAsync();
            Assert.Contains(you.Zones.Battlefield.CardsView, card => card.Name == "Sol Ring");
        }
    }
}
