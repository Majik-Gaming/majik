using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedTargetCapInAGameTests
{
    private static readonly EffectDef HelpThenDestroy = new EffectDef.Sequence(Seq.Of<EffectDef>(
        new EffectDef.PutCounters(new Affected.Target(0, Distributive: true), CounterType.PlusOnePlusOne, 1),
        new EffectDef.Destroy(new Affected.Target(1, Distributive: true))));

    /// <summary>CR 601.2c, 603.3d: a ceiling of zero asks nothing, and the next requirement keeps its own position. The bot
    /// reads the instruction of that position, so it destroys the opponent's creature and not its own.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARequirementAfterACeilingOfZeroKeepsItsPosition(bool clientBot)
    {
        using var table = Table(4);
        var own = Attacker(table);
        var foe = (Permanent)table.Place(table.Bob, "Grizzly Bears");
        var definition = CardDefinition.Instant("Fixture Help and Harm", "{W}").Spell(slots =>
            slots.Target(TargetSpec.CreaturePermanent.UpTo(new QuantityDef.OpponentsAttackedThisTurn()))
                .Target(TargetSpec.CreaturePermanent.UpTo(2)), HelpThenDestroy);
        var card = (Card)table.Place(table.Alice, (Card)DefinitionBuild.Build(definition, table.Alice), ZoneType.Hand);
        table.SetTurn(table.Alice);
        table.AddMana(table.Alice, "W");
        IPlayerAgent bot = clientBot ? Majik.Bot.BotSeat.Create(table.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        var agent = table.Script(table.Alice);
        agent.OtherTargets = request => bot.ChooseTargetsAsync(table.Context(table.Alice), request).GetAwaiter().GetResult();

        Assert.True(await table.ActAsync(table.Alice, new PriorityAction.CastSpell(card, [])));
        await table.ResolveAsync();

        var asked = Assert.Single(agent.TargetRequestsSeen);
        Assert.Equal((1, 2), (asked.RequirementIndex, asked.RequirementCount));
        Assert.Equal((ZoneType.Battlefield, ZoneType.Graveyard), (own.Zone, foe.Zone));
        Assert.Equal(0, Counters(own));
    }

    /// <summary>CR 602.2b: an activation binds the same ceiling as it is announced, and asks nothing when it is zero.</summary>
    [Theory]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    [InlineData(4, 0)]
    public async Task AnActivationUsesTheSameCeiling(int seats, int maximum)
    {
        using var table = Table(seats);
        QuantityDef cap = maximum == 0 ? new QuantityDef.OpponentsAttackedThisTurn()
            : new QuantityDef.InView(CountNoun.Read("creatures you control", plural: true, asItResolves: true)!);
        var source = (Creature)DefinitionBuild.Build(CardDefinition.Creature("Fixture Drill Sergeant", "", 2, 2)
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), Seq.Of(TargetSpec.CreaturePermanent.UpTo(cap)),
                new EffectDef.PutCounters(new Affected.Target(0, Distributive: true), CounterType.PlusOnePlusOne, 1),
                TimingDef.AnyTime)).Build(), table.Alice);
        table.Place(table.Alice, source, ZoneType.Battlefield);
        source.ClearSummoningSickness();
        var creature = Attacker(table);
        table.SetTurn(table.Alice);
        var agent = table.Script(table.Alice);
        if (maximum > 0) agent.QueueTargets([creature]);

        Assert.True(await table.ActAsync(table.Alice,
            new PriorityAction.ActivateAbility(source.Abilities.OfType<IActivatedAbility>().Single(), [])));
        Assert.Equal(1, table.Services.Stack.Count);
        await table.ResolveAsync();

        Assert.Equal(maximum == 0 ? [] : new[] { maximum }, agent.TargetRequestsSeen.Select(request => request.MaxTargets));
        Assert.Equal(maximum == 0 ? 0 : 1, Counters(creature));
    }

    /// <summary>CR 603.3a, 603.3d, 113.7a: the count is that of the player who controlled Martok as it triggered, when an
    /// opponent takes it or it leaves before the ability is put on the stack.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ASourceGoneBeforeTheTriggerIsStackedLeavesTheCountAlone(int seats, bool stolen)
    {
        using var table = Table(seats);
        var martok = (Permanent)table.Place(table.Alice, Martok);
        var kurn = (Creature)table.Place(table.Alice, "Kurn, Son of Mogh");
        kurn.ClearSummoningSickness();
        var first = Attacker(table);
        var second = Attacker(table);
        var opponents = seats == 2 ? 1 : 2;
        Declare(table, (kurn, table.Bob), (first, table.Bob), (second, table.Players[opponents]));
        var agent = table.Script(table.Alice);
        var ordered = 0;
        agent.QueueTriggerOrder(waiting =>
        {
            ordered = waiting.Count;
            if (stolen) table.Services.Effects.Register(ControlEffects.Gain(martok, table.Bob));
            else table.Services.Zones.MoveCard(martok, ZoneType.Battlefield, ZoneType.Graveyard);
            return waiting;
        });
        agent.OtherTargets = request => request.LegalCandidates.Where(card => card is Permanent { Name: "Grizzly Bears" })
            .Take(request.MaxTargets).ToArray();

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(2, ordered);
        var request = Assert.Single(agent.TargetRequestsSeen);
        Assert.Equal(opponents, request.MaxTargets);
        Assert.DoesNotContain(martok, request.LegalCandidates);
        Assert.Equal(opponents, Counters(first) + Counters(second));
    }

    /// <summary>CR 102.2-3, 508.6: an attacked player on Martok's controller's own team is no opponent.</summary>
    [Fact]
    public async Task ATeammateNeverCounts()
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var table = new TestGame(deck, deck, deck, dave: deck,
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1));
        table.Place(table.Alice, Martok);
        var first = Attacker(table);
        var second = Attacker(table);
        Declare(table, (first, table.Bob), (second, table.Players[2]));
        var agent = table.Script(table.Alice);
        agent.QueueTargets([second]);

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(1, Assert.Single(agent.TargetRequestsSeen).MaxTargets);
        Assert.Equal((0, 1), (Counters(first), Counters(second)));
    }
}
