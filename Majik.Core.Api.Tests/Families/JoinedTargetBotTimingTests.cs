using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>When each bot uses a spell or ability with several instructions, and how it chooses two targets together
/// (CR 514.2, 601.2c).</summary>
[OwnCardRows("when each bot uses the spell and which targets it names, which playing its lines does not show")]
public sealed class JoinedTargetBotTimingTests
{
    private static IPlayerAgent Bot(bool client, Player you) =>
        client ? BotSeat.Create(you, "Default", 448, "heuristic") : new HeuristicBotAgent();

    public static TheoryData<string, string, StepStateType, bool, bool> Moments()
    {
        var rows = new TheoryData<string, string, StepStateType, bool, bool>();
        foreach (var client in new[] { false, true })
        {
            foreach (var (name, mana) in new[] { ("Leeching Bite", "1G"), ("Schismotivate", "1UR"), ("Dinosaur Stampede", "2R") })
            {
                rows.Add(name, mana, StepStateType.PreCombatMain, client, false);
                rows.Add(name, mana, StepStateType.DeclareBlockers, client, true);
                rows.Add(name, mana, StepStateType.PostCombatMain, client, false);
            }
            // It untaps the creature that attacked, to block in the next turn.
            rows.Add("Call to Glory", "1W", StepStateType.PreCombatMain, client, false);
            rows.Add("Call to Glory", "1W", StepStateType.PostCombatMain, client, true);
        }
        return rows;
    }

    // An opponent's creature that lives through the change: it is worth the card only while the two fight.
    [Theory]
    [MemberData(nameof(Moments))]
    public async Task ABotWaitsForTheMomentOfAnInstantThatEndsAtCleanup(string name, string mana, StepStateType step, bool client,
        bool casts)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var (you, foe) = (game.Alice, game.Players[^1]);
        var own = (Creature)game.Place(you, "Hill Giant");
        var theirs = (Creature)game.Place(foe, "Hill Giant");
        own.ClearSummoningSickness();
        game.SetTurn(you, step, 5);
        if (step == StepStateType.DeclareBlockers)
        {
            var combat = game.Game.BeginCombat(you);
            combat.DeclareAttackers([new(own, foe)]);
            combat.DeclareBlockers([new(theirs, own)]);
        }
        if (step == StepStateType.PostCombatMain) own.Tap();
        game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, mana);
        var bot = Bot(client, you);
        game.SetAgent(you, bot);

        var action = await bot.ChoosePriorityActionAsync(game.Context(you));

        Assert.Equal(casts, action is PriorityAction.CastSpell);
        if (!casts) return;
        await game.ActAsync(you, action);
        await game.ResolveAsync();
        if (name == "Call to Glory") Assert.False(own.IsTapped);
        else Assert.True(own.GetEffectivePower() > 3);
        if (name is "Leeching Bite" or "Schismotivate") Assert.True(theirs.GetEffectivePower() < 3);
    }

    [Theory]
    [InlineData(StepStateType.PostCombatMain, false, false)]
    [InlineData(StepStateType.PostCombatMain, true, false)]
    [InlineData(StepStateType.PreCombatMain, false, true)]
    [InlineData(StepStateType.PreCombatMain, true, true)]
    public async Task ABotActivatesABonusForItsGroupsBeforeItsAttack(StepStateType step, bool client, bool activates)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        ((Permanent)game.Place(you, "The Howling Commandos")).ClearSummoningSickness();
        game.SetTurn(you, step, 5);
        game.AddMana(you, "5");
        var bot = Bot(client, you);
        game.SetAgent(you, bot);

        var action = await bot.ChoosePriorityActionAsync(game.Context(you));
        Assert.Equal(activates, action is PriorityAction.ActivateAbility);
        if (!activates) return;

        // Its vigilance is there now, so a second activation waits for blocks.
        await game.ActAsync(you, action);
        await game.ResolveAsync();
        game.AddMana(you, "5");
        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotNamesASecondCardWhenTheFirstInstructionMovesTheBestOne(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var creature = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var land = game.Place(you, "Forest", ZoneType.Graveyard);
        game.SetAgent(you, Bot(client, you));
        var spell = game.Place(you, "Badlands Revival", ZoneType.Hand);
        game.AddMana(you, "3BG");
        Assert.True(await game.CastAsync(you, spell));
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        Assert.Contains(moves, move => move.Card == creature && move.ToZone == ZoneType.Battlefield);
        Assert.Contains(moves, move => move.Card == land && move.FromZone == ZoneType.Graveyard && move.ToZone == ZoneType.Hand);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ABotHoldsAnOptionalReturnWithNothingToReturn(bool client, bool creatureThere)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        if (creatureThere) game.Place(you, "Hill Giant", ZoneType.Graveyard);
        game.SetTurn(you, StepStateType.PreCombatMain, 5);
        game.Place(you, "Macabre Waltz", ZoneType.Hand);
        game.AddMana(you, "1B");
        var bot = Bot(client, you);
        game.SetAgent(you, bot);
        Assert.Equal(creatureThere, await bot.ChoosePriorityActionAsync(game.Context(you)) is PriorityAction.CastSpell);
    }

    // Both must be the bot's own: the small one takes the bonus, so that the other instruction kills nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotChoosesTwoDifferentTargetsAsAPair(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var large = (Permanent)game.Place(you, "Craw Wurm");
        var small = (Permanent)game.Place(you, "Memnite");
        foreach (var creature in new[] { large, small }) creature.ClearSummoningSickness();
        game.SetTurn(you, StepStateType.PreCombatMain, 5);
        game.SetAgent(you, Bot(client, you));
        var spell = game.Place(you, "Steal Strength", ZoneType.Hand);
        game.AddMana(you, "1B");
        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();
        Assert.Equal((2, 5), (small.GetEffectivePower(), large.GetEffectivePower()));
    }

    [Fact]
    public void ASpellIsNotOfferedWithoutItsNarrowerSecondTarget()
    {
        using var game = Table.New();
        var first = TargetSpec.CreaturePermanent;
        var second = first with
        {
            Filter = Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl),
            Rules = first.Rules with { DistinctFromRequest = 0 },
        };
        TargetRequest[] requests = [TargetRequest.For(first), TargetRequest.For(second)];
        game.Place(game.Bob, "Hill Giant");
        game.Place(game.Bob, "Grizzly Bears");
        Assert.False(TargetFeasibility.HasLegalTargets(requests, game.Context(), sourceIsSpell: true));
        game.Place(game.Alice, "Memnite");
        Assert.True(TargetFeasibility.HasLegalTargets(requests, game.Context(), sourceIsSpell: true));
    }
}
