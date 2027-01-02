using Majik.Bot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Rules;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Players.Agents;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ExactXRemovalInAGameTests
{
    internal const string Name = "By Force";

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    public async Task PrintedRemovalAnnouncesTwoAndMovesBothArtifacts(int seats, bool exile)
    {
        var paragraph = exile ? "Exile X target artifacts." : "Destroy X target artifacts.";
        var card = exile
            ? new CardEntity { Name = Name, TypeLine = "Sorcery", ManaCost = "{X}{R}", OracleText = paragraph }
            : EmbeddedCardRepository.Shared.GetByName(Name)!;
        var family = new TargetedRemovalSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, paragraph));
        Assert.Equal(paragraph, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        var definition = CardDefinition.Sorcery(Name, "{X}{R}")
            .Spell(targets => targets.Target(Assert.Single(spell.Targets)), spell.Effect).Build();
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [Name] = definition });
        game.SetTurn(game.Alice);
        var first = game.Place(game.Alice, "Mind Stone");
        var second = game.Place(game.Bob, "Sol Ring");
        var survivor = game.Place(game.Bob, "Ornithopter");
        var wrongType = game.Place(game.Bob, "Grizzly Bears");
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();

        game.Script(game.Alice).QueueTargets([first, second]);
        await ScenarioKit.CastForX(game, game.Alice, removal, 2, "2R");
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(2, request.MinTargets);
        Assert.Equal(2, request.MaxTargets);
        Assert.DoesNotContain(wrongType, request.LegalCandidates);
        await game.ResolveAsync();
        var destination = exile ? ZoneType.Exile : ZoneType.Graveyard;
        Assert.Equal(destination, first.Zone);
        Assert.Equal(destination, second.Zone);
        Assert.Equal(ZoneType.Battlefield, survivor.Zone);
        var departing = moves.Where(move => move.FromZone == ZoneType.Battlefield && move.ToZone == destination).ToArray();
        Assert.Equal(2, departing.Length);
        Assert.NotNull(Assert.Single(departing.Select(move => move.Simultaneous).Distinct()));
    }

    [Theory]
    [InlineData("Destroy X target artifacts.", "{R}")]
    [InlineData("Destroy x target artifacts.", "{X}{R}")]
    [InlineData("Destroy X target artifact.", "{X}{R}")]
    [InlineData("Destroy X target artifacts, where X is the number of opponents you have.", "{X}{R}")]
    [InlineData("Exile X target creatures. For each creature exiled this way, its controller creates a 2/2 green Boar creature token.", "{X}{U}{U}")]
    public void DoesNotReadAClauseWithoutItsCountOrTheRestOfItsEffect(string text, string mana)
    {
        var card = new CardEntity { Name = Name, TypeLine = "Sorcery", ManaCost = mana, OracleText = text };
        Assert.Null(new TargetedRemovalSpellFamily().Read(card, text));
    }

    /// <summary>CR 107.3a, 601.2b–c: an exact count must be bound to the X that the caster announces.</summary>
    [Fact]
    public void ACountedCounterSpellNeedsAnAnnouncedX()
    {
        const string text = "Put a +1/+1 counter on each of X target creatures.";
        var card = new CardEntity { Name = Name, TypeLine = "Sorcery", ManaCost = "{G}", OracleText = text };
        Assert.Null(new PutCountersSpellFamily().Read(card, text));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ZeroTargetsStillResolves(int seats, bool free)
    {
        using var game = Table(seats);
        var artifact = game.Place(game.Bob, "Ornithopter");
        var removal = game.Place(game.Alice, Name, free ? ZoneType.Exile : ZoneType.Hand);
        var resolved = game.Record<StackObjectResolvedEvent>();
        Spell announced;
        if (free)
        {
            ExilePlayPermission.Grant(removal, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
            var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(cast => cast.Card == removal).Cost;
            Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(removal, [], AlternativeCost: way)));
            announced = Assert.IsType<Spell>(game.Services.Stack.Top);
        }
        else
            announced = await ScenarioKit.CastForX(game, game.Alice, removal, 0, "R");

        Assert.Equal(0, announced.ChosenX);
        Assert.Empty(Assert.Single(announced.AnnouncedTargets!));
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
        await game.ResolveAsync();
        Assert.Contains(resolved, entry => ReferenceEquals(entry.StackObject, announced));
        Assert.Equal(ZoneType.Graveyard, removal.Zone);
        Assert.Equal(ZoneType.Battlefield, artifact.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ResolvesOnlyIfAtLeastOneTargetRemainsLegal(int seats, bool protectBoth)
    {
        using var game = Table(seats);
        var first = game.Place(game.Bob, "Ornithopter");
        var second = game.Place(game.Bob, "Memnite");
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([first, second]);
        var spell = await ScenarioKit.CastForX(game, game.Alice, removal, 2, "2R");
        var resolved = game.Record<StackObjectResolvedEvent>();

        await ScenarioKit.Cast(game, game.Bob, "Blossoming Defense", "G", first);
        if (protectBoth) await ScenarioKit.Cast(game, game.Bob, "Blossoming Defense", "G", second);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(protectBoth ? ZoneType.Battlefield : ZoneType.Graveyard, second.Zone);
        Assert.Equal(!protectBoth, resolved.Any(entry => ReferenceEquals(entry.StackObject, spell)));
    }

    /// <summary>CR 601.2c, 702.11b: what can't be targeted is not counted, so a greater X is refused.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HexproofArtifactsDoNotRaiseTheLargestX(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Bob, "Leonin Abunas");
        game.Place(game.Bob, "Mind Stone");
        var own = game.Place(game.Alice, "Memnite");
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, "3R");
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueX(1);
        game.Script(game.Alice).QueueTargets([own]);

        Assert.True(await game.CastAsync(game.Alice, removal));
        Assert.Equal(1, Assert.IsType<Spell>(game.Services.Stack.Top).ChosenX);
        Assert.Equal([own], Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
    }

    /// <summary>CR 601.2c, 601.2g, 608.2b: a target sacrificed for the spell's own mana leaves the cast legal and is
    /// an illegal target as the spell resolves.</summary>
    [Theory]
    [InlineData(1, "R")]
    [InlineData(2, "1R")]
    public async Task ATargetSacrificedForManaLeavesTheSpellCast(int x, string mana)
    {
        using var game = Table(4);
        var petal = game.Place(game.Alice, "Lotus Petal");
        var other = game.Place(game.Bob, "Ornithopter");
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        game.Script(game.Alice).QueueTargets(x == 1 ? [petal] : [petal, other]);
        game.Script(game.Alice).QueueManaFrom(petal);
        var spell = await ScenarioKit.CastForX(game, game.Alice, removal, x, mana);
        Assert.Equal(ZoneType.Graveyard, petal.Zone);
        var resolved = game.Record<StackObjectResolvedEvent>();
        await game.ResolveAsync();

        Assert.Equal(x == 2, resolved.Any(entry => ReferenceEquals(entry.StackObject, spell)));
        Assert.Equal(x == 2 ? ZoneType.Graveyard : ZoneType.Battlefield, other.Zone);
        Assert.Equal(ZoneType.Graveyard, removal.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IndestructibleStaysAndReplacementExilesTheStolenTarget(int seats)
    {
        using var game = Table(seats);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var indestructible = game.Place(game.Bob, "Darksteel Citadel");
        var stolen = (Permanent)game.Place(game.Bob, "Ornithopter");
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([indestructible, stolen]);
        await ScenarioKit.CastForX(game, game.Alice, removal, 2, "2R");

        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Alice));
        Assert.Same(game.Alice, stolen.Controller);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, indestructible.Zone);
        Assert.Contains(stolen, game.Bob.Zones.Exile.GetCards());
        Assert.DoesNotContain(stolen, game.Alice.Zones.Exile.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task ACopyKeepsXAndTakesExactlyTwoNewTargets(int seats)
    {
        using var game = Table(seats);
        var first = game.Place(game.Bob, "Sol Ring");
        var second = game.Place(game.Bob, "Mind Stone");
        var copyFirst = game.Place(game.Alice, "Ornithopter");
        var copySecond = game.Place(game.Alice, "Memnite");
        var untouched = game.Place(game.Alice, "Darksteel Citadel");
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([first, second]);
        var original = await ScenarioKit.CastForX(game, game.Alice, removal, 2, "2R");
        game.Script(game.Bob).QueueTargets([original]);
        game.Script(game.Bob).QueueTargets([copyFirst]);
        game.Script(game.Bob).QueueTargets([copySecond]);
        await ScenarioKit.Cast(game, game.Bob, "Twincast", "UU");

        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Bob));

        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(copy.IsCopy);
        Assert.Equal(2, copy.ChosenX);
        Assert.Equal(new object[] { copyFirst, copySecond }, Assert.Single(copy.AnnouncedTargets!));
        var slot = Assert.Single(copy.RetargetRequests!)!;
        Assert.Equal(2, slot.MinTargets);
        Assert.Equal(2, slot.MaxTargets);
        Assert.Equal(0, game.Bob.ManaPool.Total);
        await game.ResolveAsync();

        Assert.All(new[] { first, second, copyFirst, copySecond }, target => Assert.Equal(ZoneType.Graveyard, target.Zone));
        Assert.Equal(ZoneType.Battlefield, untouched.Zone);
    }

    [Fact]
    public async Task AnUnpaidXLeavesTheCardInHandAndArtifactsOnTheBattlefield()
    {
        using var game = Table(2);
        var tax = game.Place(game.Alice, "Sphere of Resistance");
        var first = game.Place(game.Bob, "Ornithopter");
        var second = game.Place(game.Bob, "Memnite");
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueTargets([first, second]);

        Assert.False(await game.CastAsync(game.Alice, removal));
        Assert.Equal(ZoneType.Hand, removal.Zone);
        Assert.All(new[] { tax, first, second }, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
        Assert.Null(game.Services.Stack.Top);
    }

    [Theory]
    [InlineData(2, false, "2R", 1)]
    [InlineData(4, true, "4R", 2)]
    public async Task BotsLimitXByManaAndOpposingArtifacts(int seats, bool client, string mana, int expected)
    {
        using var game = Table(seats);
        var tax = game.Place(game.Alice, "Sphere of Resistance");
        var own = game.Place(game.Alice, "Ornithopter");
        var opposing = new[] { game.Place(game.Bob, "Ornithopter"), game.Place(game.Bob, "Memnite") };
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        Assert.True(await game.CastAsync(game.Alice, removal));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(expected, spell.ChosenX);
        var picks = Assert.Single(spell.AnnouncedTargets!);
        Assert.Equal(expected, picks.Count);
        Assert.All(picks, target => Assert.Contains(target, opposing.Cast<object>()));
        await game.ResolveAsync();

        Assert.Equal(expected, opposing.Count(card => card.Zone == ZoneType.Graveyard));
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Battlefield, tax.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsBackOutWhenTheAnnouncedCountWouldRequireTheirOwnArtifact(bool client)
    {
        using var game = Table(2);
        var own = game.Place(game.Alice, "Ornithopter");
        var opposing = game.Place(game.Bob, "Memnite");
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        var agent = game.Script(game.Alice);
        agent.QueueX(2);
        agent.OtherTargets = request => bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();

        Assert.False(await game.CastAsync(game.Alice, removal));
        Assert.Equal(ZoneType.Hand, removal.Zone);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Battlefield, opposing.Zone);
    }

    [Fact]
    public async Task AStackedSpellKeepsItsCountInANestedFork()
    {
        using var game = Table(4);
        var first = game.Place(game.Bob, "Mind Stone");
        var second = game.Place(game.Bob, "Ornithopter");
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([first, second]);
        await ScenarioKit.CastForX(game, game.Alice, removal, 2, "2R");

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        foreach (var branch in new[] { nested, fork })
        {
            Assert.True(branch.State.IsComplete);
            var copy = Assert.IsType<Spell>(branch.Game.Services.Stack.Top);
            Assert.Equal(2, copy.ChosenX);
            Assert.Equal(2, Assert.Single(copy.RetargetRequests!)!.MinTargets);
            using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
            Assert.Equal(2, branch.Game.Players[1].Zones.Graveyard.Count);
        }

        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
        Assert.Equal(ZoneType.Stack, removal.Zone);

        static SandboxGame Fork(Majik.Core.Game.Game source) => SandboxGame.From(source.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, source.Services.Stack, source.Services.TurnState,
            EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task OneRequestCanSelectAHundredLegalArtifacts()
    {
        using var game = Table(4);
        var artifacts = Enumerable.Range(0, 100).Select(i => game.Place(game.Players[1 + i % 3], "Ornithopter")).ToArray();
        var removal = game.Place(game.Alice, Name, ZoneType.Hand);
        game.Script(game.Alice).QueueTargets(artifacts);

        var spell = await ScenarioKit.CastForX(game, game.Alice, removal, 100, "100R");
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(100, request.LegalCandidates.Count);
        Assert.Equal(100, Assert.Single(spell.AnnouncedTargets!).Count);
        await game.ResolveAsync();
        Assert.All(artifacts, target => Assert.Equal(ZoneType.Graveyard, target.Zone));
    }

    private static TestGame Table(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var game = new TestGame();
        game.SetTurn(game.Alice);
        return game;
    }
}
