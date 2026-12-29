using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(RiotFamily.FamilyName)]
public sealed class RiotLinesInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(RiotFamily.FamilyName);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task BothRiotChoicesApplyWithAndWithoutCasting(string name) => Play(name);

    private static async Task Play(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        foreach (var cast in new[] { true, false })
        foreach (var counter in new[] { true, false })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var controller = game.Players[^1];
            game.SetTurn(controller);
            game.Script(controller).QueueYesNo(counter);
            var entrant = (Permanent)game.Place(controller, name, ZoneType.Hand);
            var (power, toughness) = entrant.PrintedPowerToughness!.Value;
            if (cast)
            {
                game.AddMana(controller, row.ManaCost!);
                Assert.True(await game.CastAsync(controller, entrant));
            }
            else await game.EnterAsync(controller, entrant);
            await game.ResolveAsync();

            // CR 702.136a: the counter is already on the entrant, or haste applies right away
            // and persists through cleanup. The other seats do not receive the choice or its result.
            Assert.True(entrant.IsPresentOnBattlefield);
            Assert.Equal(counter ? 1 : 0, entrant.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(!counter, CombatAbilities.HasHaste(entrant));
            Assert.Equal((power + (counter ? 1 : 0), toughness + (counter ? 1 : 0)),
                (entrant.GetEffectivePower(), entrant.GetEffectiveToughness()));
            Assert.Equal(!counter, BlockLegality.CanAttack(entrant, out _));
            game.Services.Effects.ExpireEndOfTurn();
            Assert.Equal(!counter, CombatAbilities.HasHaste(entrant));
            Assert.Equal(counter ? 1 : 0, entrant.Counters.Count(CounterType.PlusOnePlusOne));

            if (cast && !counter && PrintedLines.Of(row).Any(line => line.Text is
                "Whenever this creature attacks, target creature an opponent controls can't block this turn."))
            {
                // CR 702.136a, 508.1: haste lets the creature attack and fire its own attack ability that turn.
                var defender = game.Alice;
                var blocker = (Permanent)game.Place(defender, "Hill Giant");
                var attacks = game.Record<CreatureAttacksEvent>();
                var allowed = new List<bool>();
                game.Services.EventBus.Subscribe<BlockersDeclaredEvent>(_ =>
                    allowed.Add(BlockLegality.CanBlock(blocker, entrant, game.Services.Effects)));
                game.Script(controller).QueueAttackers(new CombatPlan([new(entrant, defender)]));
                game.Script(controller).QueueTargets([blocker]);

                await game.RunTurnAsync(controller);

                Assert.Same(entrant, Assert.Single(attacks).Attacker);
                Assert.False(Assert.Single(allowed));
                Assert.Equal(20 - power, defender.LifeTotal);
            }
        }
    }
}
