using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackedPlayerRewardsInAGameTests
{
    internal const string Opulence = "Curse of Opulence";
    internal const string Disturbance = "Curse of Disturbance";

    [InlineData(Opulence, 2, true, false)]
    [InlineData(Disturbance, 2, true, true)]
    [InlineData(Opulence, 4, false, true)]
    [InlineData(Disturbance, 4, false, false)]
    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory, SecondEffectCase]
    public async Task EachCreatorGetsItsOwnBatchInPrintedOrder(string name, int seats, bool youAttack, bool doubleAttacker)
    {
        var entity = EmbeddedCardRepository.Shared.GetByName(name)!;
        Assert.NotNull(DefinitionGenerator.Generate(entity).Card);
        using var game = OpponentAttackThresholdInAGameTests.Table(seats);
        var you = game.Alice;
        var attacker = youAttack ? you : game.Bob;
        var defender = game.Players[^1];
        var aura = await Enchant(game, name, you, defender);
        Assert.Same(defender, aura.Enchanted);
        var doubler = doubleAttacker ? attacker : defender;
        game.Services.Replacements.Register(TokenDoublerReplacement.ForController(doubler));
        var order = new List<Player>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true, Controller: { } creator })
                order.Add(creator);
        });

        await Attack(game, attacker, defender, 3);
        await game.ResolveAsync();

        var youCount = ReferenceEquals(you, doubler) ? 2 : 1;
        var attackerCount = youAttack ? 0 : doubleAttacker ? 2 : 1;
        Assert.Equal(Enumerable.Repeat(you, youCount).Concat(Enumerable.Repeat(attacker, attackerCount)), order);
        foreach (var seat in game.Players)
        {
            var tokens = Tokens(seat).ToArray();
            Assert.Equal(seat == you ? youCount : seat == attacker ? attackerCount : 0, tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.Same(seat, token.Owner);
                Assert.Same(seat, token.Controller);
                Assert.Contains(name == Opulence ? CardSubtype.Gold : CardSubtype.Zombie, token.Subtypes);
            });
        }
    }

    internal static bool Selects(CardEntity card) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces is [var face]
        && face.Abilities.OfType<EnchantCreatureFamily.EnchantCreatureDef>()
            .Any(enchant => enchant.Allowed is EnchantCreatureFamily.Host.Player or EnchantCreatureFamily.Host.Opponent)
        && face.Abilities.OfType<TriggeredAbilityDef>().Any(trigger => trigger.Effect is EffectDef.AttackedPlayerRewards
            || trigger.When is TriggerDef.ObjectAttacks { Against: TriggerDef.AttackedSide.EnchantedPlayer }
                or TriggerDef.ObjectHitsAPlayer { Recipient: CombatHitRecipient.EnchantedPlayer });

    internal static async Task PlayEnchantLine(string card)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var aura = await Enchant(game, card, game.Alice, game.Bob);
        Assert.Equal(ZoneType.Battlefield, aura.Zone);
    }

    private static async Task<Permanent> Enchant(TestGame game, string name, Player owner, Player defender)
    {
        game.SetTurn(owner);
        var aura = Assert.IsAssignableFrom<Permanent>(await MangaraInAGameTests.Cast(game, owner, name, defender));
        await game.ResolveAsync();
        Assert.Same(defender, aura.Enchanted);
        return aura;
    }

    private static async Task<Permanent[]> Attack(TestGame game, Player attacker, object defender, int count)
    {
        game.SetTurn(attacker, StepStateType.DeclareAttackers);
        var creatures = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(attacker, "Grizzly Bears")).ToArray();
        foreach (var creature in creatures) creature.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, attacker, creatures.Select(card => (card, defender)).ToArray());
        await DefendingPlayerDamageInAGameTests.Announce(game, attacker);
        return creatures;
    }

    private static IEnumerable<Permanent> Tokens(Player seat) =>
        seat.Zones.Battlefield.CardsView.OfType<Permanent>().Where(token => token.IsToken);
}
