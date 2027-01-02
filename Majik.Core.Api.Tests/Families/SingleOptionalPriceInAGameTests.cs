using Majik.Bot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class SingleOptionalPriceInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Undergrowth")]
    [InlineData("Voltage Surge")]
    [Validates("Undergrowth", 1), Validates("Undergrowth", 2)]
    [Validates("Voltage Surge", 1), Validates("Voltage Surge", 2)]
    public async Task OnlyTheOptionalPaymentChangesTheSpell(string name)
    {
        foreach (var seats in new[] { 2, 4 }) await Play(name, seats);
    }

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public async Task UsingThePlainDamageAfterPaymentFailsTheGame()
    {
        var face = NamedCardFactory.DeclaredDefinitionOf("Voltage Surge")!.Faces[0];
        var printed = face.Spell!;
        var wrong = new SpellDef(printed.Targets, printed.Effect,
            new SpellDef(printed.Targets, printed.Effect), printed.Wording, printed.PaidKind);
        var fixture = CardDefinition.Instant("Voltage Surge", "{R}").WithSpell(wrong)
            .WithAbility(OptionalCastPriceDef.Of(face)!).Build();

        await Assert.ThrowsAsync<EqualException>(() => Play("Voltage Surge", 2, fixture: fixture));
    }

    internal static async Task Play(string name, int seats, bool playersGame = false, Variant variant = Variant.Plain,
        bool countered = false, bool restInPeace = false, CardDefinition? fixture = null)
    {
        foreach (var paid in new[] { false, true })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = playersGame ? new TestGame(playersGame: true) : Table.New(variant, atLeast: seats);
            if (playersGame) Table.Count();
            var table = Table.Of(game);
            var you = variant == Variant.Copy ? table.Owner : table.You;
            var receiver = table.You;
            var foe = game.Players.First(seat => seat != you);
            game.SetTurn(you);
            var from = table.Owner == you ? ZoneType.Hand : ZoneType.Exile;
            var card = fixture is null ? game.Place(table.Owner, name, from)
                : (Card)game.Place(table.Owner, DefinitionBuild.Build(fixture, table.Owner), from);
            if (from == ZoneType.Exile) ExilePlayPermission.Grant(card, you, PermittedCastPrice.ItsManaCost);

            var fog = name == "Undergrowth";
            var target = (Permanent)game.Place(foe, "Rumbling Baloth");
            var red = game.Place(foe, "Hill Giant");
            if (!fog)
            {
                var walker = game.Place(foe, "Jace Beleren");
                game.Script(you).OtherTargets = request =>
                {
                    Assert.Contains(walker, request.LegalCandidates);
                    Assert.DoesNotContain(foe, request.LegalCandidates);
                    return [target];
                };
            }

            async Task<Card?> Cast(bool buy)
            {
                var plain = from == ZoneType.Hand ? CastOptions.NormalId : CastOptions.FromExileId;
                game.AddMana(you, fog ? "G" : "R");
                Assert.Equal(plain, Assert.Single(Offers(game, you, card)).Id);
                Card? payment = null;
                if (buy)
                {
                    if (fog) game.AddMana(you, "2R");
                    else
                    {
                        payment = game.Place(you, "Ornithopter");
                        game.Script(you).QueueChoice(choices => [Assert.Single(choices, choice => choice == payment)]);
                    }
                }
                var option = Assert.Single(Offers(game, you, card), way => way.Id == (buy ? plain + "-additional" : plain));
                Assert.True(await game.ActAsync(you, OptionalCastPriceInAGameTests.Action(option)));
                Assert.True(you.ManaPool.IsEmpty);
                Assert.False(card.WasBargained);
                return payment;
            }

            if (countered)
            {
                var spent = await Cast(true);
                using (game.Game.EnterScope())
                    Fx.Counter(game.Services.Stack, Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top));
                game.CheckStateBasedActions();
                if (spent is not null) Assert.Equal(ZoneType.Graveyard, spent.Zone);
                Assert.Equal(0, target.MarkedDamage);
                game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand, you);
            }

            var material = await Cast(paid);
            if (variant == Variant.Copy)
            {
                using var scope = game.Game.EnterScope();
                var cast = Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top);
                SpellCopier.PushCopyOfTopSpell(game.Services.Stack, cast, receiver);
                Fx.Counter(game.Services.Stack, cast);
            }
            if (restInPeace) game.Place(foe, ScenarioKit.GraveyardReplacement);
            await game.ResolveAsync();

            var destroyed = restInPeace ? ZoneType.Exile : ZoneType.Graveyard;
            if (material is not null) Assert.Equal(ZoneType.Graveyard, material.Zone);
            if (fog)
            {
                using var scope = game.Game.EnterScope();
                Assert.Equal(0, DamageFunnel.Deal(receiver, 1, target, combat: true));
                Assert.Equal(paid ? 1 : 0, DamageFunnel.Deal(receiver, 1, red, combat: true));
                Assert.Equal(1, DamageFunnel.Deal(receiver, 1, red));
            }
            else
            {
                Assert.Equal(paid ? destroyed : ZoneType.Battlefield, target.Zone);
                if (!paid) Assert.Equal(2, target.MarkedDamage);
                Assert.Equal(0, you.EnergyCounters);
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsSacrificeAnArtifactOnlyWhenSurgeNeedsIt(bool shipped, bool pay)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            var seat = new TestSeat(Deck: ["Mountain", "Mountain", "Mountain", "Mountain"]);
            var extra = seats == 4 ? seat : null;
            using var game = new TestGame(seat, seat, extra, 574, dave: extra, playersGame: true);
            var you = game.Alice;
            var card = game.Place(you, "Voltage Surge", ZoneType.Hand);
            var artifact = game.Place(you, "Ornithopter");
            var target = game.Place(game.Players[^1], pay ? "Rumbling Baloth" : "Grizzly Bears");
            IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 574, "heuristic") : new HeuristicBotAgent();
            game.SetAgent(you, bot);
            game.SetTurn(you);
            game.Place(you, "Mountain");

            var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            Assert.Same(card, cast.Card);
            Assert.True(await game.ActAsync(you, cast));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, target.Zone);
            Assert.Equal(pay ? ZoneType.Graveyard : ZoneType.Battlefield, artifact.Zone);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsPayForTheFogThatLetsTheirRedBlockerDealDamage(bool shipped, bool pay)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var (you, foe) = (game.Alice, game.Bob);
            you.LifeTotal = 4;
            var fog = game.Place(you, "Undergrowth", ZoneType.Hand);
            var blocker = (Permanent)game.Place(you, pay ? "Hill Giant" : "Centaur Courser");
            var blocked = (Permanent)game.Place(foe, "Centaur Courser");
            var open = (Permanent)game.Place(foe, "Rumbling Baloth");
            game.SetTurn(foe, StepStateType.DeclareBlockers);
            var combat = LiveAttack.Declare(foe, you, blocked, open);
            combat.DeclareBlockers([new BlockerDeclaration(blocker, blocked)]);
            game.AddMana(you, "2RG");
            IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 574, "heuristic") : new HeuristicBotAgent();
            game.SetAgent(you, bot);

            var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            Assert.Same(fog, cast.Card);
            Assert.Equal(pay, LinkedCastChoice.Has(cast.AdditionalCosts, OptionalPriceKind.Additional));
            Assert.True(await game.ActAsync(you, cast));
            await game.ResolveAsync();
            using var scope = game.Game.EnterScope();
            Assert.Equal(0, DamageFunnel.Deal(you, 4, open, combat: true));
            Assert.Equal(pay ? 3 : 0, DamageFunnel.Deal(blocked, 3, blocker, combat: true));
        }
    }

    private static IEnumerable<CastOption> Offers(TestGame game, Player you, Card card)
    {
        var context = game.Context(you);
        var offer = new OfferDryRun(context, game.Services.Effects);
        return CastOptions.Candidates(you, context, only: card).Select(offer.Offer).OfType<CastOption>();
    }
}
