using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("These games check mana payment through a cast, interactions with activation restrictions, and bot use over full turns.")]
[Trait("NotAGuard", "Plays focused mana scenarios and uses the family registry to select game fixtures.")]
public sealed class FixedManaOutputGames
{
    [Fact]
    public async Task AConversionPaysBeforeProducing_AndCanBeRepeatedWithoutTapping()
    {
        using var game = new TestGame();
        var printed = EmbeddedCardRepository.Shared.GetByName("Agent of Stromgald")!;
        var generated = DefinitionGenerator.Generate(printed);
        Assert.True(generated.Card is not null, string.Join("\n", generated.Refusals));
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(generated.Card.Definition, game.Alice));
        var conversion = Assert.Single(source.EffectiveAbilities.OfType<ManaAbility>());
        var action = new PriorityAction.ActivateManaAbility(source, conversion);
        Assert.False(await game.ActAsync(game.Alice, action));

        game.AddMana(game.Alice, "RR");
        Assert.True(await game.ActAsync(game.Alice, action));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("BR")), game.Alice.ManaPool.Counts);
        Assert.True(await game.ActAsync(game.Alice, action));

        Assert.Equal(ManaCounts.Of(ManaCost.Parse("BB")), game.Alice.ManaPool.Counts);
        Assert.False(source.IsTapped);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreaturePaysForACast_AndItsDeathTriggerResolvesAfterTheCast(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Basal Thrull");
        source.ClearSummoningSickness();
        game.Enter(you, "Zulaport Cutthroat");
        var spell = Spell(game, "{B}{B}");
        game.Script(you).QueueMana(request => request.AnswerFrom([source]));

        Assert.True(await game.CastAsync(you, spell));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.True(you.ManaPool.IsEmpty);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Single(game.Services.Stack.GetAll());

        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.Equal(21, you.LifeTotal);
        Assert.All(game.Players.Skip(1), player => Assert.Equal(19, player.LifeTotal));
    }

    [Fact]
    public async Task ATriggerFromTappingForManaAddsItsManaImmediately()
    {
        using var game = Table.New(atLeast: 4);
        var source = (Permanent)game.Place(game.Alice, "Crystal Vein");
        game.Place(game.Alice, "Forsaken Monument");
        var tap = source.EffectiveAbilities.OfType<ManaAbility>().Single(ability => !ability.CostSacrificesOnlyItsSource);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, tap)));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("CC")), game.Alice.ManaPool.Counts);
        Assert.True(source.IsTapped);
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASacrificeCanMakeSeveralManaOfTheChosenColor(int seats)
    {
        var row = new CardEntity { Name = "Mana fixture", Layout = "normal", TypeLine = "Land",
            OracleText = "{T}, Sacrifice this land: Add two mana of any one color." };
        var definition = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(row).Card).Definition;
        using var game = Table.New(atLeast: seats);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var options = source.EffectiveAbilities.OfType<ManaAbility>().ToArray();
        Assert.Equal(new[] { "WW", "UU", "BB", "RR", "GG" }.Select(ManaCost.Parse), options.Select(ability => ability.ManaGenerated));

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, options[3])));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("RR")), game.Alice.ManaPool.Counts);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    [Fact]
    public async Task AReversedCastRestoresThePaidSacrificeAndItsManaPrice()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var source = (Permanent)game.Enter(you, "Satyr Hedonist");
        var identity = source.Ref;
        game.Enter(you, "Zulaport Cutthroat");
        game.AddMana(you, "R");
        var spell = Spell(game, "{R}{R}");
        var cost = new WhilePresent(source);
        var asked = false;
        game.Script(you).QueueMana(request =>
        {
            asked = true;
            var problem = request.CheckSources([source]);
            Assert.True(problem is null, problem?.Text);
            var answer = request.AnswerFrom([source]);
            Assert.Equal(identity, Assert.Single(answer.Plan!.Activations).Source);
            return answer;
        });

        var definition = SpellDefinition.Of() with { AdditionalCosts = [cost] };
        var flow = new SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus);
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => flow.CastAsync(you, spell,
            definition, game.Script(you), game.Context(), payment: CastPayment.Asked(PaymentContext.For(you))));

        Assert.Contains(cost.Description, refusal.Message);
        Assert.True(asked);
        Assert.True(cost.SawSacrifice);
        Assert.Equal(ZoneType.Hand, spell.Zone);
        Assert.True(source.IsPresentOnBattlefield);
        Assert.Equal(identity, source.Ref);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("R")), you.ManaPool.Counts);
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    [Fact]
    public async Task TheChoiceBetweenTwoRedAbilitiesNamesThePriceAndTheSacrifice()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Satyr Hedonist", "Enduring Vitality", "Mountain"]), new());
        using var facade = table.Facade;
        var satyr = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Satyr Hedonist");
        satyr.ClearSummoningSickness();
        var mountain = table.In(table.Alice, ZoneType.Battlefield, "Mountain");
        string[]? labels = null;
        table.ChoiceAnswer = p =>
        {
            if (p.Label?.StartsWith("Choose a mana ability", StringComparison.Ordinal) != true) return null;
            labels = [.. p.ChoiceOptions!.Select(o => o.Label)];
            return new ChoiceCommand(p.ChoiceView!.Kind,
                [p.ChoiceOptions!.Single(o => o.Label.Contains("add {R}{R}{R}", StringComparison.Ordinal)).Id]);
        };
        var step = 0;
        int? red = null;

        await table.RunAsync(p =>
        {
            if (p.PlayerId != table.Alice.Id || !table.IsMain) return null;
            switch (step++)
            {
                case 0: return new ActivateManaAbilityCommand(mountain.InstanceId, "R");
                case 1: return new ActivateManaAbilityCommand(satyr.InstanceId, "R");
                default:
                    red ??= table.Alice.ManaPool.Red;
                    return null;
            }
        }, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(labels);
        Assert.Single(labels, l => l.EndsWith("add {R}{R}{R}. Costs {R} from your mana pool. Sacrifices Satyr Hedonist", StringComparison.Ordinal));
        Assert.Single(labels, l => l.EndsWith("add {R}", StringComparison.Ordinal));
        Assert.Equal(3, red);
        Assert.Equal(ZoneType.Graveyard, satyr.Zone);
    }

    private sealed class WhilePresent(Permanent source) : IAdditionalCost
    {
        public bool SawSacrifice { get; private set; }
        public string Description => "Keep the source on the battlefield";
        public bool CanPay(Player caster)
        {
            SawSacrifice |= source.Zone == ZoneType.Graveyard;
            return source.IsPresentOnBattlefield;
        }
        public bool Pay(Player caster) => source.IsPresentOnBattlefield;
    }

    [Fact]
    public async Task AStolenTappedCreatureWithNoTapCostPaysItsCurrentController()
    {
        using var game = Table.New(atLeast: 4);
        var source = (Permanent)game.Enter(game.Alice, "Blood Pet");
        source.Tap();
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.SetTurn(game.Bob);
        var action = new PriorityAction.ActivateManaAbility(source, Assert.Single(source.EffectiveAbilities.OfType<ManaAbility>()));

        Assert.False(await game.ActAsync(game.Alice, action));
        Assert.True(await game.ActAsync(game.Bob, action));
        Assert.Contains(source, game.Alice.Zones.Graveyard.CardsView);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("B")), game.Bob.ManaPool.Counts);
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    [Fact]
    public async Task TheTurnLimitIsSharedByColorsAndResetsOnANewObject()
    {
        using var game = Table.New(atLeast: 4);
        var subject = (Permanent)game.Place(game.Alice, "Barrels of Blasting Jelly");
        game.AddMana(game.Alice, "CCC");
        var options = subject.EffectiveAbilities.OfType<ManaAbility>().ToArray();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(subject, options[0])));
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(subject, options[1])));
        game.Leave(subject, ZoneType.Hand);
        game.Enter(game.Alice, subject);
        var returned = subject.EffectiveAbilities.OfType<ManaAbility>().ToArray();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(subject, returned[1])));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("CWU")), game.Alice.ManaPool.Counts);
    }

    [Fact]
    public async Task ANewlyAnimatedLandCannotPayTheTapInItsSacrificeCost()
    {
        using var game = Table.New();
        var source = (Permanent)game.Enter(game.Alice, "Crystal Vein");
        game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(source, 2, 2, untilEndOfTurn: false));
        var sacrifice = source.EffectiveAbilities.OfType<ManaAbility>().Single(ability => ability.CostSacrificesOnlyItsSource);
        var action = new PriorityAction.ActivateManaAbility(source, sacrifice);

        Assert.False(await game.ActAsync(game.Alice, action));
        Assert.True(source.IsPresentOnBattlefield);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        source.ClearSummoningSickness();
        Assert.True(await game.ActAsync(game.Alice, action));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("CC")), game.Alice.ManaPool.Counts);
    }

    [Fact]
    public async Task AGameForkCanChooseADifferentColorFromTheSameTurnLimitedAbility()
    {
        using var game = Table.New(atLeast: 4);
        var source = (Permanent)game.Place(game.Alice, "Barrels of Blasting Jelly");
        game.AddMana(game.Alice, "C");
        var fork = SandboxGame.From(game.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var copied = (Permanent)fork.State.CardMap[source.InstanceId];
        var player = copied.Controller!;
        using (fork.Driver.Open())
        {
            var blue = copied.EffectiveAbilities.OfType<ManaAbility>().Single(ability => ability.ManaGenerated == ManaCost.Parse("U"));
            Assert.True(await fork.Driver.ActAsync(player, new PriorityAction.ActivateManaAbility(copied, blue), default));
            Assert.Equal(ManaCounts.Of(ManaCost.Parse("U")), player.ManaPool.Counts);
        }

        var red = source.EffectiveAbilities.OfType<ManaAbility>().Single(ability => ability.ManaGenerated == ManaCost.Parse("R"));
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, red)));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("R")), game.Alice.ManaPool.Counts);
    }

    [Fact]
    public async Task AGameSavedDuringPaymentReplaysBothActivationsOfTheSameFilter()
    {
        const int seed = 729;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Baleful Strix"], Battlefield: ["Prismite", "Wastes", "Wastes", "Wastes", "Wastes"], Library: ScenarioKit.Library),
            new Seat(Library: ScenarioKit.Library), new Seat(Library: ScenarioKit.Library), new Seat(Library: ScenarioKit.Library)).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Baleful Strix");
        var offer = await Next(prompts);
        while (offer.ManaPayment is null)
        {
            var command = offer.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, offer);
            await live.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            offer = await Next(prompts);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Pay(live, prompts, offer);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var restored = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => restored.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var replayOffer = await Next(restored);
        while (restored.Reader.TryRead(out var later)) replayOffer = later;
        Assert.Equal(expected, await Pay(replay, restored, replayOffer));

        static Task<PromptDto> Next(Channel<PromptDto> channel) =>
            channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<string> Pay(GameFacade game, Channel<PromptDto> channel, PromptDto prompt)
        {
            var source = game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Prismite");
            var plan = Assert.IsType<PaymentPlanDto>(prompt.ManaPayment?.Proposal);
            Assert.Equal(2, plan.Activations.Count(use => use.PermanentId == source.InstanceId));
            await game.SubmitAsync(new ChooseManaCommand([], Plan: plan) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            await Next(channel);
            Assert.Contains(game.LiveStack.GetAll().OfType<Majik.Core.Spells.Spell>(), item => item.Card.Name == "Baleful Strix");
            Assert.True(game.Alice.ManaPool.IsEmpty);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    [Theory]
    [InlineData("Stony Silence", false)]
    [InlineData("Damping Matrix", true)]
    public async Task ARestrictionOnlyStopsManaWhenItAppliesToManaAbilities(string restriction, bool allowed)
    {
        using var game = Table.New();
        game.Place(game.Bob, restriction);
        var source = (Permanent)game.Place(game.Alice, "Celestial Prism");
        var green = source.EffectiveAbilities.OfType<ManaAbility>().Single(ability => ability.ManaGenerated == ManaCost.Parse("G"));
        game.AddMana(game.Alice, "CC");

        Assert.Equal(allowed, await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, green)));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse(allowed ? "G" : "CC")), game.Alice.ManaPool.Counts);
        Assert.Equal(allowed, source.IsTapped);
    }

    [Fact]
    public void AFreeLandIsPreferredAndDoubleTappingOneLandCannotPay()
    {
        using var game = Table.New();
        var ruins = (Permanent)game.Place(game.Alice, "Ruins of Trokair");
        var plains = (Permanent)game.Place(game.Alice, "Plains");
        var one = new PaymentRequest(TotalCost.OfMana(ManaCost.Parse("{W}"), Majik.Core.Mana.ManaSpendContext.None),
            PaymentContext.For(game.Alice), null);
        var use = Assert.Single(one.Proposal!.Activations);
        Assert.Equal(plains.Ref, use.Source);

        plains.Tap();
        var all = new PaymentRequest(TotalCost.OfMana(ManaCost.Parse("{W}{W}{W}"), Majik.Core.Mana.ManaSpendContext.None),
            PaymentContext.For(game.Alice), null);
        Assert.NotNull(all.Check(all.AnswerFrom([ruins, ruins])));
        Assert.False(ruins.IsTapped);
    }

    [Fact]
    public async Task ABoardOfManyLandsOffersAndPaysALargeGenericManaPrice()
    {
        using var game = Table.New();
        var you = game.Alice;
        var lands = new[] { "Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes" }
            .SelectMany(name => Enumerable.Range(0, 5).Select(_ => (Permanent)game.Place(you, name))).ToArray();
        lands[0].Tap();
        lands[1].Tap();
        var source = game.Place(you, "Kaleidostone");
        var spell = Spell(game, "{U}{U}");
        using var faults = EngineDiagnostics.Collect();
        game.Script(you).QueueMana(request =>
        {
            Assert.Null(request.Options.AutoPayUnavailable);
            var offered = Assert.Single(request.Options.Sources, option => ReferenceEquals(option.Source, source));
            Assert.True(offered.SpendsPermanent);
            Assert.Equal("Sacrifices Kaleidostone. Costs {5} from your mana pool", offered.CostNote);
            return request.AnswerFrom([source, lands[2], lands[5], lands[10], lands[15], lands[20], lands[25]]);
        });

        Assert.True(await game.CastAsync(you, spell));
        Assert.Empty(faults.Faults);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("WBRG")), you.ManaPool.Counts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsKeepSacrificialSourcesWhenTheFreeLandPays(bool externalBot)
    {
        using var game = Table.New(atLeast: 4);
        var outpost = (Permanent)game.Place(game.Alice, "Abandoned Outpost");
        var island = (Permanent)game.Place(game.Alice, "Island");
        var request = new PaymentRequest(TotalCost.OfMana(ManaCost.Parse("{U}"), Majik.Core.Mana.ManaSpendContext.None),
            PaymentContext.For(game.Alice), null);
        IPlayerAgent bot = externalBot ? new BotPlayerAgent(game.Alice, new BotConfig("generic", PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        var answer = await bot.ChoosePaymentAsync(game.Context(), request);
        Assert.False(answer.IsCancelled);
        var plan = answer.Plan ?? request.Proposal!;
        var result = await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context());
        Assert.True(result.Paid);
        Assert.True(outpost.IsPresentOnBattlefield);
        Assert.False(outpost.IsTapped);
        Assert.True(island.IsTapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseARepeatableFilterToPayForAHeldSpell(bool externalBot)
    {
        using var game = Table.New(atLeast: 4);
        var source = (Permanent)game.Place(game.Alice, "Prismite");
        game.AddMana(game.Alice, "CCCC");
        var spell = Spell(game, "{U}{B}");
        var request = new PaymentRequest(TotalCost.OfMana(ManaCost.Parse(spell.ManaCost), Majik.Core.Mana.ManaSpendContext.None),
            PaymentContext.For(game.Alice), spell);
        IPlayerAgent bot = externalBot ? new BotPlayerAgent(game.Alice, new BotConfig("generic", PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        var answer = await bot.ChoosePaymentAsync(game.Context(), request);
        Assert.False(answer.IsCancelled);
        var plan = answer.Plan ?? request.Proposal!;
        Assert.Equal(2, plan.Activations.Length);
        Assert.All(plan.Activations, use => Assert.Equal(source.Ref, use.Source));
        game.Script(game.Alice).QueueMana(_ => answer);

        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.False(source.IsTapped);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [InlineData("Prismite", "Baleful Strix", "CCCC")]
    [InlineData("Apprentice Wizard", "Mind Stone", "U")]
    public async Task ASeededFourSeatGameFinishesAfterTheBotUsesTheMana(string name, string spellName, string funding)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: 38);
        using var faults = EngineDiagnostics.Collect();
        game.SetTurn(game.Alice);
        foreach (var player in game.Players)
        {
            if (player != game.Alice)
                for (var i = 0; i < 3; i++) game.Place(player, "Forest");
            for (var i = 0; i < (player == game.Alice ? 8 : 3); i++)
                game.Place(player, i % 2 == 0 ? "Forest" : "Grizzly Bears", ZoneType.Library);
        }
        var bots = game.Players.Select((seat, index) =>
            new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: 38 + index, PrioritySearchEnabled: false))).ToArray();
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        var spell = game.Place(game.Alice, spellName, ZoneType.Hand);
        game.AddMana(game.Alice, funding);
        game.Script(game.Alice).QueueMana(request =>
        {
            var answer = bots[0].ChoosePaymentAsync(game.Context(), request).GetAwaiter().GetResult();
            Assert.Contains((answer.Plan ?? request.Proposal)!.Activations, use => use.Source == source.Ref);
            return answer;
        });

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        for (var i = 0; i < bots.Length; i++) game.SetAgent(game.Players[i], bots[i]);
        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 24).WaitAsync(HangGuard.Bound);
        Assert.Empty(faults.Faults);
        Assert.Single(game.Players, player => !player.HasLost);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void AFixedFilterVisitsTheSameSearchStatesAsTheExistingManaAbility(int sources)
    {
        Assert.Equal(Work(constructed: false), Work(constructed: true));

        (bool Pays, long States) Work(bool constructed)
        {
            using var game = Table.New();
            var owner = game.Alice;
            for (var i = 0; i < sources; i++)
            {
                if (constructed) game.Place(owner, "Prismite");
                else
                {
                    var source = new Creature("Mana payment fixture", "{2}", 2, 1);
                    foreach (var option in new[] { "W", "U", "B", "R", "G" })
                        source.AddAbility(new ManaAbility(source, owner, ManaCost.Parse(option), ManaRead.Cost(static () => true),
                            ManaAbilityCosts.PayMana(ManaCost.Parse("{2}")), tapsAsCost: false));
                    game.Place(owner, source);
                }
            }
            game.AddMana(owner, "CCCC");
            var request = new PaymentRequest(TotalCost.OfMana(ManaCost.Parse("{U}{B}"), Majik.Core.Mana.ManaSpendContext.None),
                PaymentContext.For(owner), null);
            ManaPaymentResolver.ResetSearchStates();
            var pays = request.Proposal is not null;
            Assert.Equal(sources != 0, pays);
            return (pays, ManaPaymentResolver.SearchStatesTotal);
        }
    }

    [Theory]
    [InlineData("{R}: Add {B}. Draw a card.")]
    [InlineData("{U}, {T}: Add {C}{C}{C}. Activate only as a sorcery.")]
    [InlineData("{1}: Add one mana of any color. Activate only once each turn. Draw a card.")]
    [InlineData("{T}, Sacrifice this creature: Add {B}{B}. Target player draws a card.")]
    [InlineData("{R}, Sacrifice this creature: Add {R}{R}{R}. Spend this mana only to activate abilities.")]
    [InlineData("{1}: Add {X}.")]
    [InlineData("{1}: Add {R/G}.")]
    [InlineData("{T}, Sacrifice another creature: Add {B}.")]
    [InlineData("-1: Add {B}.")]
    [InlineData("At the beginning of your upkeep, add {B}.")]
    public void AWholeManaReadingRequiresOnlyTheSupportedPriceOutputAndTiming(string printed)
    {
        var row = new CardEntity { Name = "Mana fixture", Layout = "normal", ManaCost = "{1}", TypeLine = "Creature",
            OracleText = printed, Power = "1", Toughness = "1" };
        var line = PrintedLines.Of(row).Single(line => line.Number == 1);
        Assert.Null(new PayAndTapForManaFamily().Read(row, line));
        Assert.Null(new SacrificeForManaFamily().Read(row, line));
    }

    private static Card Spell(TestGame game, string cost) => (Card)game.Place(game.Alice,
        DefinitionBuild.Build(CardDefinition.Artifact("Fixed mana payment fixture", cost).Build(), game.Alice), ZoneType.Hand);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSameColorManaGameRejectsAnAbsentOutputOrMixedColors(bool remove)
    {
        const string name = "Implements of Sacrifice";
        var line = Assert.Single(PaidManaLinesInAGameTests.Family.LinesOf(name)).Text;
        await Play(name, line);
        using var altered = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != name) return definition;
            var face = Assert.Single(definition.Faces);
            var mana = Assert.IsType<TapManaDef>(Assert.Single(face.Abilities));
            var abilities = remove ? Seq<Majik.Core.Layers.AbilityDef>.Empty
                : Seq.Of<Majik.Core.Layers.AbilityDef>(mana with { Outputs = Seq.Of("{W}{U}") });
            return new CardDefinition(name, definition.Layout, Seq.Of(new FaceDef(face.Printed, abilities, face.Spell)),
                definition.DefinitionKey);
        });
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => Play(name, line));
    }

    // CR 602.1, 605.1a, 605.3b. Read the expected costs and mana independently
    // of the definition reader, then exercise every offered result.
    internal static async Task Play(string name, string printed)
    {
        var split = printed.Split(": Add ", 2);
        var paid = Regex.Match(split[0], @"^(?:\{[WUBRGC0-9]+\})+").Value;
        var price = paid.Length == 0 ? ManaCost.Zero : ManaCost.Parse(paid);
        var tap = split[0].Contains("{T}", StringComparison.Ordinal);
        var sacrifice = split[0].Contains("Sacrifice ", StringComparison.Ordinal);
        var once = split[1].EndsWith(". Activate only once each turn.", StringComparison.Ordinal);
        var output = split[1][..split[1].IndexOf('.')];
        string[] options = output switch
        {
            "one mana of any color" => ["{W}", "{U}", "{B}", "{R}", "{G}"],
            "two mana of any one color" or "three mana of any one color" =>
                [.. "WUBRG".Select(color => string.Concat(Enumerable.Repeat(
                    $"{{{color}}}", output.StartsWith("two ", StringComparison.Ordinal) ? 2 : 3)))],
            _ => Regex.Split(output, ", or | or |, "),
        };
        var seed = Regex.Replace(paid, @"\{(\d+)\}", match => new string('C', int.Parse(match.Groups[1].Value)));
        foreach (var chosen in options)
        {
            using var game = Table.New(deck: ScenarioKit.Library);
            var source = (Permanent)game.Place(game.Alice, name);
            var snow = source.Supertypes.Contains(CardSupertype.Snow);
            source.ClearSummoningSickness();
            var abilities = source.EffectiveAbilities.OfType<ManaAbility>().Where(ability =>
                ability.TapsAsCost == tap && ability.CostSacrificesOnlyItsSource == sacrifice
                && (ability.ExtraCost?.Mana ?? ManaCost.Zero) == price
                && (ability.OnceEachTurnLine is not null) == once).ToArray();
            Assert.Equal(options.Select(ManaCost.Parse), abilities.Select(ability => ability.ManaGenerated));
            var ability = Assert.Single(abilities, ability => ability.ManaGenerated == ManaCost.Parse(chosen));
            var action = new PriorityAction.ActivateManaAbility(source, ability);

            if (seed.Length > 0)
            {
                Assert.False(await game.ActAsync(game.Alice, action));
                Assert.True(game.Alice.ManaPool.IsEmpty);
                game.AddMana(game.Alice, seed);
            }
            if (tap)
            {
                source.Tap();
                Assert.False(await game.ActAsync(game.Alice, action));
                Assert.True(source.IsPresentOnBattlefield);
                source.Untap();
            }
            else source.Tap();

            Assert.True(await game.ActAsync(game.Alice, action));
            Assert.Equal(ManaCounts.Of(ManaCost.Parse(chosen), snow), game.Alice.ManaPool.Counts);
            Assert.Equal(sacrifice ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
            if (!sacrifice) Assert.True(source.IsTapped);
            Assert.All(game.Players.Skip(1), player => Assert.True(player.ManaPool.IsEmpty));
            Assert.Empty(game.Services.Stack.GetAll());

            if (!once) continue;
            if (seed.Length > 0) game.AddMana(game.Alice, seed);
            var before = game.Alice.ManaPool;
            foreach (var alternative in abilities)
                Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, alternative)));
            Assert.Equal(before, game.Alice.ManaPool);
        }
    }

}
