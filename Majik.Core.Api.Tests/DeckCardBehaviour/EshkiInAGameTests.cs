using System.Collections.Immutable;
using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class EshkiInAGameTests
{
    private const string Eshki = "Eshki, Temur's Roar";
    private const string Commander = "Isamaru, Hound of Konda";

    [Theory]
    [InlineData("Station\n8+ | Flying", false)]
    [InlineData("STATION 3", false)]
    [InlineData("Station\n8+ | Flying", true)]
    [InlineData("STATION 3", true)]
    public async Task OracleBinderOnlyInstallsTheCastPowerSequenceOutsideTheStationSection(string station, bool beforeStation)
    {
        const string name = "Skyward";
        const string line = "Whenever you cast a creature spell, put a +1/+1 counter on Skyward. "
            + "If that spell's power is 4 or greater, draw a card. "
            + "If that spell's power is 6 or greater, Skyward deals damage equal to Skyward's power to each opponent.";
        var row = new CardEntity
        {
            Name = name, TypeLine = "Legendary Artifact — Spacecraft", Layout = "normal",
            OracleText = beforeStation ? $"{line}\n{station}" : $"{station}\n{line}",
        };
        using var game = new TestGame(new(Deck: ["Forest"]), carol: new());
        var source = (Permanent)DefinitionBuild.Build(
            CardDefinition.Artifact(name, "{2}").WithSubtypes(CardSubtype.Spacecraft).Build(), game.Alice);
        var bound = OracleTriggeredAbilityBinder.Bind(source, row, game.Alice, game.Players, game.Services.EventBus).ToArray();
        foreach (var ability in bound) source.AddAbility(ability);
        game.Place(game.Alice, source);
        var draws = game.Record<CardDrawnEvent>();
        Assert.Equal(0, source.Counters.Count(CounterType.Charge));

        await Cast(game, game.Alice, "Craw Wurm", "4GG");
        await game.ResolveAsync();

        var expected = beforeStation ? 1 : 0;
        Assert.Equal(expected, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(expected, draws.Count);
        Assert.Equal(expected, bound.Length);
        Assert.Equal(0, source.Counters.Count(CounterType.Charge));
    }

    [Theory]
    [InlineData("Hill Giant", "3R", 0, 0)]
    [InlineData("Rumbling Baloth", "2GG", 1, 0)]
    [InlineData("Spined Wurm", "4G", 1, 0)]
    [InlineData("Craw Wurm", "4GG", 1, 3)]
    [InlineData("Gigantosaurus", "GGGGG", 1, 3)]
    public async Task OnEachSideOfBothThresholds(string creature, string mana, int expectedDraws, int expectedDamage)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island"]));
        var source = (Permanent)game.Place(game.Alice, Eshki);
        var draws = game.Record<CardDrawnEvent>();
        var hits = game.Record<DamageDealtEvent>();

        var spell = await Cast(game, game.Alice, creature, mana);
        Assert.Equal(ZoneType.Stack, spell.Zone);
        Assert.Empty(draws);
        Assert.Empty(hits);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));

        await game.ResolveAsync();

        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(3, source.GetEffectivePower());
        Assert.Equal(expectedDraws, draws.Count);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(20 - expectedDamage, game.Bob.LifeTotal);
        if (expectedDamage == 0) Assert.Empty(hits);
        else
        {
            var hit = Assert.Single(hits);
            Assert.Same(source, hit.SourceCard);
            Assert.Same(game.Bob, hit.TargetPlayer);
            Assert.Equal(expectedDamage, hit.Amount);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCompleteCardIsAdmittedAndPaysCommanderTax(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        var deck = new DeckListEntry[] { new(Eshki, 1, IsCommander: true), new("Forest", 97), new("Island", 1), new("Mountain", 1) };
        Assert.Empty(CardPlayability.RefusedIn([Eshki], repository, seats));
        Assert.Empty(DeckCheck.Problems(deck, [], GameFormat.Commander, repository, seats));

        var owner = new TestSeat(Deck: deck.Where(row => !row.IsCommander)
            .SelectMany(row => Enumerable.Repeat(row.Name, row.Count)).ToArray(), Commanders: [Eshki]);
        var opponent = new TestSeat(Deck: Enumerable.Repeat("Plains", 99).ToArray(), Commanders: [Commander]);
        var extra = seats == 4 ? opponent : null;
        using var game = new TestGame(owner, opponent, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var card = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.CommandersOf(game.Alice)));

        var first = CastOptions.Candidates(game.Alice, game.Context(game.Alice)).Single(option => option.Card == card);
        Assert.Equal(ManaCost.Parse("GUR").ToBraceString(), first.ManaCost.ToBraceString());
        game.AddMana(game.Alice, "GUR");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Single(card.Abilities.OfType<TriggeredAbility>());
        Assert.Equal(0, card.Counters.Count(CounterType.PlusOnePlusOne));
        game.Leave(card, ZoneType.Command);

        var second = CastOptions.Candidates(game.Alice, game.Context(game.Alice)).Single(option => option.Card == card);
        Assert.Equal(ManaCost.Parse("2GUR").ToBraceString(), second.ManaCost.ToBraceString());
        game.AddMana(game.Alice, "2GUR");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Equal(0, game.Alice.ManaPool.Total);
        Assert.Equal(0, card.Counters.Count(CounterType.PlusOnePlusOne));

        await Cast(game, game.Alice, "Craw Wurm", "4GG");
        await game.ResolveAsync();
        Assert.Equal(1, card.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.All(game.Players.Skip(1), player => Assert.Equal(37, player.LifeTotal));
        var commandId = game.Game.Commanders.Of(game.Alice).Single().Card;
        Assert.Equal(2, game.Game.Commanders.CastsFromCommandZone(commandId, game.Alice.Id));
        Assert.All(game.Players.Skip(1), player => Assert.Equal(0, game.Game.Commanders.CombatDamageDealt(commandId, player.Id)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDamageBatchUsesLiveOpponentsAndAppliesPrevention(bool carolLeft)
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1);
        using var game = new TestGame(new(Deck: ["Forest"]), carol: new(), dave: new(), seatTeams: teams);
        var source = (Permanent)game.Place(game.Alice, Eshki);
        if (carolLeft)
        {
            game.Game.Leave(game.Carol, LeaveReason.Conceded);
            await game.ResolveAsync();
        }
        var shield = new PreventNextNDamageToAnyTargetShield(2);
        game.Services.Replacements.Register(shield);
        var damage = game.Record<DamageDealtEvent>();
        var seen = new List<(int Carol, int Dave)>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ => seen.Add((game.Carol.LifeTotal, game.Players[3].LifeTotal)));

        await Cast(game, game.Alice, "Craw Wurm", "4GG");
        await game.ResolveAsync();

        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        var dave = game.Players[3];
        Assert.Equal(carolLeft ? [dave] : new[] { game.Carol, dave }, damage.Select(hit => hit.TargetPlayer));
        Assert.Equal(carolLeft ? [1] : new[] { 1, 3 }, damage.Select(hit => hit.Amount));
        Assert.All(damage, hit => Assert.Same(source, hit.SourceCard));
        Assert.All(seen, life => Assert.Equal((carolLeft ? 20 : 19, carolLeft ? 19 : 17), life));
    }

    [Fact]
    public async Task ControlChangingAfterTheCastKeepsTheOriginalYou()
    {
        using var game = new TestGame(new(Deck: ["Forest"]), carol: new());
        var source = (Permanent)game.Place(game.Alice, Eshki);
        await Cast(game, game.Alice, "Craw Wurm", "4GG");
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        Assert.Same(game.Bob, source.Controller);

        await game.ResolveAsync();

        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Single(game.Alice.Zones.Hand.GetCards());
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(17, game.Carol.LifeTotal);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task ProtectionReadsTheDepartureTypesOfTheDamageSource(bool returns, bool originalWasArtifact)
    {
        using var game = new TestGame(new(Deck: ["Forest"]), carol: new());
        var source = (Permanent)game.Place(game.Alice, Eshki);
        var coating = (Permanent)game.Place(game.Alice, "Liquimetal Coating");
        var protector = (Permanent)game.Place(game.Bob, "Forest");
        game.Services.Replacements.Register(new PreventDamageToPlayerFromCardTypeShield(protector, CardType.Artifact));
        var coat = Assert.Single(coating.EffectiveAbilities.OfType<ActivatedAbility>());
        if (originalWasArtifact)
        {
            Assert.True(await game.ActivateAsync(game.Alice, coat, source));
            await game.ResolveAsync();
            Assert.True(CurrentCharacteristics.HasType(source, CardType.Artifact));
        }
        var original = source.Ref;
        await Cast(game, game.Alice, "Craw Wurm", "4GG");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Leave(source, ZoneType.Exile);
        if (returns) await game.EnterAsync(game.Alice, source);
        if (!originalWasArtifact)
            Assert.True(await game.ActivateAsync(game.Alice, coat, source));
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        Assert.Equal(originalWasArtifact ? 20 : 18, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
        Assert.All(damage, hit => Assert.Equal(original, hit.ExplicitSource?.Object));
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public async Task CuriosityOnlyTriggersForTheEnchantedIncarnation(bool blink, int drawCount)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island", "Mountain"]), carol: new(), playersGame: true);
        var source = (Permanent)game.Place(game.Alice, Eshki);
        await Cast(game, game.Alice, "Craw Wurm", "4GG");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        if (blink)
        {
            game.Leave(source, ZoneType.Exile);
            await game.EnterAsync(game.Alice, source);
        }
        var curiosity = (Permanent)game.Place(game.Alice, "Curiosity");
        curiosity.AttachTo(source);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        var draws = game.Record<CardDrawnEvent>();

        await game.ResolveAsync();

        Assert.Equal(drawCount, draws.Count);
        Assert.Equal(blink ? 18 : 17, game.Bob.LifeTotal);
        Assert.Equal(blink ? 18 : 17, game.Carol.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PriorityAndFinishedSnapshotsReplayThePrintedTrigger(bool returned)
    {
        var table = Position();
        using var game = table.Facade;
        var wurm = table.In(table.Alice, ZoneType.Hand, "Craw Wurm");
        var remand = table.In(table.Bob, ZoneType.Hand, "Remand");
        GameSnapshot? whileCast = null;
        GameSnapshot? afterReturn = null;

        await table.RunAsync(prompt =>
        {
            if (game.LiveStack.Top is TriggeredAbility)
            {
                if (wurm.Zone == ZoneType.Stack) whileCast ??= game.SaveSnapshot();
                if (wurm.Zone == ZoneType.Hand) afterReturn ??= game.SaveSnapshot();
            }
            return whileCast is null && prompt.LegalActions?.CastableCardIds.Contains(wurm.InstanceId) == true
                ? LiveTable.Cast(wurm) : null;
        }, _ =>
        {
            if (!returned || remand.Zone != ZoneType.Hand || game.LiveStack.Top is not TriggeredAbility) return null;
            table.PreferTargets.Add(Assert.Single(game.LiveStack.GetAll().OfType<Spell>()).Id);
            return LiveTable.Cast(remand);
        });

        Assert.Empty(table.Problems);
        Assert.Equal(17, table.Bob.LifeTotal);
        using (var replay = await Replay(Assert.IsType<GameSnapshot>(whileCast)))
        {
            var firing = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            Assert.Equal(ZoneType.Stack, firing.TriggeringObject!.Card.Zone);
        }
        if (returned)
        {
            using var replay = await Replay(Assert.IsType<GameSnapshot>(afterReturn));
            var firing = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            Assert.Equal(ZoneType.Hand, firing.TriggeringObject!.Card.Zone);
            Assert.Equal(6, replay.Game.LastKnown(firing.TriggeringObject.Object)!.CastSpellPower);
        }
        using var completed = await Replay(game.SaveSnapshot());
        Assert.Equal(17, completed.Bob.LifeTotal);
        Assert.Empty(completed.LiveStack.GetAll());

        static LiveTable Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: ["Craw Wurm"], Battlefield: [Eshki, "Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]),
                new Seat(Hand: ["Remand"], Battlefield: ["Island", "Island"]));
            table.KeepOpeningHands = true;
            return table;
        }

        static Task<GameFacade> Replay(GameSnapshot snapshot) =>
            GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
    }

    [Fact]
    public async Task OnlyTheControllersCreatureCastsFireEvenDuringAnOpponentsTurn()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Eshki);
        var entered = (Permanent)game.Enter(game.Alice, "Craw Wurm");
        TokenFactory.CreateCopies(entered, game.Alice, zones: game.Services.Zones);
        await Cast(game, game.Alice, "Sol Ring", "1");
        await game.ResolveAsync();
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));

        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Hill Giant", "3R");
        await game.ResolveAsync();
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));

        await Cast(game, game.Alice, "Ambush Viper", "1G");
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task AReplacementOfTheDrawStillLeavesTheDamageInstruction()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]));
        var source = (Permanent)game.Place(game.Alice, Eshki);
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var milled = game.Alice.Zones.Library.GetCards().Take(5).ToArray();
        game.Script(game.Alice).QueueYesNo(true);

        await Cast(game, game.Alice, "Craw Wurm", "4GG");
        await game.ResolveAsync();

        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Same(imp, Assert.Single(game.Alice.Zones.Hand.GetCards()));
        Assert.All(milled, card => Assert.Contains(card, game.Alice.Zones.Graveyard.GetCards()));
        Assert.Equal(17, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitingAndStackedPrintedFiringsResolveInNestedForks(bool stacked)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island"]), carol: new());
        var source = (Permanent)game.Place(game.Alice, Eshki);
        await Cast(game, game.Alice, "Craw Wurm", "4GG");
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var fork = Copy(game.Game);
        var nested = Copy(fork.Game);

        foreach (var copy in new[] { fork, nested })
        {
            Assert.True(copy.State.IsComplete);
            using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(20, copy.Game.Players[0].LifeTotal);
            Assert.All(copy.Game.Players.Skip(1), player => Assert.Equal(17, player.LifeTotal));
            var bearer = copy.Game.Players[0].Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == Eshki);
            Assert.Equal(1, bearer.Counters.Count(CounterType.PlusOnePlusOne));
        }
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));

        static SandboxGame Copy(Majik.Core.Game.Game game) =>
            SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    private static async Task<Card> Cast(TestGame game, Majik.Core.Players.Player caster, string name, string mana)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, card));
        return card;
    }
}
