using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Checks for prevention at the event of the companion instruction, in printed order (CR 608.2c, 615.1).</summary>
internal sealed record JoinedTurnDamageGame(string Damage, string Companion)
{
    private const string CreatureHexproof = "Creatures you control gain hexproof until end of turn";

    private const string LifeForEach = "You gain 1 life for each ";
    private const string UntapThose = "Untap any number of target creatures";

    internal static JoinedTurnDamageGame? Read(string line)
    {
        var parts = line.TrimEnd('.').Replace(".\n", ". ", StringComparison.Ordinal).Split(". ", StringSplitOptions.None);
        if (parts is [var one, var two])
        {
            if (one.StartsWith("Prevent all ", StringComparison.Ordinal) && two.StartsWith(LifeForEach, StringComparison.Ordinal))
                return new(one, two);
            if (two.StartsWith("Prevent all ", StringComparison.Ordinal)
                && (one.StartsWith(LifeForEach, StringComparison.Ordinal) || one == UntapThose))
                return new(two, one);
        }
        if (parts is [.. var changes, var damage] && changes.Length > 0 && damage.StartsWith("Prevent all ", StringComparison.Ordinal)
            && PermanentRiderObservation.ReadChanges(string.Join(". ", changes)) is { TargetsCreature: true }
                or { Subject: "target attacking creature" or "target attacking creature you control" or "target creature with shadow" })
            return new(damage, string.Join(". ", changes));
        return parts is [var prevention, "Draw a card" or "Populate" or CreatureHexproof]
            && prevention.StartsWith("Prevent all ", StringComparison.Ordinal) ? new(prevention, parts[1]) : null;
    }

    internal Task Play(TestGame game, SpellDef spell)
    {
        var you = game.Alice;
        var fixture = game.Place(you, DefinitionBuild.Build(
            CardDefinition.Instant("Board fixture", "{0}").WithSpell(spell).Build(), you), ZoneType.Hand);
        return Play(game, target => game.CastAsync(you, fixture, target is null ? [] : [target]));
    }

