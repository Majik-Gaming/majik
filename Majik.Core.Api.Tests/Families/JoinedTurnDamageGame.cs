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
    internal static JoinedTurnDamageGame? Read(string line)
    {
        var parts = line.TrimEnd('.').Split(". ", StringSplitOptions.None);
        if (parts is [var untap, var damage] && untap.StartsWith("Untap ", StringComparison.Ordinal)
            && damage.StartsWith("Prevent all ", StringComparison.Ordinal))
            return new(damage, untap);
        return parts is [var prevention, "Draw a card" or "Populate"]
            && prevention.StartsWith("Prevent all ", StringComparison.Ordinal) ? new(prevention, parts[1]) : null;
    }

    internal async Task Play(TestGame game, SpellDef spell)
    {
        var you = game.Alice;
        var foe = game.Bob;
        var fixture = game.Place(you, DefinitionBuild.Build(
            CardDefinition.Instant("Board fixture", "{0}").WithSpell(spell).Build(), you), ZoneType.Hand);
        if (Companion.StartsWith("Untap ", StringComparison.Ordinal))
        {
            var targetDef = CardDefinition.Creature("Untap witness", "{3}", 3, 3);
            if (Companion.Contains("with shadow", StringComparison.Ordinal)) targetDef.WithKeyword("Shadow");
            var target = (Permanent)game.Place(you, DefinitionBuild.Build(targetDef.Build(), you));
            var dealer = (Permanent)game.Place(foe, "Grizzly Bears");
            using var scope = game.Game.EnterScope();
            if (Companion.Contains("attacking", StringComparison.Ordinal))
            {
                game.SetTurn(you, StepStateType.DeclareBlockers);
                LiveAttack.Declare(you, foe, target);
            }
            target.Tap();
            var combat = Damage.StartsWith("Prevent all combat damage", StringComparison.Ordinal);
            var hit = new DamageIntent(dealer, 1, TargetCreature: target) { IsCombatDamage = combat };
            var atUntap = new List<int>();
            game.Services.EventBus.Subscribe<PermanentUntappedEvent>(e =>
            {
                if (e.Permanent == target) atUntap.Add(game.Services.Replacements.Apply(hit)?.Amount ?? 0);
            });
            Assert.True(await game.CastAsync(you, fixture, target));
            await game.ResolveAsync();
            Assert.Equal([1], atUntap);
            Assert.Equal(0, DamageFunnel.Deal(target, 1, dealer, combat));
            if (Damage.Contains("dealt by", StringComparison.Ordinal))
                Assert.Equal(0, DamageFunnel.Deal(dealer, 1, target, combat));
            if (combat) Assert.Equal(1, DamageFunnel.Deal(target, 1, dealer));
            return;
        }

        var board = PreventCombatDamageSpellGame.ArrangeDamage(game, [you], foe, Damage, preview: true);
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
        board.QueueTargets(game.Script(you));
        Assert.True(await game.CastAsync(you, fixture));
        await game.ResolveAsync();
        Assert.Equal(1, observations);
    }
}
