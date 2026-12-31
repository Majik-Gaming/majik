using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays the named split spells through their cast, copy, fork and replay routes.")]
[PlaysFamily(FuseKeywordFamily.FamilyName)]
public sealed partial class FusedSplitSpellsInAGameTests(ITestOutputHelper? output = null)
{
    internal const string Wear = "Wear // Tear";
    internal const string Alive = "Alive // Well";
    internal const string Down = "Down // Dirty";
    internal const string Protect = "Protect // Serve";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayWay(name, CastOptions.FuseId));

    public static bool Plays(CardEntity card, PrintedLine line) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name) is { HasFusableSpellFaces: true };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FacadeDeckPreservesBothFacesOfACompleteOrLegacyRow(bool legacy)
    {
        var pool = EmbeddedCardRepository.Shared;
        var row = pool.GetByName(Wear)!;
        var repo = legacy ? new EmbeddedCardRepository(() =>
            [new CardEntity { Name = row.Name, TypeLine = "Card" },
                .. pool.GetByNames(["Wastes", "Mountain", "Plains", "Mind Stone", "Glorious Anthem"])]) : pool;
        var table = LiveTable.CreateWithRepository(repo,
            new Seat(Hand: [Wear], Battlefield: ["Mountain", "Mountain", "Plains"]),
            new Seat(Battlefield: ["Mind Stone", "Glorious Anthem"]));
        using var facade = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, Wear);
        var artifact = table.In(table.Bob, ZoneType.Battlefield, "Mind Stone");
        var enchantment = table.In(table.Bob, ZoneType.Battlefield, "Glorious Anthem");
        Assert.Equal(Wear, SplitCards.PrintedName(card));
        Assert.Equal(new[] { "Wear", "Tear" }, CardNames.Of(card));
        table.PreferTargets.AddRange([artifact.InstanceId, enchantment.InstanceId]);
        var cast = false;

        await table.RunAsync(prompt => OrdinarySplitSpellsInAGameTests.Offer(prompt, card, CastOptions.FuseId, ref cast));

        Assert.Empty(table.Problems);
        Assert.True(cast);
        Assert.Equal(ZoneType.Graveyard, artifact.Zone);
        Assert.Equal(ZoneType.Graveyard, enchantment.Zone);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(Wear)]
    [InlineData(Alive)]
    [InlineData(Down)]
    [InlineData(Protect)]
    [MemberData(nameof(Cards))]
    public async Task AllThreeWaysPayAndResolve(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            foreach (var way in new[] { CastOptions.SplitLeftId, CastOptions.SplitRightId, CastOptions.FuseId })
                await PlayWay(name, way);
        }
    }

    public static TheoryData<string> Cards()
    {
        var cards = new TheoryData<string>();
        foreach (var row in EmbeddedCardRepository.SharedRows.Where(row => row.Layout == "split"))
            if (GrantsAndUntaps(NamedCardFactory.DeclaredDefinitionOf(row.Name))) cards.Add(row.Name);
        return cards;
    }

    internal static async Task PlayWay(string name, string way)
    {
        using var game = new TestGame(playersGame: true);
        Table.Count();
        var you = game.Alice;
        var foe = game.Players[^1];
        var card = game.Place(you, name, ZoneType.Hand);
        Assert.True(card.Definition?.HasSplitSpellFaces);
        if (GrantsAndUntaps(card.Definition))
        {
            await PlayGrantAndUntap(game, card, way);
            return;
        }
        var left = way != CastOptions.SplitRightId;
        var right = way != CastOptions.SplitLeftId;
        var first = game.Place(you, "Grizzly Bears");
        var second = game.Place(foe, "Grizzly Bears");
        var artifact = game.Place(foe, "Mind Stone");
        var enchantment = game.Place(foe, "Glorious Anthem");
        var returned = game.Place(you, "Forest", ZoneType.Graveyard);
        var foreign = game.Place(foe, "Forest", ZoneType.Graveyard);
        var discarded = game.Place(foe, "Island", ZoneType.Hand);
        var otherDiscard = game.Place(foe, "Mountain", ZoneType.Hand);

        var (leftName, leftCost, rightName, rightCost, colors) = name switch
        {
            Wear => ("Wear", "1R", "Tear", "W", new[] { ManaColor.Red, ManaColor.White }),
            Alive => ("Alive", "3G", "Well", "W", new[] { ManaColor.Green, ManaColor.White }),
            Down => ("Down", "3B", "Dirty", "2G", new[] { ManaColor.Black, ManaColor.Green }),
            Protect => ("Protect", "2W", "Serve", "1U", new[] { ManaColor.White, ManaColor.Blue }),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        var price = left && right ? ManaCost.Parse(leftCost).Combine(ManaCost.Parse(rightCost))
            : ManaCost.Parse(left ? leftCost : rightCost);
        game.AddMana(you, price.ToBraceString());
        var option = Assert.Single(CastOptions.Candidates(you, game.Context(you)),
            candidate => ReferenceEquals(candidate.Card, card) && candidate.Id == way);
        Assert.Equal(price, option.ManaCost);
        var script = game.Script(you);
        if (left && name != Alive)
            script.QueueTargets([name == Wear ? artifact : name == Down ? foe : first]);
        if (right && name != Alive)
            script.QueueTargets([name == Wear ? enchantment : name == Down ? returned : second]);
        game.Script(foe).QueueChoice(_ => [discarded, otherDiscard]);
        var moves = game.Record<CardMovedEvent>();

        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative)));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(card, spell.Card);
        Assert.Equal(price.TotalValue, spell.ManaSpent.Total);
        Assert.Equal(price.TotalValue, SpellManaValue.Of(spell));
        Assert.Equal(left && right ? new[] { leftName, rightName } : [left ? leftName : rightName], CardNames.Of(card));
        Assert.Equal((left && right ? colors : [left ? colors[0] : colors[1]]).Order(), CardColors.GetColors(card).Order());
        if (name == Wear)
        {
            var expectedTargets = new List<ICard>();
            if (left) expectedTargets.Add(artifact);
            if (right) expectedTargets.Add(enchantment);
            Assert.Equal(expectedTargets.Cast<object>(), script.TargetRequestsSeen.Select(request => Assert.Single(request.LegalCandidates)));
        }
        if (name == Down && right)
            Assert.Same(returned, Assert.Single(script.TargetRequestsSeen[^1].LegalCandidates));
        if (name == Protect)
            Assert.All(script.TargetRequestsSeen, request =>
                Assert.Equal(new object[] { first, second }, request.LegalCandidates.OrderBy(c => ReferenceEquals(c, first) ? 0 : 1)));

        var opposingPower = ((Permanent)second).GetEffectivePower();
        await game.ResolveAsync();

        Assert.Equal(name, card.Name);
        Assert.Single(moves, move => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Graveyard);
        switch (name)
        {
            case Wear:
                Assert.Equal(left ? ZoneType.Graveyard : ZoneType.Battlefield, artifact.Zone);
                Assert.Equal(right ? ZoneType.Graveyard : ZoneType.Battlefield, enchantment.Zone);
                break;
            case Alive:
                var tokens = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken);
                if (left)
                {
                    var centaur = Assert.Single(tokens);
                    Assert.Contains(CardSubtype.Centaur, centaur.Subtypes);
                    Assert.Equal((3, 3), (centaur.GetEffectivePower(), centaur.GetEffectiveToughness()));
                    Assert.Equal(ManaColor.Green, Assert.Single(CardColors.GetColors(centaur)));
                }
                else Assert.Empty(tokens);
                Assert.Equal(right ? left ? 24 : 22 : 20, you.LifeTotal);
                break;
            case Down:
                Assert.Equal(left ? ZoneType.Graveyard : ZoneType.Hand, discarded.Zone);
                Assert.Equal(left ? ZoneType.Graveyard : ZoneType.Hand, otherDiscard.Zone);
                Assert.Equal(right ? ZoneType.Hand : ZoneType.Graveyard, returned.Zone);
                Assert.Equal(ZoneType.Graveyard, foreign.Zone);
                break;
            case Protect:
                Assert.Equal(left ? (4, 6) : (2, 2), (((Permanent)first).GetEffectivePower(), ((Permanent)first).GetEffectiveToughness()));
                Assert.Equal(opposingPower - (right ? 6 : 0), ((Permanent)second).GetEffectivePower());
                Assert.Equal(3, ((Permanent)second).GetEffectiveToughness());
                break;
        }
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task RemainingLegalTargetsResolveIndependently(bool removeLeft, bool removeRight, bool simultaneous)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var artifact = game.Place(game.Carol, "Mind Stone");
        var enchantment = game.Place(game.Players[3], "Glorious Anthem");
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, "1RW");
        game.Script(game.Alice).QueueTargets([artifact]);
        game.Script(game.Alice).QueueTargets([enchantment]);
        var fuse = new SplitCardCastCost(SplitCards.For(card)!, fused: true);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: fuse)));
        if (simultaneous)
        {
            using var scope = game.Game.EnterScope();
            await game.Services.Zones.MoveCardsToAsync(
                [new ZoneMove(artifact, ZoneType.Exile), new ZoneMove(enchantment, ZoneType.Exile)],
                ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), chosenTargets: null));
        }
        else
        {
            if (removeLeft) game.Leave(artifact, ZoneType.Exile);
            if (removeRight) game.Leave(enchantment, ZoneType.Exile);
        }
        await game.ResolveAsync();

        Assert.Equal(removeLeft ? ZoneType.Exile : ZoneType.Graveyard, artifact.Zone);
        Assert.Equal(removeRight ? ZoneType.Exile : ZoneType.Graveyard, enchantment.Zone);
        Assert.Single(moves, move => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Graveyard);
    }

    [Fact]
    public async Task WearDestroysASharedArtifactEnchantmentTargetOnlyOnce()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        var target = game.Place(game.Bob, "Whip of Erebos");
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, "1RW");
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueTargets([target]);
        var fused = new SplitCardCastCost(SplitCards.For(card)!, fused: true);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: fused)));
        await game.ResolveAsync();

        Assert.Single(moves, move => ReferenceEquals(move.Card, target) && move.ToZone == ZoneType.Graveyard);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    [Fact]
    public async Task AGraveyardReplacementExilesBothTargetsAndOnePhysicalSpell()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Mind Stone");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Rest in Peace");
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, "1RW");
        game.Script(game.Alice).QueueTargets([artifact]);
        game.Script(game.Alice).QueueTargets([enchantment]);
        var fused = new SplitCardCastCost(SplitCards.For(card)!, fused: true);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: fused)));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, artifact.Zone);
        Assert.Equal(ZoneType.Exile, enchantment.Zone);
        Assert.Single(moves, move => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Exile);
    }

    [Fact]
    public async Task TearStillResolvesWhenTheArtifactOwnerConcedes()
    {
        var table = LiveTable.Create(new Seat(Hand: [Wear], Battlefield: ["Mountain", "Mountain", "Plains"]),
            new Seat(Battlefield: ["Mind Stone"]), new Seat(Battlefield: ["Glorious Anthem"]), new Seat());
        using var facade = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, Wear);
        var artifact = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Mind Stone");
        var enchantment = table.In(table.Carol, ZoneType.Battlefield, "Glorious Anthem");
        table.PreferTargets.AddRange([artifact.InstanceId, enchantment.InstanceId]);
        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (concession is not null || prompt.PlayerId != table.Bob.Id
                || facade.LiveStack.Top is not Spell spell || !ReferenceEquals(spell.Card, card))
                return false;
            concession = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };

        var cast = false;
        await table.RunAsync(prompt => OrdinarySplitSpellsInAGameTests.Offer(prompt, card, "fuse", ref cast));

        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.True(cast && table.Bob.HasLost);
        Assert.False(artifact.IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, enchantment.Zone);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProtectAndServeMayChooseTheSameCreature(bool same)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, Protect, ZoneType.Hand);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "3WU");
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueueTargets([same ? first : second]);
        var fused = new SplitCardCastCost(SplitCards.For(card)!, fused: true);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: fused)));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(new object[] { first, same ? first : second }, spell.ChosenTargets);
        await game.ResolveAsync();

        Assert.Equal(same ? -2 : 4, first.GetEffectivePower());
        Assert.Equal(6, first.GetEffectiveToughness());
        Assert.Equal(same ? 2 : -4, second.GetEffectivePower());
        Assert.Equal(2, second.GetEffectiveToughness());
    }

    [Fact]
    public void DownCannotSupplyDirtysTargetDuringResolution()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, Down, ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        game.AddMana(game.Alice, "5BG");

        var offers = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects).CastOptions!;
        Assert.Equal(CastOptions.SplitLeftId,
            Assert.Single(offers, option => option.CardInstanceId == card.InstanceId).Id);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BotsPayForUsefulHalvesAndKeepTheirOwnEnchantment(bool client, bool usefulRight)
    {
        var definition = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(Wear)!).Card!.Definition;
        using var game = new TestGame(carol: new(), dave: new(),
            definitions: new Dictionary<string, CardDefinition> { [Wear] = definition });
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        var own = game.Place(game.Alice, "Glorious Anthem");
        var artifact = game.Place(game.Carol, "Mind Stone");
        var enchantment = usefulRight ? game.Place(game.Players[3], "Glorious Anthem") : null;
        game.AddMana(game.Alice, "1RW");
        IPlayerAgent agent = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, agent);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(card, cast.Card);
        Assert.Equal(usefulRight, cast.AlternativeCost is SplitCardCastCost { Fused: true });
        Assert.True(await game.ActAsync(game.Alice, cast));
        Assert.Equal(usefulRight ? 3 : 2, Assert.IsType<Spell>(game.Services.Stack.Top).ManaSpent.Total);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Graveyard, artifact.Zone);
        if (enchantment is not null) Assert.Equal(ZoneType.Graveyard, enchantment.Zone);
    }

    // Rule 702.102c. A half that could only hurt the bot, or help an opponent, isn't paid for beside a useful one.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsReturnACardWithoutDiscardingTheirOwnHand(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var card = game.Place(game.Alice, Down, ZoneType.Hand);
        var kept = new[] { game.Place(game.Alice, "Colossal Dreadmaw", ZoneType.Hand), game.Place(game.Alice, "Craw Wurm", ZoneType.Hand) };
        var best = game.Place(game.Alice, "Serra Angel", ZoneType.Graveyard);
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.AddMana(game.Alice, "5BG");
        var agent = Bot(client, game);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(card, cast.Card);
        Assert.False(Assert.IsType<SplitCardCastCost>(cast.AlternativeCost).Fused);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, best.Zone);
        Assert.All(kept, other => Assert.Equal(ZoneType.Hand, other.Zone));
    }

    // Rule 608.2g. The same judge answers for a spell that something lets the bot cast as it resolves.
    [Fact]
    public void AFreeFusedCastIsJudgedHalfByHalf()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var card = game.Place(game.Alice, Down, ZoneType.Hand);
        game.Place(game.Alice, "Craw Wurm", ZoneType.Hand);
        game.Place(game.Alice, "Serra Angel", ZoneType.Graveyard);
        bool Worth() => CastJudge.WouldCast(game.Context(game.Alice).Casting(card,
            new SplitCardCastCost(SplitCards.For(card)!, fused: true).Definition(card, game.Alice, game.Context(game.Alice))), card);

        Assert.False(Worth());
        game.Place(game.Carol, "Forest", ZoneType.Hand);
        Assert.True(Worth());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsDoNotPayToProtectAnOpponentsOnlyCreature(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var card = game.Place(game.Alice, "Protect // Serve", ZoneType.Hand);
        game.Place(game.Carol, "Serra Angel");
        game.AddMana(game.Alice, "3WU");

        var action = await Bot(client, game).ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.False(action is PriorityAction.CastSpell { AlternativeCost: SplitCardCastCost { Fused: true } });
        Assert.False(action is PriorityAction.CastSpell { Card: var cast, AlternativeCost: null } && cast == card);
    }

    private static IPlayerAgent Bot(bool client, TestGame game)
    {
        IPlayerAgent agent = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, agent);
        return agent;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsCanFuseWhenVoidWinnowerForbidsTheLeftHalf(bool client)
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, "Void Winnower");
        await game.ResolveAsync();
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Mind Stone");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        game.AddMana(game.Alice, "1RW");
        var validator = new ActionValidator();
        var split = SplitCards.For(card)!;
        Assert.False(validator.ValidateAction(new CastSpellAction(card, game.Alice)).IsValid);
        foreach (var fused in new[] { false, true })
            Assert.True(validator.ValidateAction(new CastSpellAction(card, game.Alice)
                { AlternativeCost = new SplitCardCastCost(split, fused) }).IsValid);

        IPlayerAgent agent = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, agent);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(card, cast.Card);
        Assert.True(Assert.IsType<SplitCardCastCost>(cast.AlternativeCost).Fused);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, artifact.Zone);
        Assert.Equal(ZoneType.Graveyard, enchantment.Zone);
    }

    [Fact]
    public async Task RedSpellDiscountPricesTheTwoHalvesAndFuseSeparately()
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Alice, "Ruby Medallion");
        await game.ResolveAsync();
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Mind Stone");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        game.AddMana(game.Alice, "RW");
        var dry = new OfferDryRun(game.Context(game.Alice), game.Services.Effects);
        var offers = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Where(way => ReferenceEquals(way.Card, card))
            .Select(dry.Offer).OfType<CastOption>().ToDictionary(way => way.Id);
        Assert.Equal(ManaCost.Parse("R"), offers[CastOptions.SplitLeftId].ManaCost);
        Assert.Equal(ManaCost.Parse("W"), offers[CastOptions.SplitRightId].ManaCost);
        var fuse = offers[CastOptions.FuseId];
        Assert.Equal(ManaCost.Parse("RW"), fuse.ManaCost);
        game.Script(game.Alice).QueueTargets([artifact]);
        game.Script(game.Alice).QueueTargets([enchantment]);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: fuse.Alternative)));
        Assert.Equal(2, Assert.IsType<Spell>(game.Services.Stack.Top).ManaSpent.Total);
    }

    [Fact]
    public async Task FourCommanderBotsPlayThroughAWearTearFuse()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 12)],
            Commanders: ["Jor Kadeen, the Prevailer"]);
        using var game = new TestGame(seat, seat, seat, seed: 702102, format: GameFormat.Commander,
            dave: seat, playersGame: true);
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        var artifact = game.Place(game.Players[2], "Mind Stone");
        var enchantment = game.Place(game.Players[3], "Glorious Anthem");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Plains");
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, new BotPlayerAgent(player,
                new BotConfig("Burn", RandomSeed: 702102 + i, PrioritySearchEnabled: false)));
        }

        Assert.Null(CardImplementation.RefusalOf(card));
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 4);

        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(ZoneType.Graveyard, artifact.Zone);
        Assert.Equal(ZoneType.Graveyard, enchantment.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void AGeneratedFuseOfferBuildsTwoIndependentTargetPools(int candidatesPerHalf)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        for (var i = 0; i < candidatesPerHalf; i++)
        {
            game.Place(game.Bob, "Mind Stone");
            game.Place(game.Bob, "Glorious Anthem");
        }
        game.AddMana(game.Alice, "1RW");
        var context = game.Context(game.Alice);
        var cost = new SplitCardCastCost(SplitCards.For(card)!, fused: true);
        var definition = Assert.IsType<SpellDefinition>(cost.Definition(card, game.Alice, context));
        var chooser = new TargetChooser(game.Alice, card, SourceIsSpell: true);
        Assert.Equal(new[] { candidatesPerHalf, candidatesPerHalf }, definition.TargetRequests
            .Select(request => TargetEvaluator.Candidates(request.Spec, context, chooser).Count));

        var before = StateFingerprint.Of(game.Game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            var offers = PriorityLegalActions.Build(context, game.Services.Effects).CastOptions!;
            if (offers.Count(option => option.CardInstanceId == card.InstanceId) != (candidatesPerHalf == 0 ? 0 : 3))
                throw new InvalidOperationException("The fused card has the wrong number of legal ways.");
        });
        Assert.Equal(before, StateFingerprint.Of(game.Game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        output?.WriteLine($"{candidatesPerHalf} candidates per half, {samples.ObservedBytes} bytes for the priority offer");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUntargetedHalfKeepsItsEmptySlotAndStillResolves(bool leftUntargeted)
    {
        var printed = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(Wear)!).Card!.Definition;
        var left = printed.Faces[0];
        var right = printed.Faces[1];
        var gain = new SpellDef(default, new EffectDef.GainLife(new QuantityDef.Fixed(2)));
        var faces = leftUntargeted ? Seq.Of(new FaceDef(left.Printed, left.Abilities, gain), right)
            : Seq.Of(left, new FaceDef(right.Printed, right.Abilities, gain));
        var definition = new CardDefinition(Wear, Layout.Split, faces);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [Wear] = definition });
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        var target = game.Place(game.Bob, leftUntargeted ? "Glorious Anthem" : "Mind Stone");
        game.AddMana(game.Alice, "1RW");
        game.Script(game.Alice).QueueTargets([target]);
        var fused = new SplitCardCastCost(SplitCards.For(card)!, fused: true);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: fused)));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.NotNull(spell.AnnouncedTargets);
        Assert.Equal(2, spell.AnnouncedTargets.Count);
        Assert.Empty(spell.AnnouncedTargets[leftUntargeted ? 0 : 1]);
        Assert.Same(target, Assert.Single(spell.AnnouncedTargets[leftUntargeted ? 1 : 0]));

        await game.ResolveAsync();
        Assert.Equal(22, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    [Fact]
    public async Task AGeneratedFusedSpellForksWithItsTwoTargetsAndResolvesInPrintedOrder()
    {
        var result = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(Wear)!);
        Assert.Empty(result.Refusals);
        var definition = Assert.IsType<GeneratedCard>(result.Card).Definition;
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [Wear] = definition });
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Mind Stone");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        game.AddMana(game.Alice, "1RW");
        game.Script(game.Alice).QueueTargets([artifact]);
        game.Script(game.Alice).QueueTargets([enchantment]);
        var fuse = new SplitCardCastCost(SplitCards.For(card)!, fused: true);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: fuse)));

        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
            EmbeddedCardRepository.Shared);
        var liveMoves = game.Record<CardMovedEvent>();
        var forkMoves = new List<CardMovedEvent>();
        fork.Game.Services.EventBus.Subscribe<CardMovedEvent>(forkMoves.Add);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        await game.ResolveAsync();

        var expected = new[] { "Mind Stone", "Glorious Anthem", Wear };
        Assert.Equal(expected, liveMoves.Where(move => move.ToZone == ZoneType.Graveyard).Select(move => move.Card.Name));
        Assert.Equal(expected, forkMoves.Where(move => move.ToZone == ZoneType.Graveyard).Select(move => move.Card.Name));
    }
}
