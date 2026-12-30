using FluentAssertions;
using Majik.Bot.Heuristic;
using Majik.Bot.Search;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Players.Agents;
using Xunit;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// #3981 — the bot does not propose an activation whose resolution would
/// change nothing now (<see cref="ActivatedAbility.WouldChangeSomething"/>):
/// the full-game gate's no-change rule, applied before choosing. Before, it
/// tapped Ugin's Labyrinth to return nothing 607 times in one gate and
/// connived 0 with Spymaster's Vault.
/// </summary>
public class IdleActivationTests
{
    private static Permanent Put(BotTestScenario s, Player p, string name) =>
        (Permanent)s.Game.Place(p, name);

    private static IEnumerable<IActivatedAbility> Activations(GameContext ctx, Player self, ICard source) =>
        LegalActionEnumerator.ForPriority(ctx, self)
            .OfType<PriorityAction.ActivateAbility>()
            .Where(a => ReferenceEquals(a.Ability.Source, source))
            .Select(a => a.Ability);

    [Theory]
    [InlineData("Bramblesnap", StepStateType.PreCombatMain, false, false)]
    [InlineData("Bramblesnap", StepStateType.PreCombatMain, true, true)]
    [InlineData("Bramblesnap", StepStateType.PostCombatMain, true, false)]
    [InlineData("Telethopter", StepStateType.PreCombatMain, false, false)]
    [InlineData("Telethopter", StepStateType.PreCombatMain, true, true)]
    [InlineData("Root-Kin Ally", StepStateType.PreCombatMain, true, false)]
    [InlineData("Bramblesnap", StepStateType.DeclareAttackers, true, false)]
    [InlineData("Bramblesnap", StepStateType.End, true, false)]
    public async Task CountedTapPreservesAttackersAndBlockers(string name, StepStateType step, bool spare, bool useful)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        if (spare) ((Permanent)game.Place(game.Alice, "Memnite")).HasSummoningSickness = true;
        game.SetTurn(step.IsMain() ? game.Alice : game.Bob, step);
        var ctx = game.Context(game.Alice);
        var action = await new HeuristicBotAgent().ChoosePriorityActionAsync(ctx);
        (action is PriorityAction.ActivateAbility).Should().Be(useful);
        Activations(ctx, game.Alice, source).Any().Should().Be(useful);
        // Bot policy may decline a legal payment. A human may still tap the source.
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
    }

    [Theory]
    [InlineData("Ornithopter", false)]
    [InlineData("Howling Mine", true)]
    public async Task EvasionDoesNotCostAnAttacker(string artifact, bool useful)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Scotty, Chief Engineer");
        source.ClearSummoningSickness();
        ((Permanent)game.Place(game.Alice, artifact)).ClearSummoningSickness();
        game.Place(game.Bob, "Hill Giant");
        var ctx = game.Context(game.Alice);
        Activations(ctx, game.Alice, source).Any().Should().Be(useful);
        var action = await new HeuristicBotAgent().ChoosePriorityActionAsync(ctx);
        (action is PriorityAction.ActivateAbility).Should().Be(useful);
    }

    [Theory]
    [InlineData("Goldfury Strider")]
    [InlineData("Spurred Wolverine")]
    public void TheBotAimsTheCombatBonusAtItsOwnCreature(string name)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        for (var i = 0; i < 2; i++)
            ((Permanent)game.Place(game.Alice, "Mothdust Changeling")).HasSummoningSickness = true;
        game.Place(game.Bob, "Craw Wurm");
        var ctx = game.Context(game.Alice);
        var ability = Assert.IsType<ActivatedAbility>(Assert.Single(Activations(ctx, game.Alice, source)));
        var request = ActivationTargetPreview.Single(ability, ctx, game.Services.Effects)!;
        TargetPolicy.Pick(ctx, game.Alice, request).Should().ContainSingle().Which.Should().BeSameAs(source);
    }

    // CR 509.1h, 506.4b. Once it has blocked, the creature can safely tap for its own pump.
    [Fact]
    public async Task TheBotWaitsUntilItHasBlockedToTapItsOnlyBlocker()
    {
        using var game = new TestGame(seed: 6325);
        var blocker = (Permanent)game.Place(game.Alice, "Bramblesnap");
        var attacker = (Permanent)game.Place(game.Bob, "Elvish Visionary");
        game.Place(game.Bob, "Forest", ZoneType.Library);
        game.SetAgent(game.Alice, new HeuristicBotAgent());
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));
        var activated = game.Record<AbilityActivatedEvent>();

        await game.RunTurnAsync(game.Bob);

        game.Alice.LifeTotal.Should().Be(20);
        activated.Should().ContainSingle(e => ReferenceEquals(e.Ability.Source, blocker));
        attacker.Zone.Should().Be(ZoneType.Graveyard);
        blocker.Zone.Should().Be(ZoneType.Battlefield);
        blocker.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task CountedTapDoesNotSpendTheOnlyCreatureTwiceForManaAndTheTap()
    {
        using var game = new TestGame();
        var horn = (Permanent)game.Place(game.Alice, "Revelsong Horn");
        var elves = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        elves.ClearSummoningSickness();
        var ctx = game.Context(game.Alice);
        Activations(ctx, game.Alice, horn).Should().BeEmpty();
        (await new HeuristicBotAgent().ChoosePriorityActionAsync(ctx)).Should().NotBeOfType<PriorityAction.ActivateAbility>();
    }

    [Theory]
    [InlineData("before combat", true)]
    [InlineData("opponent's turn", false)]
    [InlineData("declared attackers", false)]
    [InlineData("summoning sickness", false)]
    [InlineData("already permitted", false)]
    [InlineData("tapped", false)]
    [InlineData("can't attack", false)]
    public async Task DefenderPermissionIsOfferedToTheBotsOnlyWhenUseful(string position, bool useful)
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Alice, "Wall of One Thousand Cuts");
        var ability = wall.Abilities.OfType<ActivatedAbility>().Single();
        wall.ClearSummoningSickness();
        game.AddMana(game.Alice, "W");
        if (position == "opponent's turn") game.SetTurn(game.Bob);
        if (position == "declared attackers") game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        if (position == "summoning sickness")
        {
            game.Leave(wall, ZoneType.Exile);
            game.Services.Zones.MoveCard(wall, ZoneType.Exile, ZoneType.Battlefield);
        }
        if (position == "already permitted") game.Services.Effects.Register(RuleEffects.AttacksAsThoughNoDefenderThisTurn(wall));
        if (position == "tapped") wall.Tap();
        if (position == "can't attack") game.Services.Effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, wall));
        var context = game.Context(game.Alice);
        Activations(context, game.Alice, wall).Contains(ability).Should().Be(useful);
        var choice = await new HeuristicBotAgent().ChoosePriorityActionAsync(context);
        (choice is PriorityAction.ActivateAbility offered && ReferenceEquals(offered.Ability, ability)).Should().Be(useful);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue("bot policy leaves the printed activation legal");
        await game.ResolveAsync();
        if (useful)
        {
            var eligible = CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects);
            var attack = await new HeuristicBotAgent().DeclareAttackersAsync(game.Context(game.Alice), eligible);
            attack.Attackers.Should().ContainSingle().Which.Attacker.Should().BeSameAs(wall);
        }
    }

    [Fact]
    public async Task ASeededBotGameDoesNotRepeatTheKrotiqActivation()
    {
        using var game = new TestGame(seed: 6283);
        var wall = (Permanent)game.Place(game.Alice, "Krotiq Nestguard");
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 6283));
        var activations = game.Record<AbilityActivatedEvent>();
        await game.RunTurnAsync(game.Alice);
        activations.Should().ContainSingle(e => ReferenceEquals(e.Ability.Source, wall));
        game.Bob.LifeTotal.Should().Be(16);
    }

    // The discarded spell is charged once: a shrink or a kill on the other side is worth it, a +1/+1 counter of the bot's own is not.
    [Theory]
    [InlineData("Hill Giant", true, 1)]
    [InlineData("Grizzly Bears", true, 1)]
    [InlineData("Wall of Omens", false, 0)]
    public async Task Yawgmoth_DiscardsASpellToProliferateOnlyForRealWork(string creature, bool opposing, int discards)
    {
        using var game = new TestGame(seed: 3);
        game.Place(game.Alice, "Yawgmoth, Thran Physician");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Swamp");
        var marked = (Permanent)game.Place(opposing ? game.Bob : game.Alice, creature);
        marked.Counters.Add(opposing ? CounterType.MinusOneMinusOne : CounterType.PlusOnePlusOne);
        game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 3));
        await game.BeginStepAsync(StepStateType.End);
        game.Alice.Zones.Graveyard.GetCards().Count(card => card.Name == "Hill Giant").Should().Be(discards);
    }

    [Fact]
    public void UginsLabyrinth_WithNothingExiled_IsNotProposed_AndWithACardExiled_Is()
    {
        var s = new BotTestScenario();
        var labyrinth = Put(s, s.Self, "Ugin's Labyrinth");

        Activations(s.Context, s.Self, labyrinth).Should().BeEmpty("there is no exiled card to return");

        // CR 607.2a — a card is exiled with the land only while it is in exile.
        labyrinth.AddImprinted(s.Game.Place(s.Self, "Kozilek, Butcher of Truth", Majik.Core.Zones.ZoneType.Exile));
        Activations(s.Context, s.Self, labyrinth).Should().ContainSingle("the exiled card would return to hand");
    }

    [Fact]
    public void SpymastersVault_ConnivesOnlyWhenACreatureDiedThisTurn()
    {
        var s = new BotTestScenario();
        var vault = Put(s, s.Self, "Spymaster's Vault");
        Put(s, s.Self, "Swamp");
        s.Game.Place(s.Self, "Swamp", ZoneType.Library);
        s.Game.Place(s.Self, "Swamp", ZoneType.Library);
        s.AddCreatureToBattlefield(s.Self, "Grizzly Bears", 2, 2);
        var turn = new TurnState();
        var ctx = new GameContext(s.Self, new[] { s.Self, s.Opponent }, s.Self, 1, StepStateType.PreCombatMain, s.Stack,
            landPlayAvailable: false, turnState: turn);

        Activations(ctx, s.Self, vault).Should().BeEmpty("X = 0: conniving 0 changes nothing");

        turn.RecordCreatureDied(s.Opponent);
        var ability = Assert.Single(vault.Abilities.OfType<ActivatedAbility>());
        Assert.Contains(Majik.Core.Api.OfferedPriorityActions.For(ctx, vault.ActiveEffects),
            action => action is PriorityAction.ActivateAbility offer && ReferenceEquals(offer.Ability, ability));
        InstructionWorth.ActivationGain(ability, ctx).Should().BePositive("the target can connive once");
        Activations(ctx, s.Self, vault).Should().ContainSingle("X = 1");

        turn.RecordCreatureDied(s.Opponent);
        Activations(ctx, s.Self, vault).Should().BeEmpty("X = 2 would leave nothing for the next draw step");
    }
    [Theory]
    [InlineData("Basking Broodscale", "Forest")]
    [InlineData("Emperor of Bones", "Swamp")]
    public void Adapt_IsProposedOnce_ThenNotWhileTheCreatureHasCounters(string creature, string land)
    {
        var s = new BotTestScenario();
        var adapter = Put(s, s.Self, creature);
        Put(s, s.Self, land);
        Put(s, s.Self, land);
        Put(s, s.Self, land);

        Activations(s.Context, s.Self, adapter).Should().ContainSingle(a => ReferenceEquals(a.Source, adapter), "no counters yet (CR 701.46a)");

        adapter.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 1);
        Activations(s.Context, s.Self, adapter).Should().BeEmpty("it already has a +1/+1 counter: Adapt would do nothing");
    }

    [Fact]
    public void AdaptGrantedByAgathasSoulCauldron_IsJudgedByTheBearersCounters()
    {
        // The cauldron re-homes Adapt onto a creature that has +1/+1 counters by
        // definition (Dryad Arbor, Delighted Halfling, Young Wolf, Badgermole Cub
        // in the Yawgmoth deck): it can never change anything, and the bot must
        // not tap mana for it. Judged by the bearer, not the exiled card.
        var s = new BotTestScenario();
        var exiled = Put(s, s.Self, "Basking Broodscale");
        var bearer = Put(s, s.Self, "Dryad Arbor");
        Put(s, s.Self, "Forest");
        Put(s, s.Self, "Forest");
        var adapt = exiled.Abilities.OfType<ActivatedAbility>().Single(a => a.Effects.Any(e => e is Effect { Description: var d } && d.StartsWith("Adapt")));
        var granted = adapt.RebindTo(bearer, s.Self);

        granted.WouldChangeAnythingNow(s.Context).Should().BeTrue("the bearer has no counter yet");
        bearer.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 1);
        granted.WouldChangeAnythingNow(s.Context).Should().BeFalse("the bearer has a counter, so Adapt changes nothing");
        adapt.WouldChangeAnythingNow(s.Context).Should().BeTrue("the exiled card's own counters are not the bearer's");
    }

    private static IEnumerable<LoyaltyAbility> LoyaltyOffers(GameContext ctx, Player self, ICard source) =>
        LegalActionEnumerator.ForPriority(ctx, self)
            .OfType<PriorityAction.ActivateLoyaltyAbility>()
            .Where(a => ReferenceEquals(a.Ability.Source, source))
            .Select(a => a.Ability);

    private static Creature Add(BotTestScenario s, Player p, string name, string cost, int pw, int t, bool token = false)
    {
        var c = new Creature(name, cost, pw, t);
        c.ChangeOwner(p);
        c.ChangeController(p);
        p.Game!.Place(p, c, ZoneType.Battlefield);
        if (token) c.MarkAsToken();
        return c;
    }

    [Fact]
    public void GristMinusTwo_IsProposedOnlyWhenTheBotWouldTakeTheSacrifice()
    {
        // #3898 — "You may sacrifice a creature. When you do, destroy target ...":
        // declining leaves only the -2 cost (loyalty down, nothing else), so the
        // bot does not activate it unless it would take the trade.
        var s = new BotTestScenario();
        var grist = Put(s, s.Self, "Grist, the Hunger Tide");
        const int minus2 = -2;
        bool Offered() => LoyaltyOffers(s.Context, s.Self, grist).Any(a => a.LoyaltyChange == minus2);

        Offered().Should().BeFalse("no creature to sacrifice, nothing to destroy");

        var yawgmoth = Add(s, s.Self, "Yawgmoth, Thran Physician", "{2}{B}{B}", 2, 4);
        Offered().Should().BeFalse("only a key creature to give up and no opposing target");

        var memnite = Add(s, s.Opponent, "Memnite", "{0}", 1, 1);
        Offered().Should().BeFalse("Yawgmoth is worth more than a Memnite");

        var goyf = Add(s, s.Opponent, "Tarmogoyf", "{1}{G}", 4, 5);
        Offered().Should().BeFalse("Yawgmoth is worth more than a Tarmogoyf");
        Add(s, s.Self, "Insect", "", 1, 1, token: true);
        Offered().Should().BeTrue("a token for a Tarmogoyf is a good trade");
        LoyaltyOffers(s.Context, s.Self, grist).Should().Contain(a => a.LoyaltyChange == 1, "+1 raises loyalty: always a change");
        _ = memnite; _ = goyf; _ = yawgmoth;
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void GristPlusOneAccountsForWhetherItsFirstMillCanTakeACard(int library, bool offered)
    {
        var s = new BotTestScenario(deck: Enumerable.Repeat("Forest", library).ToArray());
        using var game = s.Game;
        var grist = Put(s, s.Self, "Grist, the Hunger Tide");

        LoyaltyOffers(s.Context, s.Self, grist).Any(ability => ability.LoyaltyChange == 1).Should().Be(offered);
    }

    [Theory]
    [InlineData("Karn, the Great Creator", 1)]
    [InlineData("Karn, the Great Creator", -2)]
    [InlineData("Arlinn, Voice of the Pack", -2)]
    public void OtherLoyaltyEffectsAreStillOfferedWithAnEmptyLibrary(string name, int change)
    {
        var s = new BotTestScenario();
        using var game = s.Game;
        var walker = Put(s, s.Self, name);
        game.Place(s.Self, "Mind Stone");
        game.Place(s.Self, "Sol Ring", ZoneType.Exile);

        LoyaltyOffers(s.Context, s.Self, walker).Should().Contain(ability => ability.LoyaltyChange == change);
    }
}
