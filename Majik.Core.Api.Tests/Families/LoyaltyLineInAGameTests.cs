using System.Text.Json;
using Majik.Core.Api.Tests.WholeCards;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The family of a loyalty line: a creature token, a fight, or chosen-color mana with uncounterable creature spells.
/// Every claimed card activates each such line in a real game.
/// Arlinn, Voice of the Pack's other line is played with it: a Wolf she makes enters with a +1/+1 counter.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(LoyaltyLineFamily.FamilyName)]
public sealed class LoyaltyLineInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        await PlayCard(name, Table.MinimumSeats);
        if (name != "Domri, Anarch of Bolas") return;
        // Which colors, which spells and whose creatures.
        var games = new DomriAnarchInAGameTests();
        await games.PlusOne_AsksForRedOrGreenAsItResolves_AndTheManaEmptiesWithTheStep(ManaColor.Red);
        await games.PlusOne_AsksForRedOrGreenAsItResolves_AndTheManaEmptiesWithTheStep(ManaColor.Green);
        await games.ACreatureSpellPaidWithOtherMana_IsTargetedByACounterspell_AndResolves();
        await games.ANoncreatureSpellAndAnOpponentsCreatureSpell_AreStillCountered();
    });

    private const string Arlinn = "Arlinn, Voice of the Pack";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(LoyaltyLineFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_PaysItsLoyaltyAndDoesWhatItsLineSays(string name)
    {
        await PlayCard(name, 2);
        if (name is GristLoyaltyInAGameTests.Grist or KarnLoyaltyInAGameTests.Karn) await PlayCard(name, 4);
    }

    private static async Task PlayCard(string name, int seats)
    {
        if (name == GristLoyaltyInAGameTests.Grist)
        {
            var grist = new GristLoyaltyInAGameTests();
            await grist.MillRepeatsForEachInsectIncludingAChangelingAndAnotherGrist(seats, leaves: false);
            await grist.SacrificeIsOptionalAndTheReflexiveTargetIsChosenOnlyAfterPayment(seats, sacrifice: true);
            await grist.CountedLifeLossSparesTeammate(seats);
        }
        else if (name == KarnLoyaltyInAGameTests.Karn)
        {
            var karn = new KarnLoyaltyInAGameTests();
            await karn.AnOpponentsEquipmentAnimatesAndDetaches_AndTheManaLockFollowsKarn(seats);
            await karn.WishChoosesOnlyAnOwnedArtifactAndRevealsTheOutsideCard(seats, ZoneType.Sideboard);
        }
        else await LoyaltyLineGame.Plays(name, Variant.Plain);
    }

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame() => Family.PlayedCards().Should().BeEquivalentTo([Arlinn, "Domri, Anarch of Bolas", GristLoyaltyInAGameTests.Grist, KarnLoyaltyInAGameTests.Karn]);

    [Fact]
    public void Arlinn_IsGenerated_FromItsPrintedLines() =>
        DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(Arlinn)!).Refusals.Should().BeEmpty();

    // CR 614.12: the Wolf enters with its counter while Arlinn is there, and without it once she has left.
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 2)]
    public async Task HerWolfEntersWithACounterOnlyWhileSheIsThere(bool leaves, int power)
    {
        var node = LoyaltyLineGame.Read(Arlinn);
        using var game = new TestGame();
        var walker = (Permanent)await game.EnterAsync(game.Alice, Arlinn);
        game.SetTurn(game.Alice);
        walker.GetEffectiveLoyalty().Should().Be(7);

        (await LoyaltyLineGame.Activate(game, game.Alice, walker, node)).Should().BeTrue();
        if (leaves) ScenarioKit.Leave(game, walker);
        await game.ResolveAsync();

        var wolf = LoyaltyLineGame.Tokens(game.Alice, node).Should().ContainSingle().Which;
        wolf.GetEffectivePower().Should().Be(power);
        wolf.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(power - 2);
    }

    /// <summary>The game is saved with the ability on the stack; the replay has it there too, and ends the same.</summary>
    [Theory]
    [InlineData(Arlinn, 2)]
    [InlineData(GristLoyaltyInAGameTests.Grist, 2)]
    [InlineData(GristLoyaltyInAGameTests.Grist, 4)]
    [InlineData(KarnLoyaltyInAGameTests.Karn, 2)]
    [InlineData(KarnLoyaltyInAGameTests.Karn, 4)]
    public async Task TheAbilityOnTheStack_SurvivesSaveAndReplay(string name, int seats)
    {
        const int seed = 6064;
        GameFacade Position()
        {
            var seat = new Seat(Battlefield: [name]);
            return (seats == 4 ? LiveTable.Create(seat, new(), new(), new()) : LiveTable.Create(seat, new())).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var walker = live.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == name);
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var activated = false;
            var prompt = await Read(prompts.Reader);
            while (!activated || live.LiveStack.Count == 0)
            {
                GameCommand command;
                if (!activated && prompt.PlayerId == live.Alice.Id
                    && prompt.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == walker.InstanceId) == true)
                {
                    command = new ActivateLoyaltyAbilityCommand(walker.InstanceId,
                        walker.EffectiveAbilities.OfType<Majik.Core.Abilities.LoyaltyAbility>()
                            .Single(ability => ability.LoyaltyChange == -2).Id);
                    activated = true;
                }
                else command = SnapshotReplayTests.NextCommand(live, prompt);
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }

            live.LiveStack.Count.Should().Be(1);
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position, _ => { }, stop.Token).WaitAsync(HangGuard.Bound);

            replay.LiveStack.Count.Should().Be(1);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
                .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }
}
