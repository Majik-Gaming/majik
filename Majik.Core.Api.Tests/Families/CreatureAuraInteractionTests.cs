using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "plays selected Aura interactions and bot choices")]
[OwnCardRows("lethal toughness and bot attachment are checked with the cards’ other lines present")]
public sealed class CreatureAuraInteractionTests
{
    [Fact]
    public async Task TheAuraEntryTriggerRunsForBothWaysInAndNeverForAFailedCast()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var host = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var cast = await Cast(game, "Angelic Gift", host);
        Assert.Single(game.Alice.Zones.Hand.GetCards());

        var put = (Permanent)game.Place(game.Alice, "Angelic Gift", ZoneType.Hand);
        game.Services.Zones.MoveCard(put, ZoneType.Hand, ZoneType.Battlefield, auraEntry: AuraEntry.AttachedTo(host));
        await game.ResolveAsync();
        Assert.Equal(2, game.Alice.Zones.Hand.GetCards().Count());

        var noTarget = (Permanent)game.Place(game.Alice, "Angelic Gift", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        Assert.True(await game.CastAsync(game.Alice, noTarget, host));
        ScenarioKit.Leave(game, host, ZoneType.Exile);
        await game.ResolveAsync();
        // CR 608.3b, 704.5m: failed Aura spells never enter and the attached Auras fall off.
        Assert.Equal(2, game.Alice.Zones.Hand.GetCards().Count());
        Assert.All(new[] { cast, put, noTarget }, aura => Assert.Equal(ZoneType.Graveyard, aura.Zone));
    }

    [Fact]
    public async Task TheAuraFallsOffIfItsHostStopsBeingACreature()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var host = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var aura = (Permanent)await Cast(game, "Angelic Gift", host);

        game.Services.Effects.Register(TypeEffects.NotACreature(host));
        game.CheckStateBasedActions();
        // CR 704.5m: the Aura goes to the graveyard even if its host stays on the battlefield.
        Assert.True(host.IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Null(aura.AttachedTo);
    }

