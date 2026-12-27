using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CopyTriggeringCastInAGameTests
{
    internal const string CardName = "Shiko and Narset, Unified";
    internal const string Head = "Whenever you cast your second spell each turn";
    internal const string Instruction = "copy that spell if it targets a permanent or player, and you may choose new targets for the copy. If you don't copy a spell this way, draw a card";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task TheCopyStartsWithTheRevisedTargetAndMayChooseAnother(int seats)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var originalTarget = game.Place(game.Bob, "Grizzly Bears");
        var redirectedTo = game.Place(game.Players[^1], "Hill Giant");
        var original = await Cast(game, "Shock", "R", originalTarget);
        var copied = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();

        await ScenarioKit.Cast(game, game.Bob, "Shunt", "1RR", original);
        game.Script(game.Bob).QueueTargets([redirectedTo]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copied).Spell);
        Assert.Same(redirectedTo, Assert.Single(original.ChosenTargets));
        var retarget = Assert.Single(game.Script(game.Alice).TargetRequestsSeen, request => request.CopyRetarget is not null);
        Assert.Same(redirectedTo, Assert.Single(retarget.CopyRetarget!.CurrentTargets));
        Assert.Same(game.Bob, Assert.Single(copy.ChosenTargets));
        Assert.Same(game.Alice, copy.Controller);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, originalTarget.Zone);
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSecondSpellWithoutTargetsDrawsOnce(int seats)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var draws = game.Record<CardDrawnEvent>();
        var copied = game.Record<SpellCopiedEvent>();

        await Cast(game, "Dark Ritual", "B");
        await game.ResolveAsync();
        await Cast(game, "Shock", "R", game.Bob);
        await game.ResolveAsync();

        Assert.Same(game.Alice, Assert.Single(draws).Player);
        Assert.Empty(copied);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AStackOrGraveyardTargetDoesNotQualify(int seats, bool graveyard)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var draws = game.Record<CardDrawnEvent>();
        var copied = game.Record<SpellCopiedEvent>();

        if (graveyard)
        {
            var dead = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
            await Cast(game, "Disentomb", "B", dead);
        }
        else
        {
            var other = await CannotBeCounteredGames.Cast(game, game.Bob,
                game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
            await Cast(game, "Counterspell", "UU", other);
        }
        await game.ResolveAsync();

        Assert.Same(game.Alice, Assert.Single(draws).Player);
        Assert.Empty(copied);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [SecondEffectCase]
    public async Task AnUncopiableTargetedSpellDrawsOnceEvenIfCountered(int seats, bool countered)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var draws = game.Record<CardDrawnEvent>();
        var copied = game.Record<SpellCopiedEvent>();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var definition = CardDefinition.Instant("Fixture Uncopiable Damage", "{R}")
            .WithKeyword(KeywordMarkers.Uncopiable).Spell(slots => slots.Target(TargetSpec.Target("target creature")),
                new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(2))).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, game.Alice, card, "R", target);
        if (countered) await ScenarioKit.Cast(game, game.Players[^1], "Counterspell", "UU", spell);
        await game.ResolveAsync();

        Assert.True(spell.CannotBeCopied);
        Assert.Same(game.Alice, Assert.Single(draws).Player);
        Assert.Empty(copied);
        Assert.Equal(countered ? ZoneType.Battlefield : ZoneType.Graveyard, target.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task ACounteredXSpellIsStillCopiedByTheControllerOfTheWaitingTrigger(int seats)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, CardName);
        await FirstCast(game);
        var draws = game.Record<CardDrawnEvent>();
        var copied = game.Record<SpellCopiedEvent>();
        var cast = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueX(3);
        var original = await Cast(game, "Blaze", "3R", game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        var keiga = game.Place(game.Bob, "Keiga, the Tide Star");
        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", keiga);
        game.Script(game.Bob).QueueTargets([source]);
        var target = seats == 4 ? game.Carol : game.Bob;
        game.Script(game.Alice).QueueTargets([target]);
        await game.ResolveAsync();

        Assert.Same(game.Bob, source.Controller);
        Assert.Equal(ZoneType.Graveyard, original.Card.Zone);
        var copy = Assert.IsType<Spell>(Assert.Single(copied).Spell);
        Assert.Same(game.Alice, copy.Controller);
        Assert.Equal(3, copy.ChosenX);
        Assert.Same(target, Assert.Single(copy.ChosenTargets));
        Assert.Equal(17, target.LifeTotal);
        Assert.DoesNotContain(cast, e => e.Spell == copy);
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACounteredCopyNeverMakesTheAlreadyResolvedTriggerDraw(int seats)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var draws = game.Record<CardDrawnEvent>();
        var original = await Cast(game, "Shock", "R", game.Bob);
        await PutWaitingOnStack(game);
        game.Script(game.Alice).QueueTargets([]);
        await ResolveTop(game);

        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(copy.IsCopy);
        Assert.NotSame(original, copy);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", copy);
        await game.ResolveAsync();

        Assert.Empty(draws);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task CurrentIdentityMattersButCurrentTargetLegalityDoesNot(int seats, bool blink)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var copied = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        await Cast(game, "Shock", "R", target);
        if (blink)
            await ScenarioKit.Cast(game, game.Bob, "Flicker of Fate", "1W", target);
        else
            await ScenarioKit.Cast(game, game.Bob, "Ranger's Guile", "G", target);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        Assert.Equal(blink ? 1 : 0, draws.Count);
        Assert.Equal(blink ? 0 : 1, copied.Count);
        Assert.Equal(blink ? 20 : 18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task AModalCastUsesTheChosenModeAndTheBotRetargetsToAnOpponent(int seats)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var firstVictim = game.Place(game.Bob, "Grizzly Bears");
        var nextVictim = game.Place(game.Players[^1], "Wind Drake");
        var own = game.Place(game.Alice, "Grizzly Bears");
        var artifact = game.Place(game.Bob, "Sol Ring");
        game.Script(game.Alice).QueueMode(0);
        var original = await Cast(game, "Abrade", "1R", firstVictim);
        var copies = game.Record<SpellCopiedEvent>();
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1, "heuristic"));
        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Same(nextVictim, Assert.Single(copy.ChosenTargets));
        Assert.Equal(ZoneType.Graveyard, firstVictim.Zone);
        Assert.Equal(ZoneType.Graveyard, nextVictim.Zone);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Battlefield, artifact.Zone);
        Assert.Equal(ZoneType.Graveyard, original.Card.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondCastFromTheGraveyardCountsAFirstCastBeforeEntry(int seats)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var card = game.Place(game.Alice, "Geistflame", ZoneType.Graveyard);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        var offer = OfferedPriorityActions.For(game.Context(game.Alice), game.Services.Effects)
            .OfType<PriorityAction.CastSpell>().Single(action => action.Card == card);
        var copies = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([]);
        Assert.True(await game.ActAsync(game.Alice, offer));
        await game.ResolveAsync();

        Assert.Single(copies);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheReturnedCardCanBeRecastWithoutChangingTheWaitingOperands(int seats)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var copies = game.Record<SpellCopiedEvent>();
        var card = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var original = await CannotBeCounteredGames.Cast(game, game.Alice, card, "R", game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Reprieve", "1W", original);
        await ResolveTop(game);
        Assert.Equal(ZoneType.Hand, card.Zone);

        var next = await CannotBeCounteredGames.Cast(game, game.Alice, card, "R", game.Alice);
        Assert.NotSame(original, next);
        Assert.NotEqual(original.SourceObject, next.SourceObject);
        game.Script(game.Alice).QueueTargets([]);
        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Same(game.Bob, Assert.Single(copy.ChosenTargets));
        Assert.Equal(18, game.Alice.LifeTotal);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task NestedForksKeepTheSameDepartedCastAfterTheSourceLeaves()
    {
        using var game = Table(4);
        await FirstCast(game);
        var source = game.Place(game.Alice, CardName);
        var original = await Cast(game, "Shock", "R", game.Bob);
        await ScenarioKit.Cast(game, game.Carol, "Counterspell", "UU", original);
        await ResolveTop(game);
        Assert.Equal(ZoneType.Graveyard, original.Card.Zone);
        ScenarioKit.Leave(game, source);
        var fork = Fork(game.Game, false);
        var nested = Fork(fork.Game, true);
        foreach (var copy in new[] { nested, fork })
        {
            Assert.True(copy.State.IsComplete);
            using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(copy == nested ? 20 : 18, copy.Game.Players[1].LifeTotal);
            Assert.Equal(copy == nested ? 18 : 20, copy.Game.Players[2].LifeTotal);
            Assert.Equal(20, game.Bob.LifeTotal);
        }
        game.Script(game.Alice).QueueTargets([]);
        await game.ResolveAsync();
        Assert.Equal(18, game.Bob.LifeTotal);

        static SandboxGame Fork(Majik.Core.Game.Game from, bool redirect) => SandboxGame.From(from.Players, new GameRandom(19),
            _ => new ScriptedAgent { PlainAnswers = true, OtherTargets = request => redirect
                ? [request.LegalCandidates.OfType<Majik.Core.Players.Player>().Single(seat => seat.Id == from.Players[2].Id)]
                : [] },
            from.Services.Stack, from.Services.TurnState, from.Services.Cards);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [SecondEffectCase]
    public async Task VeyranMakesIndependentFiringsAndFlyingAndVigilanceStillApply(int seats, bool targeted)
    {
        using var game = Table(seats);
        await FirstCast(game);
        var source = (Creature)game.Place(game.Alice, CardName);
        const string veyran = "Veyran, Voice of Duality";
        game.Place(game.Alice, veyran);
        var copies = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        if (targeted)
        {
            await Cast(game, "Shock", "R", game.Bob);
            game.Script(game.Alice).QueueTargets([]);
            game.Script(game.Alice).QueueTargets([]);
        }
        else
            await Cast(game, "Dark Ritual", "B");
        await game.ResolveAsync();

        Assert.Equal(targeted ? 2 : 0, copies.Count);
        Assert.Equal(targeted ? 0 : 2, draws.Count);
        Assert.All(draws, draw => Assert.Same(game.Alice, draw.Player));
        Assert.Equal(targeted ? 14 : 20, game.Bob.LifeTotal);
        Assert.Equal(2, game.Services.TurnState.SpellsCastByPlayer(game.Alice));

        var ground = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        source.ClearSummoningSickness();
        var life = game.Bob.LifeTotal;
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
        await game.RunTurnAsync(game.Alice);

        var offer = Assert.Single(decisions.Entries.Select(entry => entry.Decision).OfType<DeclareBlockers>(),
            question => question.For == game.Bob);
        Assert.NotNull(offer.Request.Check(new BlockPlan([new(ground, source)])));
        Assert.Equal(life - source.GetEffectivePower(), game.Bob.LifeTotal);
        Assert.False(source.IsTapped);
    }

    [Fact]
    public async Task ConcedingDuringRetargetingProducesNeitherACopyNorADraw()
    {
        using var game = Table(4);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var copies = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        await Cast(game, "Shock", "R", game.Bob);
        Task? concession = null;
        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.NotNull(request.CopyRetarget);
            concession = game.Game.ConcedeWhenNextChecked(game.Alice);
            return [];
        };
        await game.ResolveAsync();

        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.False(game.Alice.IsInGame);
        Assert.Empty(copies);
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyKeepsTheOriginalsKickerChoice(int seats)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var burst = game.Place(game.Alice, "Burst Lightning", ZoneType.Hand);
        var kicker = PrintedCastCosts.Kicker(burst)!;
        game.AddMana(game.Alice, "4R");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var copies = game.Record<SpellCopiedEvent>();
        var casts = game.Record<SpellCastEvent>();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(burst, [], AdditionalCosts: [kicker])));
        var other = seats == 4 ? game.Carol : game.Bob;
        game.Script(game.Alice).QueueTargets([other]);
        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Equal(1, copy.TimesKicked);
        Assert.Single(casts);
        Assert.Equal(seats == 4 ? 16 : 12, game.Bob.LifeTotal);
        if (seats == 4) Assert.Equal(16, other.LifeTotal);
    }

    [Fact]
    public async Task AnotherSeatLeavingReoffersOnlyCurrentTargets()
    {
        using var game = Table(4);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        await Cast(game, "Shock", "R", game.Bob);
        var copies = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        Task? concession = null;
        game.Script(game.Alice).OtherTargets = request =>
        {
            if (concession is not null)
            {
                Assert.DoesNotContain(game.Bob, request.LegalCandidates);
                return [game.Carol];
            }
            Assert.Contains(game.Bob, request.LegalCandidates);
            concession = game.Game.ConcedeWhenNextChecked(game.Bob);
            return [];
        };
        await game.ResolveAsync();

        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.Equal(18, game.Carol.LifeTotal);
        Assert.Single(copies);
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnEarlierCopyCanRemoveTheOnlyQualifyingTargetBeforeTheNextFiring(int seats)
    {
        using var game = Table(seats);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        game.Place(game.Alice, "Veyran, Voice of Duality");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var copies = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        await Cast(game, "Shock", "R", bear);
        game.Script(game.Alice).QueueTargets([]);
        await game.ResolveAsync();

        Assert.Single(copies);
        Assert.Same(game.Alice, Assert.Single(draws).Player);
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
    }

    [Fact]
    public async Task APlayerWhoDepartedBeforeResolutionNoLongerQualifies()
    {
        using var game = Table(4);
        await FirstCast(game);
        game.Place(game.Alice, CardName);
        var copies = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        await Cast(game, "Shock", "R", game.Carol);
        using (game.Game.EnterScope()) game.Game.Leave(game.Carol, LeaveReason.Conceded);
        await game.ResolveAsync();

        Assert.Same(game.Alice, Assert.Single(draws).Player);
        Assert.Empty(copies);
    }

    private static async Task PutWaitingOnStack(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context(game.Alice));
    }

    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }

    private static TestGame Table(int seats)
    {
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(CardName)!,
            typeof(CopyTriggeringCastInAGameTests));
        Assert.True(generated.Card is not null, $"{CardName} needs a writable definition: {string.Join(", ", generated.Refusals)}");
        var definitions = new Dictionary<string, Majik.Core.Definitions.CardDefinition> { [CardName] = generated.Card!.Definition };
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, definitions: definitions);
        game.SetTurn(game.Alice);
        return game;
    }

    private static async Task FirstCast(TestGame game)
    {
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
    }

    private static Task<Spell> Cast(TestGame game, string name, string mana, params object[] targets) =>
        CannotBeCounteredGames.Cast(game, game.Alice, game.Place(game.Alice, name, ZoneType.Hand), mana, targets);
}
