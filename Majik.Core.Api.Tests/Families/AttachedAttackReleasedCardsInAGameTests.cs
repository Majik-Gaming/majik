using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "The release list supplies fixtures for whole-card and bot games in api-tests.")]
[OwnCardRows("Bot-controlled attachment triggers, including choice prompts, at two and four seats.")]
public sealed class AttachedAttackReleasedCardsInAGameTests
{
    public static TheoryData<string> Cards() => [.. Ratchet.Rows(Ratchet.Working.Read(
        "Majik.Core.Api.Tests/Definitions/released-cards/attached-attacks.txt")).Select(row => row[0])];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [ExpectsContainedFault]
    public async Task EveryPrintedLinePlaysAtTwoAndFourSeats(string card)
    {
        await WholeCards.WholeCards.Play(card);
        await WholeCards.WholeCards.PlayAtFourSeats(card);
    }

    // The human seat controls and declares the attacker. The bot seat controls the attachment,
    // answers any choices on its trigger and passes priority so the turn can finish.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ARealBotResolvesTheAttachmentTriggerAtTwoAndFourSeats(string card)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Island", "Swamp"]),
                carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);
            using var faults = EngineDiagnostics.Collect();
            var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            host.ClearSummoningSickness();
            var source = (Permanent)game.Place(game.Bob, card);
            Assert.True(CardImplementation.IsPlayable(source, out var refusal), refusal);
            source.AttachTo(host);
            var effects = game.Record<StackObjectResolvedEvent>();
            game.SetAgent(game.Bob, BotSeat.Create(game.Bob, "Attachment trigger fixture", seed: 62));
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Bob)]));

            await game.RunTurnAsync(game.Alice);

            var trigger = Assert.Single(effects.Select(effect => effect.StackObject)
                .OfType<TriggeredAbility>(), ability => ReferenceEquals(ability.Source, source));
            Assert.Same(game.Bob, trigger.Controller);
            Assert.Same(game.Bob, trigger.TriggeringAttack?.DefendingPlayer);
            Assert.Empty(faults.Faults);
        }
    }
}
