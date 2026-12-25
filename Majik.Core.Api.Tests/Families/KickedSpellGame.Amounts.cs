using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class KickedSpellGame
{
    // Expectations from the printed paragraphs, independent of the definition and its instruction readers.
    private enum Action { Any, Creature, Flying, Ground, All, Pump, Team, Copy, Tokens }
    private sealed record Amount(Action Kind, int Plain, int Kicked, int? Toughness = null, params string[] Grants);

    private static Amount? AmountOf(string name)
    {
        var words = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!.Split('\n')
            .Single(line => line.Contains("was kicked,", StringComparison.Ordinal)).Replace(name, "~", StringComparison.Ordinal);
        return words switch
        {
            "~ deals 2 damage to any target. If this spell was kicked, it deals 4 damage instead." => new(Action.Any, 2, 4),
            "~ deals 3 damage to any target. If this spell was kicked, it deals 5 damage instead." => new(Action.Any, 3, 5),
            "~ deals 2 damage to target creature. If this spell was kicked, it deals 4 damage instead." => new(Action.Creature, 2, 4),
            "~ deals 2 damage to target creature. If this spell was kicked, it deals 5 damage to that creature instead." => new(Action.Creature, 2, 5),
            "~ deals 1 damage to each creature. If it was kicked, it deals 2 damage to each creature instead." => new(Action.All, 1, 2),
            "~ deals 1 damage to each creature with flying and each player. If this spell was kicked, it deals 4 damage to each creature with flying and each player instead." => new(Action.Flying, 1, 4),
            "~ deals 1 damage to each creature without flying and each player. If this spell was kicked, it deals 4 damage to each creature without flying and each player instead." => new(Action.Ground, 1, 4),
            "Target creature gets +2/+2 until end of turn. If this spell was kicked, that creature gets +5/+5 until end of turn instead." => new(Action.Pump, 2, 5),
            "Target creature gets +3/+3 until end of turn. If this spell was kicked, that creature gets +5/+5 until end of turn instead." => new(Action.Pump, 3, 5),
            "Target creature gets +3/+3 until end of turn. If this spell was kicked, instead that creature gets +4/+4 and gains trample and haste until end of turn." => new(Action.Pump, 3, 4, 4, "Trample", "Haste"),
            "Creatures you control get +1/+1 until end of turn. If this spell was kicked, those creatures get +2/+1 until end of turn instead." => new(Action.Team, 1, 2, 1),
            "Creatures you control get +1/+1 until end of turn. If this spell was kicked, instead creatures you control get +2/+2 and gain first strike until end of turn." => new(Action.Team, 1, 2, 2, "First strike"),
            "Create a token that's a copy of target creature. If this spell was kicked, create five of those tokens instead." => new(Action.Copy, 1, 5),
            "Create two 1/1 green Saproling creature tokens. If this spell was kicked, create four of those tokens instead." => new(Action.Tokens, 2, 4),
            _ => null,
        };
    }

    private static async Task CastAmount(TestGame game, Table table, string name, Amount amount, bool kicked,
        bool restInPeace, bool countered)
    {
        var copying = table.Variant == Variant.Copy;
        var caster = copying ? table.Owner : table.You;
        var foe = game.Players.First(player => player != caster);
        var wall = (Permanent)game.Place(foe, "Wall of Stone");
        var flyer = (Permanent)game.Place(caster, "Shivan Dragon");
        var bears = (Permanent)game.Place(caster, Bears);
        var spell = game.Place(table.Owner, name, caster == table.Owner ? ZoneType.Hand : ZoneType.Exile);
        if (spell.Zone == ZoneType.Exile) ExilePlayPermission.Grant(spell, caster, PermittedCastPrice.ItsManaCost);
        if (EmbeddedCardRepository.Shared.GetByName(name)!.TypeLine.Contains("Lesson", StringComparison.Ordinal))
            Assert.True(spell.HasSubtype(CardSubtype.Lesson));
        var targeted = amount.Kind is Action.Any or Action.Creature or Action.Pump or Action.Copy;
        var hits = game.Record<DamageDealtEvent>();

        async Task Cast(bool kick)
        {
            Pay(game, caster, spell, kick);
            if (targeted) game.Script(caster).QueueTargets([wall]);
            (await CastIt(game, caster, table.Owner, spell, kick)).Should().BeTrue($"{name}, kicked {kick}");
            caster.ManaPool.IsEmpty.Should().BeTrue();
        }

        if (countered)
        {
            await Cast(true);
            await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.GetAll().Single());
            await game.ResolveAsync();
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, caster);
        }
        await Cast(kicked);
        var requests = game.Script(caster).TargetRequestsSeen;
        requests.Should().HaveCount(targeted ? countered ? 2 : 1 : 0);
        if (targeted)
        {
            object[] legal = amount.Kind == Action.Any ? [wall, bears, flyer, .. game.Players] : [wall, bears, flyer];
            requests[^1].LegalCandidates.Should().BeEquivalentTo(legal);
        }

        if (copying)
        {
            var copy = game.Place(table.You, ScenarioKit.SpellCopier, ZoneType.Hand);
            game.AddMana(table.You, "RR");
            game.Script(table.You).QueueTargets([game.Services.Stack.GetAll().Single()]);
            if (targeted) game.Script(table.You).QueueTargets([]);
            (await game.CastAsync(table.You, copy)).Should().BeTrue();
        }
        if (restInPeace) game.Place(foe, ScenarioKit.GraveyardReplacement);
        await game.ResolveAsync();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        var n = kicked ? amount.Kicked : amount.Plain;
        var times = copying ? 2 : 1;
        switch (amount.Kind)
        {
            case Action.Pump:
            case Action.Team:
                void Check(Permanent creature, int power, int toughness, int changes)
                {
                    creature.GetEffectivePower().Should().Be(power + n * changes);
                    creature.GetEffectiveToughness().Should().Be(toughness + (kicked ? amount.Toughness ?? n : n) * changes);
                    foreach (var keyword in amount.Grants)
                        creature.HasEffectiveKeyword(keyword).Should().Be(kicked && changes != 0);
                }
                Check(wall, 0, 8, amount.Kind == Action.Pump ? times : times - 1);
                Check(bears, 2, 2, amount.Kind == Action.Team ? 1 : 0);
                Check(flyer, 5, 5, amount.Kind == Action.Team ? 1 : 0);
                game.Services.Effects.ExpireEndOfTurn();
                Check(wall, 0, 8, 0);
                Check(bears, 2, 2, 0);
                Check(flyer, 5, 5, 0);
                break;
            case Action.Copy:
            case Action.Tokens:
                foreach (var player in game.Players)
                {
                    var tokens = player.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c.IsToken).ToList();
                    tokens.Should().HaveCount(player == caster || copying && player == table.You ? n : 0);
                    foreach (var token in tokens)
                    {
                        Assert.Same(player, token.Controller);
                        if (amount.Kind == Action.Copy)
                        {
                            Assert.Equal(wall.Name, token.Name);
                            Assert.Equal((0, 8), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                            Assert.True(token.HasEffectiveKeyword("Defender"));
                        }
                        else
                        {
                            Assert.Contains(CardSubtype.Saproling, token.Subtypes);
                            Assert.Equal([ManaColor.Green], token.GetEffectiveColors());
                            Assert.Equal((1, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                        }
                    }
                }
                break;
            default:
                object[] recipients = amount.Kind switch
                {
                    Action.Flying => [flyer, .. game.Players],
                    Action.Ground => [wall, bears, .. game.Players],
                    Action.All => [wall, bears, flyer],
                    _ => [wall],
                };
                // If a copy killed a recipient the original cannot hit it again (CR 704.5g).
                hits.Should().OnlyContain(hit => hit.Amount == n && hit.SourceCard!.Name == name);
                var expected = copying ? recipients.Concat(recipients.Where(r => r != bears || n < 2)) : recipients;
                hits.Select(h => (object?)h.TargetCard ?? h.TargetPlayer).Should().BeEquivalentTo(expected);
                break;
        }
    }
}
