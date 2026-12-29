using FluentAssertions;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.NodePilot;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays flanking in real combat.")]
public sealed class FlankingInAGameTests
{
    private static void Grant(Permanent creature, string keyword)
    {
        using var scope = creature.Controller!.Game!.EnterScope();
        EffectDef.GrantKeywords.GrantTo(creature, keyword);
    }

    [Fact]
    public async Task Flanking_TriggersForEachInstanceAndEachBlockerWithoutFlanking_CR702_25()
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var attacker = CombatKeywordLinesInAGameTests.Other(game, game.Alice, "Craw Wurm");
        var first = CombatKeywordLinesInAGameTests.Other(game, game.Bob, "Hill Giant");
        var second = CombatKeywordLinesInAGameTests.Other(game, game.Bob, "Grizzly Bears");
        var immune = CombatKeywordLinesInAGameTests.Other(game, game.Bob, "Gray Ogre");
        Grant(attacker, "flanking");
        Grant(attacker, "flanking");
        Grant(immune, "flanking");

        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker],
            (first, attacker), (second, attacker), (immune, attacker));

        fought.DealtBy(first, attacker).Should().Be(1);
        fought.DealtBy(second, attacker).Should().Be(0);
        fought.DealtBy(immune, attacker).Should().Be(2);
    }

    [Fact]
    public void Flanking_FromAnAttachedGrantIsOneInstance_CR702_25b()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Lure");
        aura.AttachTo(bears);
        var effects = game.Services.Effects;

        effects.Register(AbilityEffects.AttachedHas(aura, GrantedAbility.Keyword(Flanking.Keyword)));

        effects.CountKeywordInstances(bears, Flanking.Keyword).Should().Be(1);
    }

    [Fact]
    public async Task Flanking_AlsoTriggersOnABlockerPutOntoTheBattlefield_CR509_3d()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Craw Wurm"]),
            new Seat(Battlefield: ["Brimaz, King of Oreskos"]));
        var wurm = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Craw Wurm");
        var brimaz = table.In(table.Bob, ZoneType.Battlefield, "Brimaz, King of Oreskos");
        Grant(wurm, "flanking");
        table.Attack.Add(wurm.InstanceId);
        table.Blocks.Add((brimaz.InstanceId, wurm.InstanceId));

        await table.RunAsync(_ => null, maxTurns: 1);

        table.Problems.Should().BeEmpty();
        wurm.Zone.Should().Be(ZoneType.Battlefield);
        table.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Should().NotContain(c => c.IsToken);
    }

    // CR 509.3d, 603.2: whether it triggers is settled as the block is made; what either creature gains or loses after that is not asked.
    [Theory]
    [InlineData("Benalish Cavalry", "the attacker loses it", 1)]
    [InlineData("Benalish Cavalry", "the blocker gains it", 1)]
    [InlineData("Grizzly Bears", "the attacker gains it", 0)]
    public async Task Flanking_IsAskedAsTheBlockIsMade_CR509_3d(string card, string response, int firings)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var attacker = CombatKeywordLinesInAGameTests.Other(game, game.Alice, card);
        var blocker = CombatKeywordLinesInAGameTests.Other(game, game.Bob, "Hill Giant");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            if (response == "the attacker loses it") game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(attacker));
            else Grant(response == "the blocker gains it" ? blocker : attacker, "flanking");
            return PriorityAction.Pass;
        });

        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker], (blocker, attacker));

        fought.DealtBy(blocker, attacker).Should().Be(3 - firings);
    }
}
