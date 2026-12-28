using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class CopiesForOtherPlayersInAGameTests
{
    private const string SpellName = "Fractured Identity";
    private const string Family = "line.spell-instruction";
    private const string Row = ExileThenCopySpellGame.Partition;

    [Fact]
    public void TheSpellRowDoesNotReadExileWithASourceDuration()
    {
        var spell = EmbeddedCardRepository.Shared.GetByName(SpellName)!;
        var text = SliceInfo.Lower(spell.OracleText!);
        var phrase = new Phrase(text.Insert(text.IndexOf('.'), " until this artifact leaves the battlefield"))
        {
            Card = new CardEntity { Name = "Fixture", TypeLine = "Artifact" },
        };
        var session = Grammar.Engine.Start(phrase.Card);

        var exile = phrase with { Text = phrase.Text[..phrase.Text.IndexOf('.')] };
        Assert.NotNull(new ExileEffectFamily().Read(exile, Grammar.Engine.Start(phrase.Card))?.UntilSourceLeaves);
        Assert.Null(new ExileThenCopySpellRow().Read(phrase, session));
        Assert.Empty(session.Targets);
    }

    [Fact]
    public async Task CopiesUseXZeroOnEntryAndInTheBotsForecast()
    {
        using var game = Table(2);
        game.SetTurn(game.Bob);
        var original = (Permanent)game.Place(game.Bob, "Walking Ballista", ZoneType.Hand);
        await ScenarioKit.CastForX(game, game.Bob, original, 3, "6");
        await game.ResolveAsync();
        Assert.Equal(3, original.Counters.Count(CounterType.PlusOnePlusOne));

        game.SetTurn(game.Alice);
        var spell = (Card)game.Place(game.Alice, SpellName, ZoneType.Hand);
        var instructions = Assert.IsType<EffectDef.ExileThenCopy>(Assert.Single(spell.Definition!.Faces).Spell!.Effect);
        var worth = TokenCopyPolicy.Worth(instructions, game.Context(game.Alice), _ => [original]);
        // CR 107.3m, 707.2: the shared forecast values removal of the 3/3 and a copy with printed power and mana value 0.
        Assert.Equal(ModeJudge.BoardWorth(original) + 1, Assert.IsType<double>(worth), precision: 10);
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, "3WU");
        Assert.True(await game.CastAsync(game.Alice, spell, original));
        await game.ResolveAsync();

        var entry = Assert.Single(moves, move => move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } });
        var copy = Assert.IsAssignableFrom<Permanent>(entry.Card);
        Assert.Equal(0, CurrentCharacteristics.ManaValue(copy));
        Assert.Equal(0, copy.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(ZoneType.Exile, original.Zone);
        Assert.Empty(Tokens(game.Alice)); // CR 704.5f.
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    [SecondEffectCase]
    public async Task EachPlayerExceptTheLastControllerCreatesACopy(int seats)
    {
        using var game = Table(seats);
        var original = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);
        game.Services.Effects.Register(ControlEffects.Gain(original, game.Bob));
        var moves = game.Record<CardMovedEvent>();

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, original.Zone);
        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }).ToArray();
        Assert.Equal(seats - 1, entries.Length);
        Assert.Equal(game.Players.Where(player => player != game.Bob), entries.Select(move => move.Card.Controller));
        Assert.All(entries, move =>
        {
            Assert.Equal("Grizzly Bears", move.Card.Name);
            Assert.Same(move.Card.Owner, move.Card.Controller);
            Assert.False(Assert.IsAssignableFrom<Permanent>(move.Card).IsPhasedOut);
        });
        if (seats == 4) Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    [SecondEffectCase]
    public Task TheCopiedSpellExilesOnlyOnce() =>
        new ExileThenCopySpellGame().Play(SpellName, Variant.Copy, 4);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    [SecondEffectCase]
    public async Task ARedirectedExileStillCopiesTheOriginal(bool doubleCopies)
    {
        using var game = Table(4);
        if (doubleCopies) await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var legendary = (Permanent)game.Place(game.Bob, "Isamaru, Hound of Konda");
        legendary.Counters.Add(CounterType.PlusOnePlusOne, 3);
        legendary.Tap();
        var aura = (Permanent)game.Place(game.Bob, "Unholy Strength");
        aura.AttachTo(legendary);
        game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, legendary) && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Hand }));
        var entries = game.Record<CardMovedEvent>();

        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", legendary);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, legendary.Zone);
        var made = entries.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true })
            .Select(move => (Permanent)move.Card).ToArray();
        var aliceCopies = doubleCopies ? 2 : 1;
        Assert.Equal(Enumerable.Repeat(game.Alice, aliceCopies).Concat([game.Carol, game.Players[3]]),
            made.Select(token => token.Owner));
        Assert.All(made, token =>
        {
            Assert.Equal("Isamaru, Hound of Konda", token.Name);
            Assert.Contains(CardSupertype.Legendary, token.Supertypes);
            Assert.Equal(0, token.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(2, token.GetEffectivePower());
            Assert.False(token.IsTapped);
        });
        Assert.Single(Tokens(game.Alice));
        Assert.Single(Tokens(game.Carol));
        Assert.Single(Tokens(game.Players[3]));
    }

    [Fact]
    public async Task ATargetThatLeavesAndReturnsIsIllegal()
    {
        using var game = Table(4);
        var original = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);
        await ScenarioKit.Cast(game, game.Bob, "Flicker of Fate", "1W", original);

        await game.ResolveAsync();

        Assert.True(original.IsPresentOnBattlefield);
        Assert.Empty(game.Players.SelectMany(Tokens));
    }

    [Fact]
    public async Task CreatorsChooseAuraHostsInTurnOrderBeforeAnyCopyEnters()
    {
        using var game = Table(4);
        var original = (Permanent)game.Place(game.Bob, "Unholy Strength");
        var alice = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var carol = game.Place(game.Carol, "Serra Angel");
        var dave = game.Place(game.Players[3], "Hill Giant");
        original.AttachTo(alice);
        var asks = new List<Player>();
        var hosts = new[] { (game.Alice, alice), (game.Carol, carol), (game.Players[3], dave) };
        foreach (var (player, host) in hosts)
            game.Script(player).QueueFromPile(options =>
            {
                Assert.Empty(game.Players.SelectMany(Tokens));
                asks.Add(player);
                return Assert.Single(options, choice => choice == host);
            });

        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);
        await game.ResolveAsync();

        Assert.Equal(hosts.Select(entry => entry.Item1), asks);
        foreach (var (player, host) in hosts) Assert.Same(host, Assert.Single(Tokens(player)).AttachedTo);
        Assert.Empty(Tokens(game.Bob));
    }

    [Fact]
    public async Task AnAuraWithoutAHostCannotEnter()
    {
        using var game = Table(2);
        var original = (Permanent)game.Place(game.Bob, "Cartouche of Knowledge");
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        original.AttachTo(host);
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, original.Zone);
        Assert.Empty(Tokens(game.Alice));
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task APhasedOutTargetStopsTheSpell()
    {
        using var game = Table(4);
        var original = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);
        await ScenarioKit.Cast(game, game.Bob, "Reality Ripple", "1U", original);
        await game.ResolveAsync();

        Assert.True(original.IsPhasedOut);
        Assert.Equal(ZoneType.Battlefield, original.Zone);
        Assert.Empty(game.Players.SelectMany(Tokens));

        var later = game.Place(game.Alice, SpellName, ZoneType.Hand);
        var targetPrompts = game.Script(game.Alice).TargetRequestsSeen;
        var previousPrompts = targetPrompts.Count;
        game.AddMana(game.Alice, "3WU");
        Assert.False(await game.CastAsync(game.Alice, later, original));
        Assert.All(targetPrompts.Skip(previousPrompts), prompt => Assert.DoesNotContain(original, prompt.LegalCandidates));
        Assert.Equal(ZoneType.Hand, later.Zone);
    }

    [Fact]
    public async Task ACommanderCanReturnToCommandAndItsCopyIsAnOrdinaryToken()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            bob: new TestSeat(Commanders: ["Ragavan, Nimble Pilferer"]));
        var commander = game.Enter(game.Bob, game.CommandersOf(game.Bob)[0]);
        game.Script(game.Bob).QueueYesNo(true);
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", commander);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Command, commander.Zone);
        var token = Assert.Single(Tokens(game.Alice));
        Assert.Equal(commander.Name, token.Name);
        Assert.False(game.Game.Commanders.IsCommander(token));
        Assert.Empty(Tokens(game.Bob));
    }

    [Fact]
    public async Task AStolenTokenKeepsItsCopiableExceptionAndEntryAbility()
    {
        using var game = Table(4);
        game.SetTurn(game.Bob);
        var printed = game.Place(game.Bob, "Elvish Visionary");
        await ScenarioKit.Cast(game, game.Bob, "Irenicus's Vile Duplication", "3U", printed);
        await game.ResolveAsync();
        var original = Assert.Single(Tokens(game.Bob));
        original.Counters.Add(CounterType.PlusOnePlusOne, 3);
        var hands = game.Players.Select(player => player.Zones.Hand.Count).ToArray();
        game.Services.Effects.Register(ControlEffects.Gain(original, game.Carol));
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);
        await game.ResolveAsync();

        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            if (player == game.Carol)
            {
                Assert.Empty(Tokens(player));
                Assert.Equal(hands[i], player.Zones.Hand.Count);
                continue;
            }
            var copy = Assert.Single(Tokens(player));
            Assert.Equal("Elvish Visionary", copy.Name);
            Assert.True(copy.HasEffectiveKeyword("Flying"));
            Assert.Equal(1, copy.GetEffectivePower());
            Assert.Equal(hands[i] + 1, player.Zones.Hand.Count);
        }
    }

    [Fact]
    public async Task EachCopyAppliesItsOwnEntryCounters()
    {
        using var game = Table(4);
        var original = (Permanent)game.Place(game.Bob, "Triskelion");
        original.Counters.Add(CounterType.PlusOnePlusOne, 7);
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);
        await game.ResolveAsync();

        var copies = game.Players.SelectMany(Tokens).ToArray();
        Assert.Equal(3, copies.Length);
        Assert.All(copies, copy => Assert.Equal(3, copy.Counters.Count(CounterType.PlusOnePlusOne)));
    }

    [Fact]
    public async Task EachCopyCanMakeItsOwnAsItEntersChoice()
    {
        using var game = Table(4);
        game.Script(game.Bob).QueueCardName("Forest");
        var original = await game.EnterAsync(game.Bob, "Pithing Needle");
        var names = new[] { (game.Alice, "Sol Ring"), (game.Carol, "Expedition Map"), (game.Players[3], "Devoted Druid") };
        foreach (var (player, name) in names) game.Script(player).QueueCardName(name);
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);
        await game.ResolveAsync();

        foreach (var (player, name) in names) Assert.Equal(name, Assert.Single(Tokens(player)).ChoicesMade?.CardName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsTakeTheStrongestOpponentsThreat(bool client)
    {
        using var game = Table(4);
        var yours = game.Place(game.Alice, "Colossal Dreadmaw");
        var threat = game.Place(game.Bob, "Serra Angel");
        var other = game.Place(game.Carol, "Grizzly Bears");
        game.Place(game.Players[3], "Ornithopter");
        foreach (var land in new[] { "Plains", "Island", "Wastes", "Wastes", "Wastes" }) game.Place(game.Alice, land);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, SpellName, ZoneType.Hand);
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", 71, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);

        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(spell, action.Card);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, threat.Zone);
        Assert.Equal(ZoneType.Battlefield, yours.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
        Assert.Equal("Serra Angel", Assert.Single(Tokens(game.Alice)).Name);
    }

    private static IEnumerable<Permanent> Tokens(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken);

    private static TestGame Table(int seats) => new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
        seats == 4 ? new TestSeat(Deck: ScenarioKit.Library) : null, dave: seats == 4 ? new TestSeat(Deck: ScenarioKit.Library) : null);
}