    [Fact]
    public Task TheSharedEnchantGamePlaysAnAuraOutsideTheRelease()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Take Flight")!;
        Assert.True(CreatureAuraEnchantGame.Selects(card));
        return CreatureAuraEnchantGame.Play(card, 4);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, true, true)]
    [InlineData(4, false, true)]
    public async Task DueDiligenceRechecksItsTargetAgainstTheCurrentOrLastEnchantedCreature(
        int seats, bool movesToTarget, bool leaves)
    {
        using var atLeast = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var target = (Permanent)game.Place(game.Alice, "Hill Giant");
        var aura = (Permanent)game.Place(game.Alice, "Due Diligence", ZoneType.Hand);
        game.AddMana(game.Alice, "2W");
        Assert.True(await game.CastAsync(game.Alice, aura, host));
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        Assert.Same(host, aura.AttachedTo);
        Assert.Equal(4, host.GetEffectivePower());
        Assert.Equal(4, host.GetEffectiveToughness());
        Assert.True(host.HasEffectiveKeyword("Vigilance"));

        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.DoesNotContain(host, request.LegalCandidates);
            Assert.Contains(target, request.LegalCandidates);
            return [target];
        };
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context()));

        // CR 608.2b, 608.2h: recheck against the host the Aura has now, or had when it left.
        if (movesToTarget) aura.AttachTo(target);
        if (leaves) game.Leave(aura, ZoneType.Exile);
        var powerBefore = target.GetEffectivePower();
        var toughnessBefore = target.GetEffectiveToughness();
        await game.ResolveAsync();

        var bonus = movesToTarget ? 0 : 2;
        Assert.Equal(powerBefore + bonus, target.GetEffectivePower());
        Assert.Equal(toughnessBefore + bonus, target.GetEffectiveToughness());
        Assert.Equal(!movesToTarget || !leaves, target.HasEffectiveKeyword("Vigilance"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATemporaryGrantUsesTheLastHostIfThatObjectIsStillThere(bool hostLeaves)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var host = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Aspect of Manticore", ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        game.AddMana(game.Alice, "2R");
        Assert.True(await game.CastAsync(game.Alice, aura, host));
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        Assert.Same(host, aura.AttachedTo);

        if (hostLeaves)
        {
            ScenarioKit.Leave(game, host, ZoneType.Exile);
            game.Services.Zones.MoveCard(host, ZoneType.Exile, ZoneType.Battlefield);
        }
        else ScenarioKit.Leave(game, aura);

        await game.ResolveAsync();
        // CR 400.7, 608.2h: the last host gets the grant unless it has become a new object.
        Assert.Equal(!hostLeaves, host.HasEffectiveKeyword("First strike"));
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    [Theory]
    [InlineData(ZoneType.Graveyard, false)]
    [InlineData(ZoneType.Graveyard, true)]
    [InlineData(ZoneType.Exile, false)]
    [InlineData(ZoneType.Hand, false)]
    public async Task DepartingCreatureTriggersUseTheAurasController(ZoneType destination, bool simultaneous)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var creatureOwner = game.Players[^1];
        var host = (Permanent)game.Place(creatureOwner, "Grizzly Bears");
        if (simultaneous)
        {
            var token = Assert.Single(TokenFactory.CreateCopies(host, creatureOwner, zones: game.Services.Zones));
            ScenarioKit.Leave(game, host, ZoneType.Exile);
            host = token;
        }

        var death = (Permanent)await Cast(game, "Elephant Guide", host);
        var leave = (Permanent)await Cast(game, "Valor of the Worthy", host);
        var griffin = (Permanent)await Cast(game, "Griffin Guide", host);
        var treasure = (Permanent)await Cast(game, "Most Wanted", host);
        var surveil = (Permanent)await Cast(game, "Failed Conversion", host);
        var auras = new[] { death, leave, griffin, treasure, surveil };
        foreach (var aura in auras) aura.ChangeController(game.Carol);
        var looks = game.Record<KeywordActionEvent>();

        // CR 603.3a, 603.10a: use the previous attachment and the controller of the Aura at the event.
        if (simultaneous)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCardsTo([new ZoneMove(host, destination, creatureOwner),
                .. auras.Select(aura => new ZoneMove(aura, ZoneType.Graveyard, game.Alice))]);
        }
        else ScenarioKit.Leave(game, host, destination);

        await game.ResolveAsync();
        var tokens = game.Carol.Zones.Battlefield.GetCards().OfType<Permanent>().ToArray();
        Assert.Single(tokens, token => token.Subtypes.Contains(CardSubtype.Spirit));
        var died = destination == ZoneType.Graveyard ? 1 : 0;
        Assert.Equal(died, tokens.Count(token => token.Subtypes.Contains(CardSubtype.Elephant)));
        Assert.Equal(died, tokens.Count(token => token.Subtypes.Contains(CardSubtype.Griffin)));
        Assert.Equal(2 * died, tokens.Count(token => token.Subtypes.Contains(CardSubtype.Treasure)));
        Assert.All(tokens, token => Assert.Same(game.Carol, token.Owner));
        Assert.Equal(died, looks.Count(look => look.Player == game.Carol && look.Action.Equals("surveil", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(looks, look => look.Player != game.Carol);
        Assert.Empty(game.Alice.Zones.Battlefield.GetCards());
        Assert.Empty(game.Players[^1].Zones.Battlefield.GetCards());
    }

    [Fact]
    public async Task ALostControllerCannotReceiveThePendingToken()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var host = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        await Cast(game, "Elephant Guide", host);
        ScenarioKit.Leave(game, host);
        game.Game.Leave(game.Alice, LeaveReason.Conceded);

        // CR 800.4d: a trigger controlled by a player who left isn't put on the stack.
        await game.ResolveAsync();
        Assert.True(game.Alice.HasLost);
        Assert.DoesNotContain(game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()),
            card => card.Subtypes.Contains(CardSubtype.Elephant));
    }

    [Fact]
    public async Task FallingOffOrBeingDestroyedTriggersAnAuraButMovingItFromHandDoesNot()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var falling = await Cast(game, "Mantle of the Wolf", host);
        ScenarioKit.Leave(game, host);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, falling.Zone);
        Assert.Equal(2, Wolves(game.Alice));

        var second = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var destroyed = await Cast(game, "Mantle of the Wolf", second);
        await Cast(game, "Disenchant", destroyed);
        Assert.Equal(4, Wolves(game.Alice));

        var fromHand = game.Place(game.Alice, "Mantle of the Wolf", ZoneType.Hand);
        game.Services.Zones.MoveCard(fromHand, ZoneType.Hand, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(4, Wolves(game.Alice));
    }

    [Fact]
    public async Task TheLethalAuraFallsOffAndItsControllerSurveils()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var host = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var looked = game.Alice.Zones.Library.GetCards().Take(2).ToArray();
        game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([looked[0]], [looked[1]]));
        var aura = await Cast(game, "Failed Conversion", host);
        Assert.Equal(ZoneType.Graveyard, host.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Contains(looked[0], game.Alice.Zones.Graveyard.GetCards());
        Assert.Same(looked[1], game.Alice.Zones.Library.GetCards().First());
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Ancestral Vengeance")]
    [InlineData("Riot Spikes")]
    [InlineData("Sicken")]
    [InlineData("World-Weary")]
    public async Task LethalToughnessSendsTheCreatureAndTheUnattachedAuraToTheGraveyard(string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var host = (Permanent)game.Place(game.Players[^1], "Savannah Lions");
        var friendly = game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).OtherTargets = _ => [friendly];

        var aura = await Cast(game, name, host);

        // CR 704.5f, 704.5m: zero toughness puts the host in the graveyard before its Aura falls off.
        Assert.Equal(ZoneType.Graveyard, host.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Equal(ZoneType.Battlefield, friendly.Zone);
    }

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public async Task ReturningTheAuraBetweenDeclarationsLetsTheCreatureBlock()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var defender = game.Players[^1];
        var host = (Permanent)game.Place(defender, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        host.ClearSummoningSickness();
        attacker.ClearSummoningSickness();
        var cage = (Permanent)await Cast(game, "Cage of Hands", host);
        Assert.False(BlockLegality.CanAttack(host, out _));
        Assert.False(BlockLegality.CanBlock(host, attacker, game.Services.Effects));

        var ability = Assert.Single(cage.Abilities.OfType<ActivatedAbility>());
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Alice, "1W");
            return new PriorityAction.ActivateAbility(ability, []);
        });
        var combat = await KeywordLines.Fight(game, game.Alice, defender, [attacker], (host, attacker));

        Assert.Equal(ZoneType.Hand, cage.Zone);
        Assert.True(combat.Blocked(host, attacker));
        Assert.Equal(2, combat.DealtBy(host, attacker));
        Assert.Equal(ZoneType.Graveyard, host.Zone);
        Assert.Equal(20, defender.LifeTotal);
    }

    [Fact]
    public async Task TheGrantedUpkeepBelongsToTheCreatureController()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await Cast(game, "Pillory of the Sleepless", host);
        host.ChangeController(game.Players[^1]);
        var formerLife = game.Bob.LifeTotal;
        var auraControllersLife = game.Alice.LifeTotal;
        var hostsLife = game.Players[^1].LifeTotal;
        await game.RunTurnAsync(game.Bob);
        await game.RunTurnAsync(game.Alice);
        await game.RunTurnAsync(game.Players[^1]);
        Assert.Equal(formerLife, game.Bob.LifeTotal);
        Assert.Equal(auraControllersLife, game.Alice.LifeTotal);
        Assert.Equal(hostsLife - 1, game.Players[^1].LifeTotal);
    }

    [Fact]
    public async Task AnAuraWithConvokeCanUseACreatureToPayItsColoredCost()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var aura = (Permanent)game.Place(game.Alice, "Astral Wingspan", ZoneType.Hand);
        var payer = (Permanent)game.Place(game.Alice, "Wind Drake");
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "4");
        game.Script(game.Alice).QueueChoice(_ => [payer]);

        Assert.True(await game.CastAsync(game.Alice, aura, host));
        Assert.True(payer.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
        Assert.Single(game.Alice.Zones.Hand.GetCards());
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Elephant Guide", "Forest", true, true)]
    [InlineData("Elephant Guide", "Forest", true, false)]
    [InlineData("Pillory of the Sleepless", "Plains", false, true)]
    [InlineData("Pillory of the Sleepless", "Plains", false, false)]
    public async Task TheBotPicksTheRightSideAndWaitsForATarget(string name, string land, bool helps, bool clientBot)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, land);
        if (!helps) game.Place(game.Alice, "Swamp");
        game.SetAgent(game.Alice, clientBot ? BotSeat.Create(game.Alice, "Aura fixture", seed: 62) : new HeuristicBotAgent());
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(ZoneType.Hand, aura.Zone);
        Assert.Null(aura.AttachedTo);

        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var foe = (Permanent)game.Place(game.Players[^1], "Colossal Dreadmaw");
        await game.RunTurnAsync(game.Alice, turn: 3);
        Assert.Same(helps ? own : foe, aura.AttachedTo);
    }

    private static int Wolves(Player player) => player.Zones.Battlefield.GetCards().OfType<Permanent>()
        .Count(card => card.Subtypes.Contains(CardSubtype.Wolf));

    private static async Task<ICard> Cast(TestGame game, string name, ICard target)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, KeywordLines.Mana(card.ManaCost));
        Assert.True(await game.CastAsync(game.Alice, card, target));
        await game.ResolveAsync();
        return card;
    }
}
