using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// What only the firing knows, read by the copy alone (CR 707.10, 707.10b): in each game the original leaves the
/// stack before anything resolves, so a value the copy did not take shows in the outcome.
/// </summary>
public sealed class TriggerCopyOperandsInAGameTests
{
    // CR 508.7a, 608.2h: the attack the event named, for a copy whose controller declared none.
    [Fact]
    public async Task ACopyOfAnAttackTriggerStillNamesThePlayerThatWasAttacked()
    {
        using var game = Table();
        var spitter = (Permanent)game.Place(game.Alice, "Scorch Spitter");
        spitter.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (spitter, game.Bob));

        await CopyThenRemoveTheOriginal(game, game.Carol);
        await game.ResolveAsync();

        Assert.Equal([20, 19, 20], game.Players.Select(player => player.LifeTotal));
    }

    // CR 702.21a: "that spell" is the exact object that targeted the permanent.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfWardCountersTheSpellThatTargetedThePermanentUnlessItsControllerPays(bool pays)
    {
        using var game = Table();
        var warded = (Permanent)game.Place(game.Alice, "Hulking Raptor");
        game.SetTurn(game.Bob);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        Assert.True(await game.CastAsync(game.Bob, bolt, warded));
        if (pays)
        {
            game.AddMana(game.Bob, "2");
            game.Script(game.Bob).QueueYesNo(true);
        }

        await CopyThenRemoveTheOriginal(game, game.Carol);
        await game.ResolveAsync();

        Assert.Equal(pays ? ZoneType.Graveyard : ZoneType.Battlefield, warded.Zone);
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
    }

    // CR 601.2h, 603.4: the "if" is asked again as the copy resolves, of the mana spent on the original event's spell.
    [Fact]
    public async Task ACopyChecksTheTreasureManaSpentOnTheSpellOfItsEvent()
    {
        using var game = Table();
        game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Creature("Fixture Treasure Watcher", "", 2, 2).WithAbility(
            new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null),
                new EffectDef.DealDamage(DamagedPlayers.Opponents, new QuantityDef.TriggeringSpellManaValue()))
            { If = new ConditionDef.TreasureManaSpentOnTriggeringSpell() }).Build(), game.Alice));
        game.SetTurn(game.Alice);
        var treasure = (Permanent)TokenFactory.CreateTreasure(game.Alice);
        if (treasure.Zone != ZoneType.Battlefield) game.Place(game.Alice, treasure);
        var green = treasure.Abilities.OfType<IManaAbility>().First(ability => ability.ManaGenerated.Green > 0);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(treasure, green)));
        game.AddMana(game.Alice, "1");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand)));

        await CopyThenRemoveTheOriginal(game, game.Bob);
        await game.ResolveAsync();

        Assert.Equal([18, 20, 18], game.Players.Select(player => player.LifeTotal));
    }

    // CR 608.2h: the card types of the spell that was cast, which has left the stack.
    [Fact]
    public async Task ACopyOffersCardsThatShareATypeWithTheSpellOfItsEvent()
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Baral and Kari Zev");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "2G");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Beast Within", ZoneType.Hand),
            game.Place(game.Bob, "Forest")));
        game.Script(game.Alice).QueueFromHand(cards => Assert.Single(cards));

        await CopyThenRemoveTheOriginal(game, game.Alice);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
        Assert.Equal(17, game.Carol.LifeTotal);
    }

    // CR 607.2a, 707.7: the linked exile belongs to the copy effect that gave the enchantment both abilities.
    [Fact]
    public async Task ACopyOfALinkedTriggerFindsTheCardItsPairExiled()
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        var ring = (Permanent)game.Place(game.Bob, "Oblivion Ring");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(ring);
        game.Script(game.Alice).QueueTargets([bears]);
        var mirrormade = game.Place(game.Alice, "Mirrormade", ZoneType.Hand);
        game.AddMana(game.Alice, "1UU");
        Assert.True(await game.CastAsync(game.Alice, mirrormade));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, bears.Zone);
        game.Leave(mirrormade, ZoneType.Graveyard);

        await CopyThenRemoveTheOriginal(game, game.Carol);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Same(game.Bob, ((Permanent)bears).Controller);
    }

    // CR 707.10c, 800.4a: a player who leaves during the choice of new targets does not take the copy with them. The
    // choice is offered again among the seats that are left, also when it is the copied ability that left with them.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyIsMadeWhenAnotherPlayerConcedesDuringTheChoiceOfItsTargets(bool originalController)
    {
        using var game = Table(dave: true);
        var copier = game.Carol;
        var leaver = originalController ? game.Alice : game.Bob;
        game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Creature("Fixture Entry Shooter", "", 2, 2).WithAbility(
            new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature)),
                new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(2)),
                Seq.Of(TargetSpec.AnyTarget()))).Build(), game.Alice));
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        var stack = game.Services.Stack;
        var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());

        Task? concession = null;
        game.Script(copier).OtherTargets = request =>
        {
            if (concession is null)
            {
                Assert.Contains(leaver, request.LegalCandidates);
                concession = game.Game.ConcedeWhenNextChecked(leaver);
                return [];
            }
            Assert.DoesNotContain(leaver, request.LegalCandidates);
            return [game.Players[3]];
        };
        TriggeredAbility? made = null;
        var source = game.Place(copier, "Forest");
        game.Services.Triggers.EnqueuePending(new TriggeredAbility(source, copier, Triggers.Never(), effects:
        [
            new Effect("Copy target triggered ability. You may choose new targets for the copy.", async context =>
                made = await OntoTheStack.TryCopyTriggerAsync(stack, entry, copier, game.Services.EventBus,
                    context.Game!, context.Decisions, context.Ct)),
        ]));
        await game.ResolveAsync();

        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.NotNull(made);
        Assert.True(leaver.HasLost);
        Assert.Equal(18, game.Players[3].LifeTotal);
    }

    private static TestGame Table(bool dave = false)
    {
        TestSeat Seat() => new(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(Seat(), Seat(), Seat(), dave: dave ? Seat() : null);
    }

    private static async Task CopyThenRemoveTheOriginal(TestGame game, Player controller)
    {
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        var stack = game.Services.Stack;
        var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>(), candidate => candidate.Object is TriggeredAbility);
        using var scope = game.Game.EnterScope();
        Assert.True(OntoTheStack.CanCopyTrigger(stack, entry, controller));
        var copy = OntoTheStack.TryCopyTrigger(stack, entry, controller, game.Services.EventBus);
        Assert.NotNull(copy);
        Assert.Same(controller, copy.Controller);
        Assert.True(stack.Remove(entry));
    }
}
