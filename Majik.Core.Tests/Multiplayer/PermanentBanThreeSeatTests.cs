using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class PermanentBanThreeSeatTests
{
    public static IEnumerable<(string Card, int Number, OpponentWordings Wordings)> DetainLines() =>
        from name in GeneratedCardInventory.Names
        let card = EmbeddedCardRepository.Shared.GetByName(name)!
        from line in PrintedLines.Of(card)
        where line.Text.StartsWith("Detain ", StringComparison.Ordinal)
            || line.Text.Contains(": Detain ", StringComparison.Ordinal)
            || line.Text.Contains(", detain ", StringComparison.Ordinal)
        select (name, line.Number, OpponentWording.Of(line.Text));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatPrintedLines(nameof(DetainLines))]
    public async Task DetainCanReachTheThirdSeat(string name, int number)
    {
        using var game = new TestGame(carol: new());
        using var scope = game.Game.EnterScope();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var text = PrintedLines.Of(row).Single(line => line.Number == number).Text;
        var caster = game.Alice;
        game.SetTurn(caster);
        var own = (Permanent)game.Place(caster, "Devoted Druid");
        var second = (Permanent)game.Place(game.Bob, "Devoted Druid");
        var third = (Permanent)game.Place(game.Carol, "Devoted Druid");
        var several = text.Contains("up to two", StringComparison.Ordinal);
        var sweep = text.Contains("detain each ", StringComparison.Ordinal);
        game.Script(caster).OtherTargets = request =>
        {
            Assert.Contains(second, request.LegalCandidates);
            Assert.Contains(third, request.LegalCandidates);
            Assert.DoesNotContain(own, request.LegalCandidates);
            return several ? [third, second] : [third];
        };
        game.Place(caster, "Forest", ZoneType.Library);

        if (text.StartsWith("Detain ", StringComparison.Ordinal))
        {
            var spell = game.Place(caster, name, ZoneType.Hand);
            game.AddMana(caster, "1WU");
            Assert.True(await game.CastAsync(caster, spell));
        }
        else if (text.Contains(": Detain ", StringComparison.Ordinal))
        {
            var source = game.Place(caster, name);
            var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), a =>
                a.Definition is ActivatedAbilityDef { Effect: EffectDef.KeywordAction { Action: KeywordActionKind.Detain } });
            game.AddMana(caster, "3WU");
            Assert.True(await game.ActivateAsync(caster, ability));
        }
        else if (text.Contains(" attacks,", StringComparison.Ordinal))
        {
            var source = (Permanent)game.Place(caster, name);
            source.ClearSummoningSickness();
            var combat = LiveAttack.Declare(caster, game.Bob, source);
            game.Services.EventBus.Publish(new CreatureAttacksEvent(source, game.Bob));
            LiveAttack.Announce(combat);
        }
        else if (text.StartsWith("At the beginning of your upkeep", StringComparison.Ordinal))
        {
            game.Place(caster, name);
            await game.BeginStepAsync(StepStateType.Upkeep);
        }
        else game.Enter(caster, name);

        await game.ResolveAsync();
        Check(third, true);
        Check(second, several || sweep);
        Check(own, false);

        void Check(Permanent permanent, bool detained)
        {
            var effects = game.Services.Effects;
            Assert.Equal(detained, effects.HasRestriction(permanent, CombatRestriction.CannotAttack));
            Assert.Equal(detained, effects.HasRestriction(permanent, CombatRestriction.CannotBlock));
            Assert.Equal(detained, effects.HasActivationRestriction(permanent, isManaAbility: true));
        }
    }

    [Fact]
    [ThreeSeatProof("Prison Term", 3, OpponentWordings.AnOpponent)]
    public async Task AnAuraCanFollowTheThirdSeatsNewCreature()
    {
        using var game = new TestGame(carol: new());
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Alice);
        var previous = (Permanent)game.Place(game.Bob, "Devoted Druid");
        var aura = (Permanent)game.Place(game.Alice, "Prison Term", ZoneType.Hand);
        game.AddMana(game.Alice, "1WW");
        Assert.True(await game.CastAsync(game.Alice, aura, previous));
        await game.ResolveAsync();

        game.Script(game.Alice).QueueYesNo(true);
        var next = (Permanent)game.Enter(game.Carol, "Devoted Druid");
        await game.ResolveAsync();
        Assert.Same(next, aura.AttachedTo);
        Assert.False(game.Services.Effects.HasActivationRestriction(previous));
        Assert.True(game.Services.Effects.HasActivationRestriction(next));
    }
}
