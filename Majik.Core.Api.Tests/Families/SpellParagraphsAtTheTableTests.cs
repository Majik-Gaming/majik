using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A spell made of several paragraphs (<see cref="SpellParagraphs"/>) away from its plain cast: in a copy of the game,
/// in a saved game played again, when a player leaves, copied with new targets, and cast or cycled another way.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class SpellParagraphsAtTheTableTests
{
    private const string Slay = "Slay";
    private const string Twice = "Destroy target creature.\nExile target nonland permanent.\nDraw a card.";

    private static Card Fixture(TestGame game, string text)
    {
        var row = new CardEntity { Name = "Zz Fixture Spell", TypeLine = "Instant", OracleText = text, ManaCost = "{B}", Layout = "normal" };
        var generated = DefinitionGenerator.Generate(row);
        generated.Refusals.Should().BeEmpty();
        return (Card)game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice), ZoneType.Hand);
    }

    // CR 608.2c: a copy of the game taken with the spell on the stack resolves both paragraphs there, and the game copied is untouched.
    [Fact]
    public async Task AForkResolvesEachParagraph_AndLeavesTheGameAlone()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var bears = game.Place(game.Dave, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, Slay, "2B", bears);

        var fork = Fork(game.Game);
        foreach (var copy in new[] { Fork(fork.Game), fork })
        {
            using var run = copy.Driver.Open();
            var you = copy.Game.Players[0];
            var hand = you.Zones.Hand.Count;
            await copy.Driver.PriorityRoundAsync();
            copy.State.CardMap[bears.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
            you.Zones.Hand.Count.Should().Be(hand + 1);
            copy.Game.Services.Stack.IsEmpty.Should().BeTrue();
        }

        bears.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.Count.Should().Be(1);
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static LiveTable Table()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Slay], Battlefield: ["Swamp", "Swamp", "Swamp"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat(Battlefield: ["Hill Giant"]), new Seat(Battlefield: ["Llanowar Elves"]));
        table.KeepOpeningHands = true;
        return table;
    }

    // A game saved at every prompt while the spell is cast and resolved, played again from each, ends the same.
    [Fact]
    public async Task ASavedGameReplaysTheSpell_FromEveryPrompt()
    {
        var table = Table();
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Slay);
        var bears = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(bears.InstanceId);
        var saves = new List<(GameSnapshot Save, ZoneType Spell, ZoneType Bears, int Hand, int Library)>();
        table.Observe = _ => saves.Add((live.SaveSnapshot(), spell.Zone, bears.Zone,
            table.Alice.Zones.Hand.Count, table.Alice.Zones.Library.Count));

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard);
        saves.Should().Contain(s => s.Spell == ZoneType.Stack).And.Contain(s => s.Bears == ZoneType.Graveyard);
        var hand = saves.Last(s => s.Spell == ZoneType.Stack).Hand;
        saves.First(s => s.Bears == ZoneType.Graveyard).Hand.Should().Be(hand + 1, "the draw follows the destruction");
        // The prompts around the spell: from the last before it is cast to the first after it resolved.
        var from = Math.Max(0, saves.FindIndex(s => s.Spell == ZoneType.Stack) - 3);
        var to = saves.FindIndex(s => s.Bears == ZoneType.Graveyard);
        foreach (var (save, spellZone, bearsZone, hands, library) in saves.GetRange(from, to - from + 1))
        {
            using var replay = await GameFacade.FromSnapshot(
                JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!, () => Table().Facade).WaitAsync(HangGuard.Bound);
            Where(replay, Slay).Should().Be(spellZone);
            Where(replay, "Grizzly Bears").Should().Be(bearsZone);
            replay.Alice.Zones.Hand.Count.Should().Be(hands);
            replay.Alice.Zones.Library.Count.Should().Be(library);
        }
    }

    private static ZoneType Where(GameFacade game, string name) =>
        game.LiveStack.GetAll().OfType<Majik.Core.Spells.Spell>().Any(s => s.Card.Name == name) ? ZoneType.Stack
            : game.Seats.SelectMany(p => new[] { ZoneType.Hand, ZoneType.Battlefield, ZoneType.Graveyard, ZoneType.Exile }
                .Where(zone => p.Zones.GetZone(zone).GetCards().Any(c => c.Name == name))).Single();

    // CR 800.4a, 608.2b: with four seats, whoever leaves takes their permanents. The only target gone, nothing is done; another
    // player's departure changes nothing for the spell; its controller's takes the spell away.
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(0, false)]
    public async Task APlayerLeavesWithTheSpellOnTheStack(int leaver, bool acts)
    {
        var table = Table();
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Slay);
        var bears = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(bears.InstanceId);
        var drawn = new List<CardDrawnEvent>();
        Task? leaving = null;
        table.Observe = _ =>
        {
            if (leaving is not null || spell.Zone != ZoneType.Stack || facade.LiveStack.IsEmpty) return;
            facade.EventBus.Subscribe<CardDrawnEvent>(e => drawn.Add(e));
        };
        table.CancelPrompt = prompt =>
        {
            if (leaving is not null || facade.LiveStack.IsEmpty || prompt.PlayerId != facade.Seats[leaver].Id
                || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return false;
            leaving = facade.ConcedeAsync(facade.Seats[leaver].Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell))).WaitAsync(HangGuard.Bound);
        await leaving!.WaitAsync(HangGuard.Bound);

        table.Problems.Should().BeEmpty();
        facade.Seats[leaver].HasLost.Should().BeTrue();
        facade.LiveStack.IsEmpty.Should().BeTrue();
        drawn.Where(d => d.Player == table.Alice).Select(d => d.Card).Distinct().Should().HaveCount(acts ? 1 : 0);
        if (leaver != 1) bears.Zone.Should().Be(acts ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 707.10c: a copy's controller may choose new targets, one slot at a time, and each paragraph follows its own slot.
    [Fact]
    public async Task ACopyOfTwoTargetedParagraphs_TakesANewTargetForEach()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var spell = Fixture(game, Twice);
        var (first, second) = (game.Place(game.Bob, "Grizzly Bears"), game.Place(game.Carol, "Glorious Anthem"));
        var (newFirst, newSecond) = (game.Place(game.Alice, "Hill Giant"), game.Place(game.Dave, "Mind Stone"));
        game.AddMana(game.Alice, "B");
        (await game.CastAsync(game.Alice, spell, first, second)).Should().BeTrue();
        var drawn = game.Record<CardDrawnEvent>();
        var original = game.Services.Stack.GetAll().Single();
        var copier = game.Place(game.Bob, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        game.Script(game.Bob).QueueTargets([original]);
        game.Script(game.Bob).QueueTargets([newFirst]);
        game.Script(game.Bob).QueueTargets([newSecond]);
        (await game.CastAsync(game.Bob, copier)).Should().BeTrue();

        await game.ResolveAsync();

        newFirst.Zone.Should().Be(ZoneType.Graveyard);
        newSecond.Zone.Should().Be(ZoneType.Exile);
        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Exile);
        drawn.Select(d => d.Player).Should().Equal(game.Bob, game.Alice);
    }

    // The same with a card of the pool: its one target is changed, and both controllers draw.
    [Fact]
    public async Task ACopyOfSlay_WithANewTarget_DestroysIt_AndEachControllerDraws()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var (bears, elves) = (game.Place(game.Bob, "Grizzly Bears"), game.Place(game.Alice, "Llanowar Elves"));
        var drawn = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, game.Alice, Slay, "2B", bears);
        var copier = game.Place(game.Bob, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        game.Script(game.Bob).QueueTargets([game.Services.Stack.GetAll().Single()]);
        game.Script(game.Bob).QueueTargets([elves]);
        (await game.CastAsync(game.Bob, copier)).Should().BeTrue();

        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        elves.Zone.Should().Be(ZoneType.Graveyard);
        drawn.Select(d => d.Player).Should().Equal(game.Bob, game.Alice);
    }

    // CR 702.34a: cast from the graveyard with a granted flashback, both paragraphs are done once and the card is exiled.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CastWithFlashback_EveryParagraphIsDone_AndTheCardIsExiled(bool targetLeaves)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        var slay = (Card)game.Place(you, Slay, ZoneType.Graveyard);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, you, "Snapcaster Mage", "1U");
        game.Script(you).QueueTargets([slay]);
        await game.ResolveAsync();
        game.AddMana(you, "2B".Replace("2", "CC", StringComparison.Ordinal));
        var drawn = game.Record<CardDrawnEvent>();
        var way = PlayPermissions.Casts(you, game.Players, you, 1).Single(w => w.Card == slay).Cost;
        game.Script(you).QueueTargets([bears]);
        (await game.ActAsync(you, new PriorityAction.CastSpell(slay, [], AlternativeCost: way))).Should().BeTrue();
        if (targetLeaves) game.Leave(bears, ZoneType.Hand);

        await game.ResolveAsync();

        bears.Zone.Should().Be(targetLeaves ? ZoneType.Hand : ZoneType.Graveyard);
        drawn.Should().HaveCount(targetLeaves ? 0 : 1);
        slay.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 702.29a: cycling the card draws one and does none of its paragraphs; cast, it does them all.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BesideCycling_TheParagraphsAreTheSpellsAlone(bool cycle)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        var spell = Fixture(game, Twice + "\nCycling {2}");
        var (first, second) = (game.Place(game.Bob, "Grizzly Bears"), game.Place(game.Bob, "Glorious Anthem"));
        var drawn = game.Record<CardDrawnEvent>();
        if (cycle)
        {
            game.AddMana(you, "CC");
            (await game.ActivateAsync(you, spell.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        }
        else
        {
            game.AddMana(you, "B");
            (await game.CastAsync(you, spell, first, second)).Should().BeTrue();
        }

        await game.ResolveAsync();

        drawn.Should().ContainSingle();
        first.Zone.Should().Be(cycle ? ZoneType.Battlefield : ZoneType.Graveyard);
        second.Zone.Should().Be(cycle ? ZoneType.Battlefield : ZoneType.Exile);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }
}
