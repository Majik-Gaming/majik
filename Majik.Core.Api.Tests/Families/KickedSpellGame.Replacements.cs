using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class KickedSpellGame
{
    private enum Replacement { Shrink, Destroy, Counter, HalfMill, Bottom, Exile, Phase }

    private static Replacement? ReplacementOf(string words) => words switch
    {
        "creatures target player controls get -1/-1 until end of turn. If this spell was kicked, those creatures get -2/-2 until end of turn instead" => Replacement.Shrink,
        "destroy target artifact if its mana value is 2 or less. If this spell was kicked, destroy that artifact if its mana value is 5 or less instead" => Replacement.Destroy,
        "counter target spell if its mana value is 2 or less. If this spell was kicked, counter that spell if its mana value is 4 or less instead" => Replacement.Counter,
        "each opponent mills eight cards. If this spell was kicked, instead each opponent mills half their library, rounded up" => Replacement.HalfMill,
        "return target creature or planeswalker you don't control to its owner's hand. If this spell was kicked, put that permanent on the bottom of its owner's library instead" => Replacement.Bottom,
        "choose target creature with mana value 3 or less. If this spell was kicked, instead choose target creature. Exile the chosen creature, then its controller gains life equal to its mana value" => Replacement.Exile,
        "target creature phases out. If this spell was kicked, each creature target player controls phases out instead" => Replacement.Phase,
        _ => null,
    };

    internal static async Task ConditionalCounterWithX(int seats, int x, bool kicked, bool countered)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var caster = game.Bob;
        game.SetTurn(caster);
        var subject = (Card)game.Place(caster, "Prosperity", ZoneType.Hand);
        var pending = await ScenarioKit.CastForX(game, caster, subject, x, $"{x}U");
        var prohibit = (Card)game.Place(you, "Prohibit", ZoneType.Hand);
        var counters = game.Record<SpellCounteredEvent>();
        Pay(game, you, prohibit, kicked);
        game.Script(you).QueueTargets([pending]);

        Assert.True(await CastIt(game, you, you, prohibit, kicked));
        Assert.Contains(pending, game.Script(you).TargetRequestsSeen[^1].LegalCandidates);
        await game.ResolveAsync();

        Assert.Equal(countered ? 1 : 0, counters.Count(e => e.CounteredSpell.Card == subject));
    }

    private static async Task CastReplacement(TestGame game, Table table, Card spell, Replacement replacement, bool kicked,
        bool restInPeace, bool countered, Scene? scene, bool omitLine)
    {
        var copying = table.Variant == Variant.Copy;
        var caster = copying ? table.Owner : table.You;
        var foe = game.Players.First(player => player != caster);
        var first = Arrange(caster, foe);
        var second = copying ? Arrange(table.You, caster) : null;
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        if (replacement == Replacement.HalfMill)
            for (var i = 0; i < game.Players.Count; i++)
                for (var added = 0; added < i; added++)
                    game.Place(game.Players[i], Land, ZoneType.Library);
        var originalLibrary = game.Players.ToDictionary(player => player, player => player.Zones.Library.CardsView.ToArray());
        var counters = game.Record<SpellCounteredEvent>();

        object? Target(Lane lane, bool paid) => replacement switch
        {
            Replacement.Counter => game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single(item => item.Card == lane.First),
            Replacement.Shrink => lane.Controller,
            Replacement.Phase when paid => lane.Controller,
            Replacement.Exile when !paid => lane.Second,
            Replacement.HalfMill => null,
            _ => lane.First,
        };

        async Task Announce(bool paid)
        {
            Pay(game, caster, spell, paid);
            if (Target(first, paid) is { } target) game.Script(caster).QueueTargets([target]);
            Assert.True(await CastIt(game, caster, table.Owner, spell, paid), $"{spell.Name}, kicked {paid}");
        }

        if (!omitLine)
        {
            if (countered)
            {
                await Announce(true);
                await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.Top!);
                // Resolving the counter also empties the pending spells underneath Prohibit.
                await game.ResolveAsync();
                using (game.Game.EnterScope())
                {
                    game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, caster);
                    if (replacement == Replacement.Counter) game.PushSpell(first.Controller, first.First);
                }
            }

            await Announce(kicked);
            if (replacement == Replacement.HalfMill) Assert.Empty(game.Script(caster).TargetRequestsSeen);
            else
            {
                var request = game.Script(caster).TargetRequestsSeen[^1];
                Assert.Contains(Target(first, kicked)!, request.LegalCandidates);
                if (replacement == Replacement.Exile)
                    Assert.Equal(kicked, request.LegalCandidates.Contains(first.First));
                if (replacement == Replacement.Bottom)
                    Assert.DoesNotContain(first.Bystander, request.LegalCandidates);
                if (replacement == Replacement.Shrink || replacement == Replacement.Phase && kicked)
                    request.LegalCandidates.Should().BeEquivalentTo(game.Players);
                if (replacement == Replacement.Phase && !kicked)
                    Assert.Contains(first.Second, request.LegalCandidates);
            }

            if (restInPeace) game.Place(foe, ScenarioKit.GraveyardReplacement);
            if (second is not null)
            {
                var original = game.Services.Stack.Top!;
                game.Script(table.You).QueueTargets([original]);
                if (Target(second, kicked) is { } copyTarget) game.Script(table.You).QueueTargets([copyTarget]);
                var copy = game.Place(table.You, ScenarioKit.SpellCopier, ZoneType.Hand);
                game.AddMana(table.You, "RR");
                Assert.True(await game.CastAsync(table.You, copy));
            }
            await game.ResolveAsync();
        }
        Verify(scene, Check);
        return;

        Lane Arrange(Player actor, Player victim)
        {
            return replacement switch
            {
                Replacement.Destroy => new(victim, game.Place(victim, "Icy Manipulator"), game.Place(victim, Ring), game.Place(victim, Land)),
                Replacement.Counter => Pending(victim),
                Replacement.Bottom => new(victim, ScenarioKit.Steal(game, actor, victim, "Ajani Goldmane"),
                    game.Place(victim, Bears), game.Place(actor, Giant)),
                Replacement.Exile => new(victim, ScenarioKit.Steal(game, actor, victim, "Shivan Dragon"),
                    ScenarioKit.Steal(game, actor, victim, Courser), game.Place(victim, Land)),
                _ => new(victim, game.Place(victim, Giant), game.Place(victim, Courser), game.Place(victim, Land)),
            };
        }

        Lane Pending(Player victim)
        {
            var subject = game.Place(victim, "Fact or Fiction", ZoneType.Hand);
            game.PushSpell(victim, subject);
            return new(victim, subject, game.Place(victim, Bears), game.Place(victim, Land));
        }

        void Check()
        {
            if (replacement == Replacement.HalfMill)
            {
                foreach (var (player, library) in originalLibrary)
                {
                    var expected = library.Length;
                    foreach (var actor in copying ? new[] { table.You, caster } : [caster])
                        if (player != actor)
                            expected -= Math.Min(expected, kicked ? (expected + 1) / 2 : 8);
                    player.Zones.Library.CardsView.Should().Equal(library.Skip(library.Length - expected));
                }
                return;
            }

            foreach (var lane in second is null ? [first] : new[] { first, second })
            {
                switch (replacement)
                {
                    case Replacement.Shrink:
                        var penalty = kicked ? 2 : 1;
                        Assert.Equal(3 - penalty, ((Permanent)lane.First).GetEffectivePower());
                        Assert.Equal(3 - penalty, ((Permanent)lane.Second).GetEffectiveToughness());
                        break;
                    case Replacement.Destroy:
                        Assert.Equal(kicked ? restInPeace ? ZoneType.Exile : ZoneType.Graveyard : ZoneType.Battlefield, lane.First.Zone);
                        Assert.Equal(ZoneType.Battlefield, lane.Second.Zone);
                        break;
                    case Replacement.Counter:
                        Assert.Equal(kicked ? 1 : 0, counters.Count(e => e.CounteredSpell.Card == lane.First));
                        break;
                    case Replacement.Bottom:
                        Assert.Equal(kicked ? ZoneType.Library : ZoneType.Hand, lane.First.Zone);
                        if (kicked) Assert.Same(lane.First, lane.First.Owner!.Zones.Library.CardsView[^1]);
                        if (!kicked) Assert.Contains(lane.First, lane.First.Owner!.Zones.Hand.CardsView);
                        break;
                    case Replacement.Exile:
                        Assert.Equal(kicked ? ZoneType.Exile : ZoneType.Battlefield, lane.First.Zone);
                        Assert.Equal(!kicked ? ZoneType.Exile : ZoneType.Battlefield, lane.Second.Zone);
                        Assert.Equal(life[lane.Controller] + (kicked ? 6 : 3), lane.Controller.LifeTotal);
                        break;
                    case Replacement.Phase:
                        Assert.True(((Permanent)lane.First).IsPhasedOut);
                        Assert.Equal(kicked, ((Permanent)lane.Second).IsPhasedOut);
                        break;
                }
                Assert.Equal(ZoneType.Battlefield, lane.Bystander.Zone);
                Assert.False(((Permanent)lane.Bystander).IsPhasedOut);
            }
            if (replacement == Replacement.Shrink)
            {
                game.Services.Effects.ExpireEndOfTurn();
                Assert.Equal(3, ((Permanent)first.First).GetEffectivePower());
            }
        }
    }
}
