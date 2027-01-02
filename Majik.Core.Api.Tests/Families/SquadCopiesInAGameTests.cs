using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players.Agents;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "linked squad entry in real games")]
[PlaysFamily(PrintedSquadFamily.FamilyName)]
public sealed class SquadCopiesInAGameTests(ITestOutputHelper output)
{
    private const string Family = "line." + PrintedSquadFamily.FamilyName;
    internal const string Hullbreachers = "Imperial Hullbreachers";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame { get; } = CardLineGame.OfCard(async name =>
    {
        using var game = new TestGame(new(Deck: ["Plains", "Plains", "Plains"]));
        var original = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, name, ZoneType.Hand));
        foreach (var fodder in SacrificeInstructionGame.FodderForEntry(name, entrants: 3))
            game.Place(game.Alice, fodder);
        game.Script(game.Alice).OtherDeclarativeChoice = request => request.Intent == BotIntent.Sacrifice
            ? request.Candidates.OrderByDescending(option => option is ICard card && card.Name == SacrificeInstructionGame.EntryFodder)
                .Take(request.Min).ToArray()
            : null;
        var price = Assert.Single(original.PrintedSquad).Price;
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        await Cast(game, original, [2], ManaCost.Parse(original.GetEffectiveManaCost()).Combine(price.TimesFixed(2)).ToBraceString());
        await game.ResolveAsync();
        Assert.Collection(Copies(game.Alice, name), token => CheckCopy(original, token), token => CheckCopy(original, token));
    });

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline)]
    public async Task EveryPrintedManaPriceCreatesCopiesAndNeedsItsLine()
    {
        Assert.Empty(await FamilyAudit.RegisteredReadings(Family));
        var proof = ProofRunner.For(new PrintedSquadProof());
        foreach (var reading in proof.Cases)
        {
            Assert.True(await proof.KillsLineRemoval(reading));
            foreach (var mutant in proof.Mutations(reading))
                Assert.True(await proof.Kills(reading, mutant));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoPaymentsCreateTwoFullCopiesAtOnce(int seats)
    {
        using var game = Table(seats);
        var original = Fixture(game, SquadCreature("Squad entry fixture", "{2}{W}", "{2}")
            .WithKeyword("Flying").WithKeyword("Battle cry"));
        var moves = game.Record<CardMovedEvent>();
        await Cast(game, original, [2], "6W");
        await game.ResolveAsync();

        var tokens = Copies(game.Alice, original.Name);
        Assert.Equal(2, tokens.Length);
        Assert.All(tokens, token => CheckCopy(original, token));
        Assert.NotNull(Assert.Single(moves.Where(move => move.ToZone == ZoneType.Battlefield && tokens.Any(token => ReferenceEquals(token, move.Card)))
            .Select(move => move.Simultaneous).Distinct()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, Hullbreachers, "Squad")]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.DeclareBlockers))]
    public async Task HullbreachersFlyOverGroundBlockersAndEachBattleCryPumpsTheOtherTwo(int seats)
    {
        using var game = Table(seats);
        var original = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, Hullbreachers, ZoneType.Hand));
        var blocker = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Grizzly Bears"));
        game.Place(game.Alice, "Plains", ZoneType.Library);
        var hits = game.Record<CombatDamageDealtEvent>();
        await Cast(game, original, [2], "6W");
        await game.ResolveAsync();
        var tokens = Copies(game.Alice, Hullbreachers);
        Assert.Equal(2, tokens.Length);
        Assert.All(tokens, token => CheckCopy(original, token));
        Permanent[] crew = [original, .. tokens];
        Assert.All(crew, card =>
        {
            Assert.True(card.HasEffectiveKeyword("Flying"));
            Assert.True(card.HasEffectiveKeyword("Battle cry"));
            Assert.True(card.HasSummoningSickness);
        });

        game.Script(game.Alice).QueueAttackers(new CombatPlan([.. crew.Select(card => new AttackerDeclaration(card, game.Bob))]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, original)]));
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(8, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, blocker.Zone);
        Assert.All(crew, card => Assert.Equal(4, Assert.Single(hits, hit => ReferenceEquals(hit.SourceCard, card)).Amount));
    }

    [Fact]
    public async Task EqualPricesProduceSeparateBatchesAndCopiesCanHaveTheirOwnEntryTriggers()
    {
        using var game = Table(4);
        var original = Fixture(game, SquadCreature("Two squad instances", "{W}", "{2}", "{2}")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.GainLife(QuantityDef.Of(1)))));
        var batches = new List<int>();
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) => { batches.Add(intent.Count); return intent; }));
        await Cast(game, original, [1, 2], "6W");
        await game.ResolveAsync();

        Assert.Equal(new[] { 1, 2 }, batches.Order());
        Assert.Equal(3, Copies(game.Alice, original.Name).Length);
        Assert.Equal(24, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(20, false)]
    [InlineData(100, false)]
    [ProvesFamily(Family, Scenario.Replacement)]
    public async Task PaymentCountIsOneCreationAndOneSimultaneousMove(int count, bool doubleTokens)
    {
        using var game = Table(4);
        var original = Fixture(game, CardDefinition.Enchantment("Squad enchantment", "{W}")
            .WithAbility(new PrintedSquadDef(new CostDef.Mana("{1}"))));
        if (doubleTokens) await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var calls = 0;
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) => { calls++; return intent; }));
        var moves = game.Record<CardMovedEvent>();
        await Cast(game, original, [count], $"{count}W");
        await Enter(game);

        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        var elapsed = TimeSpan.Zero;
        await Benchmark.OnceAsync(TimeSpan.MaxValue, game.ResolveAsync, duration => elapsed = duration);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - bytes;
        output.WriteLine($"{count} payments: {elapsed.TotalMilliseconds:F1} ms, {allocated:N0} bytes");

        var copies = Copies(game.Alice, original.Name);
        Assert.Equal(doubleTokens ? 2 * count : count, copies.Length);
        // With multiple applicable replacements the judge can preview them to decide their order.
        if (!doubleTokens) Assert.Equal(1, calls);
        var batch = Assert.Single(moves.Where(move => copies.Any(copy => ReferenceEquals(copy, move.Card))).Select(move => move.Simultaneous).Distinct());
        Assert.NotNull(batch);
        Assert.Equal(copies.Length, batch.Moves.Count);
        Assert.All(copies, copy => Assert.True(copy.HasEffectiveKeyword("Squad")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.ControlChange)]
    [ProvesFamily(Family, Scenario.LastKnownInformation)]
    [ProvesFamily(Family, Scenario.ThreeSeats)]
    public async Task TheFiringKeepsItsControllerAndTheDepartedObjectInAStackedFork(bool blink)
    {
        using var game = new TestGame(carol: new());
        var original = Fixture(game, SquadCreature("Departing squad", "{W}", "{1}").WithKeyword("Flying"));
        await Cast(game, original, [2], "2W");
        await Enter(game);
        var entrant = original.Ref;
        await CounterAbilityGame.PutPending(game, game.Alice);
        var ability = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        game.Services.Effects.Register(ControlEffects.Gain(original, game.Carol));
        Assert.Same(game.Carol, original.Controller);
        if (blink)
        {
            await ScenarioKit.Cast(game, game.Bob, "Giant Growth", "G", original);
            await Enter(game);
            Assert.Equal(6, original.GetEffectivePower());
            game.Leave(original, ZoneType.Exile);
            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(original, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            Assert.NotEqual(entrant, original.Ref);
        }
        Assert.Equal(entrant, ability.SourceObject);

        var fork = SandboxGame.From(game.Players, new GameRandom(702157), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        Assert.Equal(entrant, Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top).SourceObject);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();

        Assert.Empty(Copies(game.Alice, "Departing squad"));
        Assert.Equal(2, Copies(fork.Game.Players[0], "Departing squad").Length);
        await game.ResolveAsync();
        var copies = Copies(game.Alice, "Departing squad");
        Assert.Equal(2, copies.Length);
        Assert.All(copies, copy =>
        {
            Assert.Equal(3, copy.GetEffectivePower());
            Assert.Equal(2, copy.GetEffectiveToughness());
            Assert.True(copy.HasEffectiveKeyword("Flying"));
        });
        Assert.Empty(Copies(game.Carol, "Departing squad"));
        Assert.Empty(Copies(game.Bob, "Departing squad"));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy)]
    public async Task ASpellCopyKeepsItsCountsButItsOwnSquadTokensAreUnpaid()
    {
        using var game = Table(4);
        var original = Fixture(game, SquadCreature("Copied squad", "{W}", "{1}"));
        await Cast(game, original, [2], "2W");
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Carol);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, original.Zone);
        var copies = Copies(game.Carol, original.Name);
        Assert.Equal(3, copies.Length);
        Assert.All(copies, copy => Assert.False(copy.WasCast));
        Assert.Equal(2, Assert.Single(Assert.Single(copies, copy => !copy.SquadPaid.IsEmpty).SquadPaid).Times);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyingTheFiringCreatesForItsNewControllerEvenWhenTheOriginalIsCountered(bool counter)
    {
        using var game = Table(4);
        var original = Fixture(game, SquadCreature("Squad trigger copy", "{W}", "{1}"));
        await Cast(game, original, [2], "2W");
        await Enter(game);
        await CounterAbilityGame.PutPending(game, game.Alice);
        var entry = Assert.IsType<StackEntry>(Assert.Single(game.Services.Stack.TargetableEntries()));
        Assert.NotNull(OntoTheStack.TryCopyTrigger(game.Services.Stack, entry, game.Carol, game.Services.EventBus));
        if (counter) await ScenarioKit.Cast(game, game.Bob, "Stifle", "U", entry);
        await game.ResolveAsync();

        Assert.Equal(2, Copies(game.Carol, original.Name).Length);
        Assert.Equal(counter ? 0 : 2, Copies(game.Alice, original.Name).Length);
    }

    [Fact]
    public async Task LosingAbilitiesBeforeEntryPreventsTheTriggerEvenWhenThePriceWasPaid()
    {
        using var game = Table(2);
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Ornithopter"));
        game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(source, ObjectFilter.Is(CardType.Creature)));
        var original = Fixture(game, SquadCreature("Squad under ability removal", "{W}", "{1}"));
        await Cast(game, original, [2], "2W");
        await Enter(game);

        Assert.Equal(2, Assert.Single(original.SquadPaid).Times);
        Assert.False(original.HasEffectiveKeyword("Squad"));
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        Assert.Empty(Copies(game.Alice, original.Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsPayForHullbreachersAndAttackWithTheCopiesOnTheNextTurn(bool client)
    {
        using var game = Table(2);
        var original = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, Hullbreachers, ZoneType.Hand));
        game.Place(game.Alice, "Plains", ZoneType.Library);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "6W");
        game.SetAgent(game.Alice, client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());

        Assert.True(await game.CastAsync(game.Alice, original));
        Assert.Equal(2, Assert.Single(Assert.IsType<Spell>(game.Services.Stack.Top).SquadPaid).Times);
        await game.ResolveAsync();
        var tokens = Copies(game.Alice, Hullbreachers);
        Assert.Equal(2, tokens.Length);
        var hits = game.Record<CombatDamageDealtEvent>();
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(8, game.Bob.LifeTotal);
        Assert.All(tokens, token => Assert.Equal(4, Assert.Single(hits, hit => ReferenceEquals(hit.SourceCard, token)).Amount));
    }

    [Fact]
    public async Task LegendaryCopiesEnterTogetherBeforeTheLegendRuleKeepsOne()
    {
        using var game = Table(2);
        var original = Fixture(game, SquadCreature("Legendary squad fixture", "{W}", "{1}")
            .WithSupertype(CardSupertype.Legendary));
        var moves = game.Record<CardMovedEvent>();
        await Cast(game, original, [2], "2W");
        await game.ResolveAsync();

        var tokenEntries = moves.Where(move =>
            move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } }).ToArray();
        Assert.Equal(2, tokenEntries.Length);
        Assert.NotNull(Assert.Single(tokenEntries.Select(move => move.Simultaneous).Distinct()));
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == original.Name);
    }

    [Fact]
    public async Task ADepartingControllerTakesTheFiringWithThem()
    {
        using var game = Table(4);
        var original = Fixture(game, SquadCreature("Departing squad controller", "{W}", "{1}"));
        await Cast(game, original, [2], "2W");
        await Enter(game);
        await CounterAbilityGame.PutPending(game, game.Alice);
        var conceded = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await conceded;

        Assert.True(game.Alice.HasLost);
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.All(game.Players, seat => Assert.Empty(Copies(seat, original.Name)));
    }

    internal static TestGame Table(int seats) => new(carol: seats >= 3 ? new() : null, dave: seats == 4 ? new() : null);

    internal static CardDefinitionBuilder SquadCreature(string name, string mana, params string[] prices)
    {
        var definition = CardDefinition.Creature(name, mana, 3, 2);
        foreach (var price in prices) definition.WithAbility(new PrintedSquadDef(new CostDef.Mana(price)));
        return definition;
    }

    internal static Permanent Fixture(TestGame game, CardDefinitionBuilder builder) =>
        game.Place(game.Alice, Assert.IsAssignableFrom<Permanent>(DefinitionBuild.Build(builder.Build(), game.Alice)), ZoneType.Hand);

    internal static async Task Cast(TestGame game, Permanent original, IReadOnlyList<int> counts, string mana)
    {
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        foreach (var count in counts) game.Script(game.Alice).QueueX(count);
        Assert.True(await game.CastAsync(game.Alice, original));
    }

    internal static Task Enter(TestGame game) =>
        game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());

    internal static Permanent[] Copies(Player player, string name) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken && p.Name == name)];

    private static void CheckCopy(Permanent original, Permanent token)
    {
        Assert.Equal(original.PrintedName, token.PrintedName);
        Assert.Equal(original.GetEffectivePower(), token.GetEffectivePower());
        Assert.Equal(original.GetEffectiveToughness(), token.GetEffectiveToughness());
        Assert.True(token.HasEffectiveKeyword("Squad"));
        Assert.False(token.WasCast);
        Assert.Empty(token.SquadPaid);
    }
}
