using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StormAuraCopyInAGameTests
{
    private const string Aura = "Ancestral Mask";

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AuraCopiesResolveAsTokensOnlyForTheirOwnLegalHosts(int seats, bool blink)
    {
        // A proved Aura supplies its enchant program while the controller-restricted reader is built in U119.
        var mask = Majik.Core.CardData.Defined.Generated.AncestralMask.Definition;
        var face = mask.Faces[0];
        var abilities = new Seq<AbilityDef>(face.Abilities.Append(new AbilityDef.Keyword("Storm")));
        var definition = new CardDefinition(mask.Name, mask.Layout, Seq.Of(new FaceDef(face.Printed, abilities, face.Spell)));
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [Aura] = definition });
        var alice = game.Alice;
        game.SetTurn(alice);
        var a = (Creature)game.Place(alice, "Hill Giant");
        var b = (Creature)game.Place(alice, "Hill Giant");
        var oldB = b.Ref;

        await ScenarioKit.PutReplacement(game, alice, "Doubling Season");
        await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
        await game.ResolveAsync();

        var copying = game.Record<SpellCopiedEvent>();
        var casts = game.Record<SpellCastEvent>();
        if (blink)
        {
            var flicker = game.Place(alice, "Flicker of Fate", ZoneType.Hand);
            game.AddMana(alice, "1W");
            game.Services.EventBus.Subscribe<SpellCopiedEvent>(_ =>
            {
                if (copying.Count == 2)
                    game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
                    {
                        game.Script(alice).QueueTargets([b]);
                        return new PriorityAction.CastSpell(flicker, []);
                    });
            });
        }

        var original = (Permanent)await ScenarioKit.Cast(game, alice, Aura, "2G", a);
        game.Script(alice).QueueTargets([]);
        game.Script(alice).QueueTargets([b]);
        await game.ResolveAsync();

        Assert.Equal(2, copying.Count);
        Assert.Single(casts, cast => cast.Spell.Card.Name == Aura);
        var copies = alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken && p.Name == Aura).ToArray();
        Assert.Equal(blink ? 1 : 2, copies.Length);
        Assert.Same(a, original.AttachedTo);
        Assert.Single(copies, copy => copy.AttachedTo == a);
        if (blink)
        {
            Assert.NotEqual(oldB, b.Ref);
            Assert.Equal((3, 3), (b.Power, b.Toughness));
            Assert.Equal((11, 11), (a.Power, a.Toughness));
        }
        else
        {
            Assert.Single(copies, copy => copy.AttachedTo == b);
            Assert.Equal((9, 9), (b.Power, b.Toughness));
            Assert.Equal((15, 15), (a.Power, a.Toughness));
        }
    }
}
