using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #4781 — the attack prompt and the wire commands of a game of four (CR 802):
/// each attacker is offered its own defenders and is declared against one of
/// them, and each attacked player is asked for blocks in turn order.
/// </summary>
public class MultiDefenderCombatPromptTests
{
    private static readonly ICardRepository Repo = new EmbeddedCardRepository();

    private static ICard Shell(string name) => DeckCardShellBuilder.Build(Repo.GetByName(name)!);

    [Fact]
    public async Task EachAttackerIsOfferedItsOwnDefenders_AndAttacksOneOfThem()
    {
        // Each seat's deck holds the permanents it starts with, so that the
        // game builds them; the rest is Wastes.
        SeatSetup Seat(string name, params string[] permanents) => new(name,
            permanents.Concat(Enumerable.Repeat("Wastes", 20)).Select(Shell).ToList());
        var facade = GameFacade.Create(new GameSetup(
            [
                Seat("Alice", "Juggernaut", "Grizzly Bears", "Savannah Lions", "Gladecover Scout"),
                Seat("Bob", "Hill Giant"),
                Seat("Carol", "Jace Beleren", "Hill Giant", "Island"),
                Seat("Dave"),
            ],
            Repo,
            new GameOptions()));
        var alice = facade.Seats[0];
        var bob = facade.Seats[1];
        var carol = facade.Seats[2];
        var dave = facade.Seats[3];

        ICard Put(Majik.Core.Players.Player player, string name)
        {
            var card = player.Zones.Library.GetCards().First(c => c.Name == name);
            player.Zones.Library.RemoveCard(card);
            StartingPosition.Put(facade, player, card, ZoneType.Battlefield);
            return card;
        }

        var juggernaut = Put(alice, "Juggernaut");
        var bears = Put(alice, "Grizzly Bears");
        var lions = Put(alice, "Savannah Lions");
        var walker = Put(carol, "Jace Beleren");
        var bobsBlocker = Put(bob, "Hill Giant");
        var carolsBlocker = Put(carol, "Hill Giant");
        Put(carol, "Island");
        RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any,
                !ObjectFilter.For(PlayerRef.DefendingPlayer, ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island))))
            .Materialize(new FrameBuildContext((Permanent)juggernaut, 0, facade.Game.Services.Effects));
        RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, ObjectFilter.Any)
            .Materialize(new FrameBuildContext((Permanent)Put(alice, "Gladecover Scout"), 0, facade.Game.Services.Effects));

        PromptDto? attackPrompt = null;
        var blockers = new List<Guid>();
        var refusals = new List<string>();
        var problems = new List<string>();

        void Submit(GameCommand command, Guid player, List<string> failures, Action? then = null) =>
            _ = facade.SubmitAsync(command with { PlayerId = player }).ContinueWith(r =>
            {
                lock (failures) failures.Add(r.Exception!.GetBaseException().Message);
                then?.Invoke();
            }, TaskContinuationOptions.OnlyOnFaulted);

        var legal = new DeclareAttackersCommand(
        [
            new(juggernaut.InstanceId, walker.InstanceId),
            new(bears.InstanceId, bob.Id),
            new(lions.InstanceId, dave.Id),
        ]);

        using var sub = facade.SubscribePrompts(p =>
        {
            if (p.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)) && p.PlayerId == alice.Id && attackPrompt is null)
            {
                attackPrompt = p;
                // Juggernaut at the player it can't attack: refused (CR 802.3a),
                // and the prompt stays open for the legal declaration.
                Submit(new DeclareAttackersCommand([new(juggernaut.InstanceId, bob.Id)]), p.PlayerId, refusals,
                    () => Submit(legal, p.PlayerId, problems));
                return;
            }

            if (p.ExpectedKinds.Contains(nameof(DeclareBlockersCommand))) blockers.Add(p.PlayerId);

            var answer = p.ExpectedKinds.Contains(nameof(MulliganCommand)) ? new MulliganCommand(Keep: true)
                : p.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)) ? new DeclareAttackersCommand([])
                : p.ExpectedKinds.Contains(nameof(DeclareBlockersCommand)) ? new DeclareBlockersCommand([])
                : p.DamageDivisionView is { } division ? new ChooseDamageDivisionCommand(division.Targets
                    .Select(r => new DamageDivisionAllocationDto(r.TargetId, r.SuggestedAmount ?? 0)).ToList())
                // CR 514.1 — the cleanup discard.
                : p.ChoiceView is { } view && p.ChoiceOptions is { } cards ? new ChoiceCommand(
                    view.Kind, cards.Take(Math.Max(view.Min, 1)).Select(o => o.Id).ToList())
                : (GameCommand)new PassPriorityCommand();
            Submit(answer, p.PlayerId, problems);
        });

        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(1));
        var game = facade.FullGameTask!;
        (await Task.WhenAny(game, Task.Delay(HangGuard.Bound))).Should().BeSameAs(game, "the game finishes");
        await game;

        problems.Should().BeEmpty();
        refusals.Should().ContainSingle().Which.Should().Contain("508.1c").And.Contain("Juggernaut")
            .And.Contain("Bob").And.Contain("Island");

        var options = attackPrompt!.AttackOptions!.ToDictionary(o => o.AttackerId);
        options[bears.InstanceId].DefenderIds.Should().Equal(bob.Id, carol.Id, walker.InstanceId, dave.Id);
        options.Should().HaveCount(3);
        options[juggernaut.InstanceId].DefenderIds.Should().Equal(carol.Id, walker.InstanceId);
        options[juggernaut.InstanceId].RequirementsByDefender.Should().Equal(1, 1);
        options[bears.InstanceId].RequirementsByDefender.Should().Equal(0, 0, 0, 0);
        attackPrompt.RequirementsToObey.Should().Be(1);

        // CR 802.4 — the attacked players declare blocks in turn order.
        blockers.Should().Equal(bob.Id, carol.Id, dave.Id);
        bob.LifeTotal.Should().Be(18);
        dave.LifeTotal.Should().Be(18);
        carol.LifeTotal.Should().Be(20, "Juggernaut attacked the planeswalker");
        walker.Zone.Should().Be(ZoneType.Graveyard, "5 damage to Jace Beleren");
    }
}