    internal async Task Play(TestGame game, Func<Permanent?, Task<bool>> putOnStack)
    {
        var you = game.Alice;
        var foe = game.Players[^1];
        using var scope = game.Game.EnterScope();
        if (PermanentRiderObservation.ReadChanges(Companion) is { } rider)
        {
            var targetDef = CardDefinition.Creature("Protected creature", "{3}", 10, 10);
            if (Companion.Contains("with shadow", StringComparison.Ordinal)) targetDef.WithKeyword("Shadow");
            var target = (Permanent)game.Place(you, DefinitionBuild.Build(targetDef.Build(), you));
            var dealer = (Permanent)game.Place(foe, "Grizzly Bears");
            var colorless = (Permanent)game.Place(foe, "Myr Enforcer");
            Majik.Core.Combat.CombatState? combatState = null;
            if (Companion.Contains("attacking", StringComparison.Ordinal))
            {
                game.SetTurn(you, StepStateType.DeclareBlockers);
                combatState = LiveAttack.Declare(you, foe, target);
                LiveAttack.Block(dealer, target);
            }
            rider.Prepare(target);
            var check = rider.Watch(target);
            var combat = Damage.StartsWith("Prevent all combat damage", StringComparison.Ordinal);
            var byColorless = Damage.EndsWith("by colorless sources", StringComparison.Ordinal);
            var attacker = byColorless ? colorless : dealer;
            var hit = new DamageIntent(attacker, 1, TargetCreature: target) { IsCombatDamage = combat };
            var atUntap = new List<int>();
            game.Services.EventBus.Subscribe<PermanentUntappedEvent>(e =>
            {
                if (e.Permanent == target) atUntap.Add(game.Services.Replacements.Apply(hit)?.Amount ?? 0);
            });
            Assert.True(await putOnStack(target));
            await game.ResolveAsync();
            check();
            if (rider.Tapped == false) Assert.Equal([1], atUntap);
            if (combatState is not null)
            {
                Assert.True(combatState.IsAttacking(target));
                Assert.True(combatState.IsBlocked(target)); // CR 506.4b
            }
            Assert.Equal(0, DamageFunnel.Deal(target, 1, attacker, combat));
            if (byColorless) Assert.Equal(1, DamageFunnel.Deal(target, 1, dealer));
            if (Damage.Contains("dealt by", StringComparison.Ordinal))
                Assert.Equal(0, DamageFunnel.Deal(dealer, 1, target, combat));
            if (combat) Assert.Equal(1, DamageFunnel.Deal(target, 1, dealer));
            Assert.Equal(1, DamageFunnel.Deal(you, 1, dealer, combat));
            return;
        }

        if (Companion == CreatureHexproof)
        {
            var protectedCreature = (Permanent)game.Place(you, "Grizzly Bears");
            var opposingCreature = (Permanent)game.Place(foe, "Hill Giant");
            Assert.True(await putOnStack(null));
            await game.ResolveAsync();
            var later = (Permanent)game.Place(you, "Grizzly Bears");
            Assert.True(protectedCreature.HasEffectiveKeyword("Hexproof"));
            Assert.False(opposingCreature.HasEffectiveKeyword("Hexproof"));
            Assert.False(later.HasEffectiveKeyword("Hexproof")); // CR 611.2c
            Assert.Equal(0, DamageFunnel.Deal(protectedCreature, 1, opposingCreature));
            Assert.Equal(0, DamageFunnel.Deal(opposingCreature, 1, protectedCreature, combat: true));
            Assert.Equal(0, DamageFunnel.Deal(later, 1, opposingCreature));
            Assert.Equal(1, DamageFunnel.Deal(you, 1, opposingCreature));
            return;
        }

        if (Companion == UntapThose)
        {
            await PlayUntap(game, putOnStack);
            return;
        }

        var board = PreventCombatDamageSpellGame.ArrangeDamage(game, [you], foe, Damage, preview: true);
        if (Companion.StartsWith(LifeForEach, StringComparison.Ordinal))
        {
            await PlayCountedLife(game, putOnStack, board);
            return;
        }
        var observations = 0;
        void Observe()
        {
            board.Then().GetAwaiter().GetResult();
            var expected = board.ExpectedResult();
            Assert.Contains('0', expected);
            Assert.Equal(expected, board.Observe());
            observations++;
        }
        if (Companion == "Draw a card")
        {
            game.Place(you, "Island", ZoneType.Library);
            game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => Observe());
        }
        else
        {
            TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 3, [CardSubtype.Bear]), you, game.Services.Zones);
            game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
            {
                if (e.ToZone == ZoneType.Battlefield && e.ArrivedCard is Permanent { IsToken: true }) Observe();
            });
        }
        Assert.True(await putOnStack(board.Slots?.SelectMany(slot => slot.Chosen).OfType<Permanent>().SingleOrDefault()));
        await game.ResolveAsync();
        Assert.Equal(1, observations);
    }

    // CR 608.2c: one instruction counts creatures as the spell resolves, and the other prevents damage for the turn.
    private async Task PlayCountedLife(TestGame game, Func<Permanent?, Task<bool>> putOnStack, BoardSpellGame.Board board)
    {
        var you = game.Alice;
        var foe = game.Players[^1];
        var attackers = foe.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.Name is "Hill Giant" or "Wind Drake").ToArray();
        var counted = Companion[LifeForEach.Length..];
        if (counted == "attacking creature") LiveAttack.Declare(foe, you, attackers);
        var creatures = game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Where(permanent => permanent.IsEffectivelyCreature()).ToArray();
        var expected = counted switch
        {
            "creature on the battlefield" => creatures.Length,
            "attacking creature" => attackers.Length,
            "creature your opponents control" => creatures.Count(creature => creature.Controller != you),
            _ => throw new NotSupportedException($"The games cannot count '{counted}'."),
        };
        var life = you.LifeTotal;
        Assert.True(await putOnStack(null));
        await game.ResolveAsync();
        Assert.Equal(life + expected, you.LifeTotal);
        await board.Then();
        Assert.Contains('0', board.ExpectedResult());
        Assert.Equal(board.ExpectedResult(), board.Observe());
    }

    // The named creatures untap and deal and take no combat damage; a creature not named does both as before.
    private static async Task PlayUntap(TestGame game, Func<Permanent?, Task<bool>> putOnStack)
    {
        var you = game.Alice;
        var foe = game.Players[^1];
        var mine = (Permanent)game.Place(you, "Grizzly Bears");
        var named = (Permanent)game.Place(foe, "Hill Giant");
        var other = (Permanent)game.Place(foe, "Colossal Dreadmaw");
        mine.Tap();
        named.Tap();
        other.Tap();
        Assert.True(await putOnStack(named));
        await game.ResolveAsync();
        Assert.Equal((false, true, true), (named.IsTapped, mine.IsTapped, other.IsTapped));
        Assert.Equal((0, 0), (DamageFunnel.Deal(named, 1, other, combat: true), DamageFunnel.Deal(mine, 1, named, combat: true)));
        Assert.Equal((1, 1), (DamageFunnel.Deal(named, 1, other), DamageFunnel.Deal(mine, 1, other, combat: true)));
    }
}
