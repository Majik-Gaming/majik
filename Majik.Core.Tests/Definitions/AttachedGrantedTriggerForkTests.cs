using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// A trigger an Aura gave its creature that waits or is on the stack is its own object (CR 113.7a, 603.3): a copy of the
/// game, and a copy of that copy, resolve it for the player it triggered for, whatever has happened to the Aura.
/// </summary>
public sealed class AttachedGrantedTriggerForkTests
{
    private static readonly TriggeredAbilityDef AttackCounter = new(new TriggerDef.AttacksSelf(),
        new EffectDef.PutCounters(new Affected.ThisObject("it"), CounterType.PlusOnePlusOne, 1));

    private static Permanent Aura(TestGame table, Player player) => (Permanent)table.Place(player,
        (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Charm", "{R}").WithSubtypes(CardSubtype.Aura)
            .WithAbility(new Majik.Core.CardText.Families.EnchantCreatureFamily.EnchantCreatureDef())
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,
                new LayerPart.Abilities(AbilityChange.Add(AttackCounter))))).Build(), player));

    private static SandboxGame Fork(IReadOnlyList<Player> seats, Majik.Core.Stack.Stack? stack) =>
        SandboxGame.From(seats, new GameRandom(1), _ => new DeterministicBotAgent(), liveStack: stack);

    private static async Task Settle(SandboxGame fork)
    {
        using (fork.Driver.Open())
            for (var round = 0; round < 8 && fork.Game.Services.Stack.Count + fork.Game.Services.Triggers.PendingCount > 0; round++)
                await fork.Driver.PriorityRoundAsync();
    }

    private static string Fingerprint(Majik.Core.Game.Game game) => StateFingerprint.Of(game.Players,
        game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    public static TheoryData<bool, bool, string> Positions()
    {
        var data = new TheoryData<bool, bool, string>();
        foreach (var stacked in new[] { false, true })
            foreach (var supplied in new[] { false, true })
                foreach (var before in new[] { "standing", "aura left", "bearer stolen" })
                    data.Add(stacked, supplied, before);
        return data;
    }

    [Theory]
    [MemberData(nameof(Positions))]
    public async Task AWaitingOrStackedTriggerSurvivesAForkAndAForkOfTheFork(bool stacked, bool supplied, string before)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(109));
        using var table = new TestGame();
        var (alice, bob) = (table.Alice, table.Bob);
        var aura = Aura(table, bob);
        var bear = (Permanent)table.Place(alice, "Grizzly Bears");
        using (table.Game.EnterScope()) aura.AttachTo(bear);
        table.CheckStateBasedActions();
        table.Game.BeginCombat(alice).DeclareAttackers([new((Creature)bear, bob)]);
        table.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bear, bob));
        if (stacked) table.Services.Triggers.PutPendingTriggersOnStack(alice);
        if (before == "aura left") table.Leave(aura, ZoneType.Graveyard);
        else if (before == "bearer stolen") table.Services.Effects.Register(ControlEffects.Gain(bear, bob));
        table.Services.Effects.SyncAbilityGrants();
        bear.Abilities.OfType<ITriggeredAbility>().Should().HaveCount(before == "aura left" ? 0 : 1);

        var taken = Fingerprint(table.Game);
        var fork = Fork(table.Players, supplied ? table.Services.Stack : null);
        var child = Fork(fork.Game.Players, supplied ? fork.State.Stack : null);
        foreach (var copy in new[] { fork, child })
        {
            Fingerprint(copy.Game).Should().Be(taken);
            var services = copy.Game.Services;
            var firing = (stacked ? services.Stack.GetAll().Cast<object>() : services.Triggers.WaitingOrDelayed)
                .OfType<TriggeredAbility>().Should().ContainSingle().Subject;
            firing.Source.Should().BeSameAs(copy.State.CardMap[bear.InstanceId]);
            firing.Controller.Name.Should().Be(alice.Name, "the player whose creature attacked controls it (CR 603.3a)");
        }
        foreach (var copy in new[] { child, fork })
        {
            await Settle(copy);
            ((Permanent)copy.State.CardMap[bear.InstanceId]).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        }
        Fingerprint(table.Game).Should().Be(taken);

        await table.ResolveAsync();

        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        Fingerprint(fork.Game).Should().Be(Fingerprint(table.Game));
        Fingerprint(child.Game).Should().Be(Fingerprint(table.Game));
    }
}
