using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SacrificeTriggerRulesTests
{
    private const string Tracker = "Tireless Tracker";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TrackerInvestigatesAndGrowsEvenIfTheClueDrawIsCountered(int seats)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.SetTurn(game.Alice);
        var tracker = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, Tracker, "2G"));
        await game.ResolveAsync();

        var forest = Assert.IsType<Land>(game.Place(game.Alice, "Forest", ZoneType.Hand));
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest)));
        await game.ResolveAsync();

        var clue = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Alice.Zones.Battlefield.GetCards(),
            card => card is Permanent { IsToken: true } && card.HasSubtype(CardSubtype.Clue)));
        var activation = Assert.Single(clue.Abilities.OfType<IActivatedAbility>());
        game.AddMana(game.Alice, "2");
        Assert.True(await game.ActivateAsync(game.Alice, activation));
        await CounterAbilityGame.PutPending(game, game.Alice);

        var stack = game.Services.Stack.TargetableOnStack();
        Assert.Equal(2, stack.Count);
        Assert.IsAssignableFrom<IActivatedAbility>(StackEntry.Unwrap(stack[0]));
        Assert.Same(tracker, Assert.IsAssignableFrom<ITriggeredAbility>(StackEntry.Unwrap(stack[1])).Source);

        var hand = game.Alice.Zones.Hand.Count;
        await ScenarioKit.Cast(game, game.Bob, "Stifle", "U", stack[0]);
        await game.ResolveAsync();
        Assert.Equal(hand, game.Alice.Zones.Hand.Count);
        Assert.Equal(1, tracker.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [SecondEffectCase]
    public async Task SacrificesUseTheLastSubtypeAndControllerEvenWithAnExileReplacement(int seats, bool exile)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var tracker = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, Tracker));
        var you = game.Players[^1];
        tracker.ChangeController(you);
        game.SetTurn(you);
        if (exile) await ScenarioKit.PutReplacement(game, game.Alice, ScenarioKit.GraveyardReplacement);

        var printedClue = SacrificeEventGame.Fodder(game, you, ObjectFilter.Is(CardSubtype.Clue));
        var gainedClue = SacrificeEventGame.Fodder(game, you, ObjectFilter.Is(CardType.Artifact) & ObjectFilter.Is(CardType.Creature));
        var lostClue = SacrificeEventGame.Fodder(game, you, ObjectFilter.Is(CardSubtype.Clue));
        var rivalClue = SacrificeEventGame.Fodder(game, game.Alice, ObjectFilter.Is(CardSubtype.Clue));
        var destroyed = SacrificeEventGame.Fodder(game, you, ObjectFilter.Is(CardSubtype.Clue));
        var exiled = SacrificeEventGame.Fodder(game, you, ObjectFilter.Is(CardSubtype.Clue) & ObjectFilter.Is(CardType.Creature));
        var stateBased = SacrificeEventGame.Fodder(game, you, ObjectFilter.Is(CardSubtype.Clue) & ObjectFilter.Is(CardType.Creature));
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(TypeEffects.AddSubtype(gainedClue, CardSubtype.Clue));
            game.Services.Effects.Register(new DefinedEffect(
                ContinuousEffectDef.Of(Selector.Source, new LayerPart.Type(TypeChange.Remove(subtypes: [CardSubtype.Clue]))),
                Layer.Type, lostClue, whileOnBattlefield: true));
        }
        Assert.True(gainedClue.GetEffectiveSubtypes().Contains(CardSubtype.Clue));
        Assert.False(lostClue.GetEffectiveSubtypes().Contains(CardSubtype.Clue));
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        await SacrificeEventGame.Pay(game, you, printedClue);
        await SacrificeEventGame.Pay(game, you, gainedClue);
        await SacrificeEventGame.Pay(game, you, lostClue);
        await SacrificeEventGame.Pay(game, game.Alice, rivalClue);
        await ScenarioKit.Cast(game, game.Alice, "Naturalize", "1G", destroyed);
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, "Swords to Plowshares", "W", exiled);
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, "Dismember", "1BB", stateBased);
        await game.ResolveAsync();

        Assert.Equal(4, sacrifices.Count);
        Assert.Equal(exile ? ZoneType.Exile : ZoneType.Graveyard, printedClue.Zone);
        Assert.Equal(2, tracker.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    [InlineData(4, 100)]
    public async Task SimultaneousSacrificesCountIndividualCluesOrTheirBatch(int seats, int clues)
    {
        using var game = new TestGame(alice: new(Deck: ["Living End", .. Enumerable.Repeat("Forest", clues + 3)]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        game.SetTurn(you);
        Permanent Witness(string head) => (Permanent)game.Place(you, DefinitionBuild.Build(
            CardDefinition.Enchantment("Sacrifice witness", "{1}")
                .WithAbility(TriggerProductGame.Frame(head, "you gain 1 life")).Build(), you));
        var single = Witness(SacrificeEventGame.Head);
        var grouped = Witness(SacrificeTriggerFamily.Head + "one or more Clues");
        var life = you.LifeTotal;
        for (var i = 0; i < clues; i++)
            SacrificeEventGame.Fodder(game, you, ObjectFilter.Is(CardSubtype.Clue) & ObjectFilter.Is(CardType.Creature));
        SacrificeEventGame.Fodder(game, game.Bob, ObjectFilter.Is(CardSubtype.Clue) & ObjectFilter.Is(CardType.Creature));
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        game.Script(you).QueueYesNo(true);
        await ScenarioKit.Cast(game, you, "Violent Outburst", "1RG");
        await game.ResolveAsync();

        Assert.Equal(clues + 1, sacrifices.Count);
        var batch = Assert.Single(sacrifices.Select(sacrifice => sacrifice.Simultaneous).Distinct());
        Assert.NotNull(batch);
        Assert.Equal(life + clues + (clues > 0 ? 1 : 0), you.LifeTotal);
        Assert.True(single.IsPresentOnBattlefield);
        Assert.True(grouped.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PayingBodyDroppersActivationGrowsItBeforeGivingItMenace(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Body Dropper");
        var fodder = game.Place(you, "Grizzly Bears");
        game.AddMana(you, "BR");
        game.Script(you).QueueChoice(legal => [Assert.Single(legal, card => ReferenceEquals(card, fodder))]);
        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        await CounterAbilityGame.PutPending(game, you);
        Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);

        await CounterAbilityGame.ResolveTop(game);
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.False(source.HasEffectiveKeyword("Menace"));
        await game.ResolveAsync();
        Assert.True(source.HasEffectiveKeyword("Menace"));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task PayingKelsActivationOffersTheDrawBeforeIndestructible(int seats, bool pay)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Kels, Fight Fixer");
        var fodder = game.Place(you, "Grizzly Bears");
        game.AddMana(you, "1BB");
        game.Script(you).QueueChoice(legal => [Assert.Single(legal, card => ReferenceEquals(card, fodder))]);
        game.Script(you).QueueYesNo(pay);
        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        await CounterAbilityGame.PutPending(game, you);
        Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);

        await CounterAbilityGame.ResolveTop(game);
        Assert.Equal(pay ? 1 : 0, you.Zones.Hand.Count);
        Assert.False(source.HasEffectiveKeyword("Indestructible"));
        await game.ResolveAsync();
        Assert.True(source.HasEffectiveKeyword("Indestructible"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AQueuedBroomThatBecomesASagaCopiesItsReadAheadEntry(int seats)
    {
        const string war = "The Elder Dragon War";
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var broom = (Permanent)game.Place(you, "Sorcerer's Broom");
        var saga = (Permanent)game.Place(game.Bob, war);
        var clue = game.Place(you, TokenFactory.CreateClue(you));
        game.AddMana(you, "5");
        Assert.True(await game.ActivateAsync(you, Assert.Single(clue.Abilities.OfType<IActivatedAbility>())));
        await CounterAbilityGame.PutPending(game, you);
        Assert.Same(broom, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);

        // The original firing keeps its instruction. The copy reads the source's current copiable values (CR 707.2).
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, broom, saga, expiresAtEndOfTurn: true);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueMode(1);
        await game.ResolveAsync();

        var token = Assert.Single(you.Zones.Battlefield.GetCards().OfType<Permanent>(), permanent => permanent.IsToken);
        Assert.Equal(war, token.GetEffectiveName());
        Assert.Equal(2, token.SagaState!.LoreCounters);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsSpendAvailableManaToDrawAndGrowTracker(bool desktop)
    {
        for (var seed = 1; seed <= 10; seed++)
        {
            using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), seed: seed);
            var you = game.Alice;
            var tracker = (Permanent)game.Place(you, Tracker);
            var clue = game.Place(you, TokenFactory.CreateClue(you));
            // Use the desktop deck profile that values a card draw over holding the Clue.
            IPlayerAgent bot = desktop ? BotSeat.Create(you, "AzoriusControl", seed: seed) : new HeuristicBotAgent();

            game.SetAgent(you, bot);
            game.SetTurn(game.Bob, StepStateType.End);
            await game.ResolveAsync();
            Assert.True(Assert.IsAssignableFrom<Permanent>(clue).IsPresentOnBattlefield);

            if (desktop)
            {
                game.Place(you, "Wastes");
                game.Place(you, "Wastes");
            }
            else game.AddMana(you, "2");
            await game.ResolveAsync();
            Assert.False(Assert.IsAssignableFrom<Permanent>(clue).IsPresentOnBattlefield, $"seed {seed}");

            Assert.Equal(1, you.Zones.Hand.Count);
            Assert.Equal(1, tracker.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopiedTriggerGrowsTheSameIncarnation(int seats)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var tracker = (Permanent)game.Place(you, Tracker);
        var fodder = SacrificeEventGame.Fodder(game, you, ObjectFilter.Is(CardSubtype.Clue));
        await SacrificeEventGame.Pay(game, you, fodder);
        await CounterAbilityGame.PutPending(game, you);
        var entry = Assert.IsType<StackEntry>(Assert.Single(game.Services.Stack.TargetableEntries()));
        using (game.Game.EnterScope())
            Assert.NotNull(OntoTheStack.TryCopyTrigger(game.Services.Stack, entry, you, game.Services.EventBus));

        await CounterAbilityGame.ResolveTop(game);
        Assert.Equal(1, tracker.Counters.Count(CounterType.PlusOnePlusOne));
        var old = tracker.Ref;
        game.Leave(tracker, ZoneType.Exile);
        game.Enter(you, tracker);
        Assert.NotEqual(old, tracker.Ref);
        if (seats == 4) _ = game.Game.ConcedeWhenNextChecked(game.Bob);

        await game.ResolveAsync();
        Assert.Equal(0, tracker.Counters.Count(CounterType.PlusOnePlusOne));
        if (seats == 4) Assert.True(game.Bob.HasLost);
    }

    [Theory]
    [InlineData("a creature", 1)]
    [InlineData("another creature", 0)]
    [InlineData("this creature", 1)]
    [InlineData("one or more other creatures", 0)]
    public async Task TheSourceCanSeeItsOwnSacrificeOnlyWhenTheHeadIncludesIt(string noun, int count)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var definition = CardDefinition.Creature("Sacrifice witness", "{1}", 2, 2)
            .WithAbility(new TapManaDef(Seq.Of("{C}"), SacrificeSelf: true))
            .WithAbility(TriggerProductGame.Frame(SacrificeTriggerFamily.Head + noun, "you gain 1 life")).Build();
        var witness = (Permanent)game.Place(you, DefinitionBuild.Build(definition, you));
        witness.ClearSummoningSickness();
        await SacrificeEventGame.Pay(game, you, witness);
        Assert.Equal(count, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(20 + count, you.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplayAtTheBroomsPaymentCanDeclineIndependently(int seats)
    {
        const string broom = "Sorcerer's Broom";
        const int seed = 348769603;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var inspector = table.In(table.Alice, ZoneType.Hand, "Thraben Inspector");
        GameSnapshot? saved = null;
        PromptDto? offer = null;
        ObjectRef? source = null;
        string? fingerprint = null;
        var cast = false;
        var activated = false;
        table.Observe = prompt =>
        {
            if (prompt.YesNoView?.SourceCardName != broom) return;
            Assert.Null(saved);
            var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.CurrentlyResolving);
            source = firing.SourceObject;
            fingerprint = Print(live);
            offer = prompt;
            saved = live.SaveSnapshot();
        };
        await table.RunAsync(prompt =>
        {
            if (!cast && prompt.LegalActions?.CastableCardIds.Contains(inspector.InstanceId) == true)
            {
                cast = true;
                return LiveTable.Cast(inspector);
            }
            var clue = live.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().FirstOrDefault(card =>
                card.IsToken && card.GetEffectiveSubtypes().Contains(CardSubtype.Clue));
            if (activated || clue is null || prompt.LegalActions?.ActivatableAbilities.FirstOrDefault(ability =>
                    ability.PermanentInstanceId == clue.InstanceId) is not { } activation) return null;
            activated = true;
            return new ActivateAbilityCommand(activation.PermanentInstanceId, activation.AbilityId);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(offer);
        Assert.Single(Copies(live));

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        var serialized = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var fork = await GameFacade.FromSnapshot(serialized, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var question = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var next)) question = next;
        Assert.Equal(offer.YesNoView, question.YesNoView);
        Assert.Equal(fork.Alice.Id, question.PlayerId);
        var replayed = Assert.IsType<TriggeredAbility>(fork.LiveStack.CurrentlyResolving);
        Assert.Equal(source, replayed.SourceObject);
        Assert.Same(fork.Alice, replayed.Controller);
        Assert.Equal(fingerprint, Print(fork));

        await fork.SubmitAsync(new ChooseYesNoCommand(false) { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
        var priority = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        Assert.Contains(nameof(PassPriorityCommand), priority.ExpectedKinds);
        Assert.Empty(Copies(fork));
        Assert.Single(Copies(live));

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Thraben Inspector"], Battlefield: [broom, .. Enumerable.Repeat("Plains", 6)],
                Library: ScenarioKit.Library);
            var position = seats == 2 ? LiveTable.Create(alice, new()) : LiveTable.Create(alice, new(), new(), new());
            position.Seed = seed;
            position.KeepOpeningHands = true;
            return position;
        }

        static IEnumerable<Permanent> Copies(GameFacade facade) =>
            facade.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.Name == broom);

        static string Print(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACluePaidToCastASpellStillTriggersIfTheSpellIsCountered(int seats)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var tracker = (Permanent)game.Place(you, Tracker);
        var clue = game.Place(you, TokenFactory.CreateClue(you));
        var target = game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(you);
        game.Script(you).QueueChoice(legal => [Assert.Single(legal, candidate => ReferenceEquals(candidate, clue))]);

        await ScenarioKit.Cast(game, you, "Rite of Oblivion", "WB", target);
        var paidSpell = Assert.Single(game.Services.Stack.TargetableOnStack());
        await CounterAbilityGame.PutPending(game, you);
        Assert.Same(tracker, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", paidSpell);
        await game.ResolveAsync();

        Assert.Equal(1, tracker.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(Assert.IsAssignableFrom<Permanent>(target).IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(0, ZoneType.Exile)]
    [InlineData(1, ZoneType.Hand)]
    public async Task BothReplacementsPreserveTheSamePaidSacrifice(int order, ZoneType destination)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var you = game.Alice;
        var tracker = (Permanent)game.Place(you, Tracker);
        var clue = game.Place(you, TokenFactory.CreateClue(you));
        foreach (var zone in new[] { ZoneType.Exile, ZoneType.Hand })
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, clue) && move.ToZone == ZoneType.Graveyard,
                (move, _) => move with { ToZone = zone }, tag: "Clue to " + zone));

        game.Script(you).QueueReplacementOrder(order);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.AddMana(you, "2");
        Assert.True(await game.ActivateAsync(you, Assert.Single(clue.Abilities.OfType<IActivatedAbility>())));

        Assert.Single(game.Script(you).ReplacementOrdersAsked);
        var payment = Assert.Single(sacrifices);
        Assert.Equal(destination, payment.Move!.ToZone);
        Assert.True(payment.Cause.IsCost);
        await game.ResolveAsync();
        Assert.Equal(1, tracker.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, "a token", 0)]
    [InlineData(4, "a token", 0)]
    [InlineData(2, "a nontoken permanent", 1)]
    [InlineData(4, "a nontoken permanent", 1)]
    public async Task TokensAndNontokensAreDistinguishedAtPayment(int seats, string noun, int afterCard)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var frame = TriggerProductGame.Frame(SacrificeTriggerFamily.Head + noun, "you gain 1 life");
        game.Place(you, DefinitionBuild.Build(CardDefinition.Enchantment("Sacrifice witness", "{1}").WithAbility(frame).Build(), you));
        var clue = ObjectFilter.Is(CardSubtype.Clue);
        var life = you.LifeTotal;

        await SacrificeEventGame.Pay(game, you, SacrificeEventGame.Fodder(game, you, clue));
        await game.ResolveAsync();
        Assert.Equal(life + afterCard, you.LifeTotal);

        await SacrificeEventGame.Pay(game, you, SacrificeEventGame.Fodder(game, you, clue & ObjectFilter.Token));
        await game.ResolveAsync();
        Assert.Equal(life + 1, you.LifeTotal);
    }
}

/// <summary>Real sacrifice payments on either side of the table (CR 701.21a, 603.10a).</summary>
internal sealed class SacrificeEventGame : TriggerEventGame
{
    internal const string Head = SacrificeTriggerFamily.Head + "a Clue";
    internal override string Id => "sacrifice";
    internal override IReadOnlyList<string> Heads => [Head];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var when = SacrificeTriggerFamily.ReadHead(head, null)!;
        var foe = game.Players.Last(player => player != you);
        var pending = game.Services.Triggers.PendingCount;

        await PayForProduct(game, foe, when.What!);
        await PayForProduct(game, you, ObjectFilter.Is(CardType.Creature));
        Assert.Equal(pending, game.Services.Triggers.PendingCount);

        await PayForProduct(game, you, when.What!);
        Assert.Same(you, Assert.Single(game.Services.Triggers.QueuedSince(pending), ability => ability.Source == source).Controller);
        var check = watch();
        await game.ResolveAsync();
        check(1);
    }

    private static async Task PayForProduct(TestGame game, Player payer, ObjectFilter filter)
    {
        // A sacrificed token ceases to exist before the firing chooses targets (CR 603.3d, 704.5d).
        var fodder = Fodder(game, payer, filter & ObjectFilter.Token);
        var startingMana = payer.ManaPool.Units;
        await Pay(game, payer, fodder);
        // The instruction's fixture provides its own payment. Keep only the mana that was there before this setup action.
        using var scope = game.Game.EnterScope();
        payer.TakeBackMana(payer.ManaPool.Units.Except(startingMana).ToArray());
    }

    // A real sacrifice cost without leaving an extra draw or other effect on the stack.
    internal static async Task Pay(TestGame game, Player payer, Permanent fodder)
    {
        var ability = Assert.Single(fodder.Abilities.OfType<IManaAbility>());
        Assert.True(await game.ActAsync(payer, new PriorityAction.ActivateManaAbility(fodder, ability)));
    }

    internal static Permanent Fodder(TestGame game, Player controller, ObjectFilter filter, ObjectFilter? misses = null)
    {
        var types = new HashSet<CardType>();
        var subtypes = new HashSet<CardSubtype>();
        var supertypes = new HashSet<CardSupertype>();
        var colors = new HashSet<Majik.Core.ValueObjects.ManaColor>();
        var keywords = new HashSet<string>(StringComparer.Ordinal);
        var forbiddenType = (CardType?)null;
        var token = false;
        Collect(filter);
        const string name = "Sacrifice payment fixture";
        var definition = types.Contains(CardType.Creature) ? CardDefinition.Creature(name, "{1}", 2, 4)
            : types.Contains(CardType.Land) ? CardDefinition.Land(name)
            : types.Contains(CardType.Artifact) ? CardDefinition.Artifact(name, "{1}")
            : types.Contains(CardType.Enchantment) ? CardDefinition.Enchantment(name, "{1}")
            : forbiddenType == CardType.Creature ? CardDefinition.Artifact(name, "{1}")
            : CardDefinition.Creature(name, "{1}", 2, 4);
        foreach (var type in types) definition.WithType(type);
        foreach (var subtype in subtypes) definition.WithSubtype(subtype);
        foreach (var supertype in supertypes) definition.WithSupertype(supertype);
        foreach (var color in colors) definition.WithColorIndicator(color);
        foreach (var keyword in keywords) definition.WithKeyword(keyword);
        definition.WithAbility(new TapManaDef(Seq.Of("{C}"), SacrificeSelf: true));
        var fodder = (Permanent)DefinitionBuild.Build(definition.Build(), controller);
        fodder.IsToken = token;
        game.Place(controller, fodder);
        fodder.ClearSummoningSickness();
        return fodder;

        void Collect(ObjectFilter noun)
        {
            if (ReferenceEquals(noun, misses))
            {
                if (noun is ObjectFilter.Not not) Collect(not.A);
                return;
            }
            switch (noun)
            {
                case ObjectFilter.And both:
                    Collect(both.A);
                    Collect(both.B);
                    break;
                case ObjectFilter.Or either:
                    Collect(either.A);
                    break;
                case ObjectFilter.HasCardType type:
                    types.Add(type.Type);
                    break;
                case ObjectFilter.HasCardSubtype subtype:
                    subtypes.Add(subtype.Subtype);
                    if (SubtypeClasses.PermanentType(subtype.Subtype) is { } kind) types.Add(kind);
                    break;
                case ObjectFilter.IsAToken:
                    token = true;
                    break;
                case ObjectFilter.HasColor color:
                    colors.Add(color.Color);
                    break;
                case ObjectFilter.HasCardSupertype supertype:
                    supertypes.Add(supertype.Supertype);
                    break;
                case ObjectFilter.IsHistoricObject:
                    supertypes.Add(CardSupertype.Legendary);
                    break;
                case ObjectFilter.WithKeyword keyword:
                    keywords.Add(keyword.Keyword);
                    break;
                case ObjectFilter.Not { A: ObjectFilter.HasCardType type }:
                    forbiddenType = type.Type;
                    break;
            }
        }
    }

    internal static IEnumerable<ObjectFilter> Qualities(ObjectFilter filter)
    {
        if (filter is ObjectFilter.And both)
            return Qualities(both.A).Concat(Qualities(both.B));
        return filter is ObjectFilter.HasColor or ObjectFilter.HasCardSupertype or ObjectFilter.WithKeyword
            or ObjectFilter.IsHistoricObject or ObjectFilter.Not { A: ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype }
                ? [filter] : [];
    }

}

internal static partial class TriggeredLineGames
{
    internal const string SacrificeHead = SacrificeTriggerFamily.Head;

    private static async Task PlaySacrifice(TestGame game, Player you, TriggeredWords words, Permanent source, Board board,
        bool sourceLeaves)
    {
        var trigger = SacrificeTriggerFamily.ReadHead(words.Trigger, null)!;
        foreach (var quality in SacrificeEventGame.Qualities(trigger.What!))
        {
            var pending = game.Services.Triggers.PendingCount;
            await SacrificeEventGame.Pay(game, you, SacrificeEventGame.Fodder(game, you, trigger.What!, misses: quality));
            Assert.DoesNotContain(game.Services.Triggers.QueuedSince(pending), fire => fire.Source == source);
            await game.ResolveAsync();
        }
        var targets = Chosen(words, board, source, you);
        Target(game, you, words, targets, () => source);
        if (words.Optional) game.Script(you).QueueYesNo(true);

        if (trigger.What is ObjectFilter.And { A: ObjectFilter.AnyObject, B: ObjectFilter.Not { A: ObjectFilter.IsAToken } })
        {
            var pending = game.Services.Triggers.PendingCount;
            var token = SacrificeEventGame.Fodder(game, you, ObjectFilter.Token);
            await SacrificeEventGame.Pay(game, you, token);
            Assert.DoesNotContain(game.Services.Triggers.QueuedSince(pending), fire => fire.Source == source);
            await game.ResolveAsync();
        }
        var fodder = SacrificeEventGame.Fodder(game, you, trigger.What!);
        await SacrificeEventGame.Pay(game, you, fodder);
        if (sourceLeaves) Leave(game, source);

        var before = Look(game, words, source, you, targets, [], board);
        await game.ResolveAsync();
        Compare(game, you, words, before, Capture(game, words));
        // The source itself meets the noun in the synthetic "another" proof. Sacrifice it too so
        // dropping "another" changes the result, even if the instruction cannot affect a departed source.
        if (trigger.Another && source.IsPresentOnBattlefield
            && LiveDefinition.Matches(trigger.What!, new LiveScope(source, you, source.ActiveEffects) { AtDeclaration = true }, source))
        {
            var outlet = game.Place(you, "Claws of Gix");
            var ability = Assert.Single(outlet.Abilities.OfType<IActivatedAbility>());
            var pending = game.Services.Triggers.PendingCount;
            game.AddMana(you, "1");
            game.Script(you).QueueChoice(legal => [Assert.Single(legal, card => ReferenceEquals(card, source))]);
            Assert.True(await game.ActivateAsync(you, ability));
            Assert.False(source.IsPresentOnBattlefield);
            Assert.DoesNotContain(game.Services.Triggers.QueuedSince(pending), firing => firing.Source == source);
        }
    }
}
