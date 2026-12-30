using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DoneRecords;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(EntersDividedDamageFamily.FamilyName)]
public sealed partial class DragonlordAtarkaInAGameTests
{
    private const string Atarka = "Dragonlord Atarka";
    private const string Dreadmaw = "Colossal Dreadmaw";
    private const string Walker = "Chandra, Torch of Defiance";
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name is Atarka or "Fury";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnyNumberAllowsZeroOrTheEntireFiveOnOneTarget(bool one)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, Dreadmaw);
        game.Script(game.Alice).QueueTargets(one ? [target] : []);
        var atarka = (Permanent)await game.EnterAsync(game.Alice, Atarka);
        var hits = game.Record<DamageDealtEvent>();
        await StackPending(game);
        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Equal(one ? 1 : 0, Assert.Single(firing.ChosenTargets).Count);
        Assert.False(firing.EveryChosenTargetIsIllegal(game.Context()));
        await game.ResolveAsync();

        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(0, request.MinTargets);
        Assert.Equal(5, request.MaxTargets);
        Assert.Equal(one ? 5 : 0, target.MarkedDamage);
        if (one)
        {
            var hit = Assert.Single(hits);
            Assert.Same(atarka, hit.SourceCard);
            Assert.Equal(DamageType.Ability, hit.DamageType);
            Assert.Same(target, hit.TargetCard);
        }
        else Assert.Empty(hits);
    }

    [Fact]
    public async Task AtFourSeatsFiveDistinctOpposingPermanentsCanEachTakeOneDamage()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var available = game.Players.Skip(1).SelectMany(p => new[]
        {
            (Permanent)game.Place(p, Dreadmaw), (Permanent)game.Place(p, Dreadmaw),
        }).ToArray();
        var chosen = available.Skip(1).ToArray();
        game.Script(game.Alice).QueueTargets(chosen);
        game.Script(game.Alice).QueueDamageDivision(1, 1, 1, 1, 1);
        var atarka = (Permanent)await game.EnterAsync(game.Alice, Atarka);
        Assert.True(atarka.HasEffectiveKeyword("Flying"));
        Assert.True(atarka.HasEffectiveKeyword("Trample"));
        await StackPending(game);
        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Equal(new DamageDivisionSpec(5), firing.DamageDivision);
        Assert.Equal(chosen, firing.ChosenDamageDivision!.Select(share => share.Target).Cast<Permanent>());
        await game.ResolveAsync();

        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(5, request.MaxTargets);
        Assert.Equal(6, request.LegalCandidates.Count);
        Assert.All(chosen, target => Assert.Equal(1, target.MarkedDamage));
        Assert.Equal(0, available[0].MarkedDamage);
    }

    [Fact]
    public async Task YourTeammatesPermanentsAreExcludedAlongWithYourOwn()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        var own = game.Place(game.Alice, Dreadmaw);
        var teammate = game.Enter(game.Bob, Walker);
        var enemy = (Permanent)game.Place(game.Carol, Dreadmaw);
        var another = game.Enter(game.Game.PlayersAsSetUp[3], Walker);
        game.Script(game.Alice).QueueTargets([enemy]);
        await game.EnterAsync(game.Alice, Atarka);
        await game.ResolveAsync();

        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(2, request.LegalCandidates.Count);
        Assert.Contains(enemy, request.LegalCandidates);
        Assert.Contains(another, request.LegalCandidates);
        Assert.DoesNotContain(own, request.LegalCandidates);
        Assert.DoesNotContain(teammate, request.LegalCandidates);
        Assert.Equal(5, enemy.MarkedDamage);
    }

    [Theory]
    [InlineData("blink", 0)]
    [InlineData("control", 0)]
    [InlineData("prevention", 2)]
    public async Task OneTargetsChangeNeverAddsItsShareToTheOtherTarget(string change, int firstDamage)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = (Permanent)game.Place(game.Bob, Dreadmaw);
        var second = (Permanent)game.Place(game.Carol, Dreadmaw);
        game.Script(game.Alice).QueueTargets([first, second]);
        game.Script(game.Alice).QueueDamageDivision(3, 2);
        var atarka = (Permanent)await game.EnterAsync(game.Alice, Atarka);
        await StackPending(game);

        if (change == "blink")
        {
            var id = first.Ref;
            game.Leave(first, ZoneType.Exile);
            await game.EnterAsync(game.Bob, first);
            Assert.NotEqual(id, first.Ref);
        }
        else if (change == "control") game.Services.Effects.Register(ControlEffects.Gain(first, game.Alice));
        else game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(first, 1));
        game.Services.Effects.Register(AbilityEffects.Grant(atarka, "Lifelink"));
        game.Leave(atarka, ZoneType.Exile);
        var hits = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        Assert.Equal(firstDamage, first.MarkedDamage);
        Assert.Equal(2, second.MarkedDamage);
        Assert.Equal(22 + firstDamage, game.Alice.LifeTotal);
        Assert.All(hits, hit => Assert.Same(atarka, hit.SourceCard));
        Assert.Equal(2 + firstDamage, hits.Sum(hit => hit.Amount));
    }

    [Fact]
    public async Task ACloneUsesItsOwnEntryIdentityAndControllerForTheTrigger()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, Atarka);
        var oldControllersCreature = (Permanent)game.Place(game.Alice, Dreadmaw);
        var newControllersCreature = (Permanent)game.Place(game.Bob, Dreadmaw);
        var thirdPlayersCreature = (Permanent)game.Place(game.Carol, Dreadmaw);
        game.Script(game.Bob).QueueFromPile(original);
        game.Script(game.Bob).QueueTargets([oldControllersCreature, thirdPlayersCreature]);
        game.Script(game.Bob).QueueDamageDivision(4, 1);
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        await StackPending(game);
        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(copy, firing.Source);
        Assert.Equal(copy.Ref, firing.SourceObject);
        Assert.Same(game.Bob, firing.Controller);
        await game.ResolveAsync();

        Assert.Equal(Atarka, copy.GetEffectiveName());
        Assert.DoesNotContain(newControllersCreature, Assert.Single(game.Script(game.Bob).TargetRequestsSeen).LegalCandidates);
        Assert.Equal(4, oldControllersCreature.MarkedDamage);
        Assert.Equal(1, thirdPlayersCreature.MarkedDamage);
        Assert.Equal(0, newControllersCreature.MarkedDamage);
    }

    [Fact]
    public async Task AStolenSourceKeepsTheTriggersOpponentButItsNewControllerReceivesLifelink()
    {
        using var game = new TestGame(carol: new());
        var target = (Permanent)game.Place(game.Bob, Dreadmaw);
        game.Script(game.Alice).QueueTargets([target]);
        var atarka = (Permanent)await game.EnterAsync(game.Alice, Atarka);
        await StackPending(game);
        game.Services.Effects.Register(AbilityEffects.Grant(atarka, "Lifelink"));
        game.Services.Effects.Register(ControlEffects.Gain(atarka, game.Bob));
        Assert.Same(game.Bob, atarka.Controller);
        Assert.Same(game.Alice, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Controller);

        await game.ResolveAsync();

        Assert.Equal(5, target.MarkedDamage);
        Assert.Equal(25, game.Bob.LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(Atarka, 5, false)]
    [InlineData(Atarka, 5, true)]
    [InlineData("Fury", 4, false)]
    [InlineData("Fury", 4, true)]
    public async Task WaitingAndStackedForksKeepOnlyTheirOwnTargetsAndShares(string name, int amount, bool stacked)
    {
        using var live = new TestGame(carol: new(), dave: name == Atarka ? null : new());
        var first = (Permanent)live.Place(live.Bob, Dreadmaw);
        var second = (Permanent)live.Place(live.Carol, Dreadmaw);
        var source = (Permanent)await live.EnterAsync(live.Alice, name);
        if (stacked)
        {
            live.Script(live.Alice).QueueTargets([first, second]);
            live.Script(live.Alice).QueueDamageDivision(amount - 2, 2);
            await StackPending(live);
            live.Leave(first, ZoneType.Exile);
        }

        var parent = Fork(live.Players, live.Services.Stack, live.Services.TurnState, out var parentAgent);
        var nested = Fork(parent.Game.Players, parent.Game.Services.Stack, parent.Game.Services.TurnState, out var nestedAgent);
        var nestedFirst = (Permanent)nested.State.CardMap[first.InstanceId];
        var nestedSecond = (Permanent)nested.State.CardMap[second.InstanceId];
        var firing = Assert.IsType<TriggeredAbility>(stacked ? nested.Game.Services.Stack.Top
            : Assert.Single(nested.Game.Services.Triggers.WaitingOrDelayed));
        Assert.Equal(source.Ref, firing.SourceObject);
        Assert.Same(nested.State.CardMap[source.InstanceId], firing.Source);
        if (stacked)
        {
            Assert.Equal([nestedFirst, nestedSecond], firing.ChosenDamageDivision!.Select(x => x.Target).Cast<Permanent>());
            Assert.Equal([amount - 2, 2], firing.ChosenDamageDivision!.Select(x => x.Amount));
        }
        else nestedAgent.QueueTargets([nestedSecond]);

        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();
        Assert.Equal(stacked ? 2 : amount, nestedSecond.MarkedDamage);
        Assert.Equal(0, nestedFirst.MarkedDamage);
        Assert.Equal(0, ((Permanent)parent.State.CardMap[second.InstanceId]).MarkedDamage);
        Assert.Equal(0, second.MarkedDamage);

        if (!stacked) parentAgent.QueueTargets([parent.State.CardMap[first.InstanceId]]);
        using (parent.Driver.Open()) await parent.Driver.PriorityRoundAsync();
        Assert.Equal(stacked ? 2 : 0, ((Permanent)parent.State.CardMap[second.InstanceId]).MarkedDamage);
        Assert.Equal(stacked ? 0 : amount, ((Permanent)parent.State.CardMap[first.InstanceId]).MarkedDamage);
    }

    [Fact]
    public void TheNamedEntryParagraphRoundTripsAndRefusesOtherTargets()
    {
        var family = new EntersDividedDamageFamily();
        var row = EmbeddedCardRepository.Shared.GetByName(Atarka)!;
        var line = Assert.Single(PrintedLines.Of(row), p => family.Read(row, p) is not null);
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        Assert.Equal(line.RecordText, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), row));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!));
        Assert.NotNull(((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name));
        var unowned = line.RecordText.Replace("your opponents control", "you don't control", StringComparison.Ordinal);
        var altered = new CardEntity { Name = Atarka, TypeLine = row.TypeLine, OracleText = unowned };
        Assert.Null(family.Read(altered, unowned));
        var unnumbered = line.RecordText.Replace("deals 5 damage", "deals damage", StringComparison.Ordinal);
        var missingAmount = new CardEntity { Name = Atarka, TypeLine = row.TypeLine, OracleText = unnumbered };
        Assert.Null(family.Read(missingAmount, unnumbered));
        var granted = row.OracleText + "\nOther creatures have “" + line.RecordText + "”";
        var nested = new CardEntity { Name = Atarka, TypeLine = row.TypeLine, OracleText = granted };
        Assert.Single(PrintedLines.Of(nested), p => family.Read(nested, p) is not null);
    }

    [Fact]
    public async Task TheInstalledTriggerComparisonRequiresTheExactDivisionAndOpponentFilter()
    {
        using var game = new TestGame();
        var card = await game.EnterAsync(game.Alice, Atarka);
        var built = Assert.Single(card.Abilities.OfType<TriggeredAbility>());
        var frame = Assert.IsType<TriggerProgram.FrameProgram>(built.Program).Frame;
        Assert.Null(LiveBinding.Difference(frame.Build(card, game.Alice), built));
        foreach (var wrong in new DamageDivisionSpec?[] { null, new(4), new(5, TargetSlotIndex: 1) })
        {
            Assert.Equal("the damage allocation differs", LiveBinding.Difference(built, Replace(wrong, built.TargetRequests)));
        }
        var notYours = Assert.Single(built.TargetRequests).Spec with
        {
            Filter = TargetSpec.CreatureOrPlaneswalkerYouDontControl.Filter,
        };
        Assert.StartsWith("target 1 expected", LiveBinding.Difference(built,
            Replace(built.DamageDivision, [TargetRequest.For(notYours, frame.Effect)])));

        TriggeredAbility Replace(DamageDivisionSpec? division, IReadOnlyList<TargetRequest> targets) =>
            new(card, game.Alice, built.Condition, effects: built.Effects,
                activeZones: built.ActiveZones, targetRequests: targets, damageDivision: division);
    }

    private static async Task StackPending(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context()));
    }

    private static SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Stack.Stack stack, TurnState? turn, out ScriptedAgent agent)
    {
        var script = new ScriptedAgent { PlainAnswers = true };
        agent = script;
        return SandboxGame.From(players, new GameRandom(3492), player =>
            player.Id == players[0].Id ? script : new ScriptedAgent { PlainAnswers = true },
            stack, turn, EmbeddedCardRepository.Shared);
    }
}
