using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("Moves and blinks the declared attacker, changes its controller, and checks the original defender across seats.")]
public sealed class WatchedAttachmentAttackInAGameTests
{
    [Theory]
    [Validates("Armory of Iroas", 1)]
    [Validates("Bone Sabres", 1)]
    [InlineData("Armory of Iroas", 1)]
    [InlineData("Bone Sabres", 4)]
    public async Task CountersFollowTheDeclaredObjectAfterTheEquipmentMoves(string card, int count)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var blink in new[] { false, true })
        {
            using var game = Seats(seats);
            var host = Bear(game, game.Alice);
            var other = Bear(game, game.Alice);
            var equipment = (Permanent)game.Place(game.Alice, card);
            equipment.AttachTo(host);

            await Declare(game, game.Alice, (host, game.Bob), (other, game.Players[^1]));
            var trigger = Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
            Assert.Same(host, trigger.TriggeringObject?.Card);
            equipment.AttachTo(other);
            if (blink)
            {
                game.Leave(host, ZoneType.Exile);
                game.Place(game.Alice, host);
            }
            await game.ResolveAsync();

            Assert.Equal(blink ? 0 : count, host.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(0, other.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    [Theory]
    [Validates("Captain America's Shield", 3)]
    [Validates("Heart-Piercer Bow", 1)]
    [Validates("Thunder Lasso", 3)]
    [InlineData("Captain America's Shield", false)]
    [InlineData("Heart-Piercer Bow", true)]
    [InlineData("Thunder Lasso", false)]
    public async Task OnlyCreaturesOfTheHostDefenderAreLegalTargets(string card, bool dealsDamage)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var noTarget in new[] { false, true })
        {
            using var game = Seats(seats);
            var defender = game.Players[^1];
            var host = Bear(game, game.Alice);
            var other = Bear(game, game.Alice);
            var source = (Permanent)game.Place(game.Alice, card);
            source.AttachTo(host);
            var candidates = game.Players.Where(seat => seat != defender).Select(seat => Bear(game, seat)).ToArray();
            var target = noTarget ? null : Bear(game, defender);
            var damage = game.Record<DamageDealtEvent>();
            var asked = false;
            game.Script(game.Alice).QueueTargetChoice(request =>
            {
                asked = true;
                Assert.Same(target, Assert.Single(request.LegalCandidates));
                return [target!];
            });

            await Declare(game, game.Alice, (host, defender), (other, game.Bob));
            Assert.Equal(noTarget ? 0 : 1, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
            await game.ResolveAsync();

            Assert.Equal(!noTarget, asked);
            Assert.All(candidates, candidate => Assert.False(candidate.IsTapped));
            if (target is null) Assert.Empty(damage);
            else if (dealsDamage)
            {
                var hit = Assert.Single(damage);
                Assert.Same(target, hit.TargetCard);
                Assert.Same(source, hit.SourceCard);
                Assert.Equal(1, hit.Amount);
            }
            else Assert.True(target.IsTapped);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Extra Arms", 1)]
    [Validates("Extra Arms", 2)]
    public async Task ExtraArmsEnchantsACreatureAndUsesItsLifelinkAndDeathtouch(int seats)
    {
        using var game = Seats(seats);
        var wearer = game.Bob;
        var victim = new WatchedCreatureFixtures.Creature(Power: 2, Toughness: 5).Place(game, game.Alice);
        var host = (Permanent)game.Place(wearer, (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture Hunter", "", 2, 2)
            .WithKeyword("Deathtouch").WithKeyword("Lifelink").Build(), wearer));
        var other = Bear(game, wearer);
        var source = (Permanent)game.Place(game.Alice, "Extra Arms", ZoneType.Hand);
        await CastAura(game, source, host, "4R");
        var life = wearer.LifeTotal;
        var damage = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([victim]);

        await Declare(game, wearer, (host, game.Alice), (other, game.Players.First(seat => seat != wearer)));
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        var hit = Assert.Single(damage);
        Assert.Same(host, hit.SourceCard);
        Assert.Same(victim, hit.TargetCard);
        Assert.Equal(2, hit.Amount);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(life + 2, wearer.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Parasitic Impetus", 1)]
    [Validates("Parasitic Impetus", 2)]
    [Validates("Parasitic Impetus", 3)]
    [Validates("Psychic Impetus", 1)]
    [Validates("Psychic Impetus", 2)]
    [Validates("Psychic Impetus", 3)]
    public async Task ImpetusUsesTheAuraControllerAndTheAttackersResolvingController(int seats)
    {
        foreach (var psychic in new[] { false, true })
        {
            using var game = Seats(seats);
            var host = Bear(game, game.Bob);
            var source = (Permanent)game.Place(game.Alice, psychic ? "Psychic Impetus" : "Parasitic Impetus", ZoneType.Hand);
            await CastAura(game, source, host, psychic ? "2U" : "2B");
            Assert.Equal((4, 4), (host.GetEffectivePower(), host.GetEffectiveToughness()));
            Assert.NotEqual(0u, Majik.Core.Game.Game.GoadersOf(host));
            var defending = game.Players.First(seat => seat != game.Bob && (seats == 2 || seat != game.Alice));
            var stealing = seats == 4 ? game.Players[^1] : game.Alice;
            var life = stealing.LifeTotal;
            var yours = game.Alice.LifeTotal;
            var actions = game.Record<KeywordActionEvent>();

            await Declare(game, game.Bob, (host, defending));
            host.ChangeController(stealing);
            await game.ResolveAsync();

            if (psychic)
            {
                var scry = Assert.Single(actions, action => action.Action == KeywordActionFamilies.Scry);
                Assert.Same(game.Alice, scry.Player);
                Assert.Equal(life, stealing.LifeTotal);
            }
            else
            {
                Assert.Equal(yours + (stealing == game.Alice ? 0 : 2), game.Alice.LifeTotal);
                if (stealing != game.Alice) Assert.Equal(life - 2, stealing.LifeTotal);
            }
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Caught in the Brights", 1)]
    [Validates("Caught in the Brights", 2)]
    [Validates("Caught in the Brights", 3)]
    public async Task CaughtInTheBrightsRemembersItsHostAfterTheAuraLeaves(int seats)
    {
        using var game = Seats(seats);
        var host = Bear(game, game.Bob);
        host.ClearSummoningSickness();
        var source = (Permanent)game.Place(game.Alice, "Caught in the Brights", ZoneType.Hand);
        await CastAura(game, source, host, "2W");
        var vehicle = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Vehicle).Place(game, game.Alice);
        var other = Bear(game, game.Alice);
        Assert.False(BlockLegality.CanAttack(host, out _));
        Assert.False(BlockLegality.CanBlock(host, other, out _));

        await Declare(game, game.Alice, (vehicle, game.Bob), (other, game.Players[^1]));
        Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, host.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
    }

    private static async Task CastAura(TestGame game, Permanent aura, Permanent host, string mana)
    {
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, aura, host), CastRefusals(game));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
    }
}
