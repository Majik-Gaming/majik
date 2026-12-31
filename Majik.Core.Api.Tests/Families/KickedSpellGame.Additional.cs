using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class KickedSpellGame
{
    private const string DrawThenDiscard = "draw three cards, then discard two cards. If this spell was kicked, target player discards two cards";
    private const string ScryThenLand = "scry 2, then draw a card. If this spell was kicked, you may put a land card from your hand onto the battlefield";
    private const string DrawBeforeDamage = "if this spell was kicked, draw a card. ~ deals damage to target creature or planeswalker equal to the number of cards in your hand";
    private const string DividedDamage = "~ deals 5 damage to target creature. If this spell was kicked, it deals 10 damage divided as you choose among any number of targets instead";

    private const string ReturnPair = "return target creature card from your graveyard to your hand. If this spell was kicked, instead return two target creature cards from your graveyard to your hand";

    private const string ShieldPair = "prevent all combat damage target creature would deal this turn. If this spell was kicked, prevent all combat damage another target creature would deal this turn";

    private static bool HasAdditionalBoard(string words) =>
        words is DrawThenDiscard or ScryThenLand or DrawBeforeDamage or DividedDamage or ReturnPair or ShieldPair;

    private static async Task CastAdditional(TestGame game, Table table, Card spell, string words, bool kicked,
        bool restInPeace, bool countered, Scene? scene, bool omitLine)
    {
        var (you, owner) = (table.You, table.Owner);
        var copying = table.Variant == Variant.Copy;
        var caster = copying ? owner : you;
        if (words is DrawThenDiscard or DrawBeforeDamage) DiscardInstructionGame.FillHands(game);
        var original = BoardFor(caster);
        var copied = copying ? BoardFor(you) : null;
        var damage = game.Record<DamageDealtEvent>();
        var discard = game.Record<DiscardedEvent>();
        var draw = game.Record<CardDrawnEvent>();
        var scry = game.Record<KeywordActionEvent>();

        object[] Targets(AdditionalBoard board, bool announced) => words switch
        {
            DrawThenDiscard when announced => [board.Foe],
            DividedDamage when announced => [board.Creature, board.Foe],
            DrawBeforeDamage or DividedDamage => [board.Creature],
            ReturnPair or ShieldPair => announced ? [board.Creature, board.Second] : [board.Creature],
            _ => [],
        };

        async Task Cast(bool announced)
        {
            Pay(game, caster, spell, announced);
            var targets = Targets(original, announced);
            // CR 601.2c. "Another target" is a second choice, unlike "two target" in ReturnPair.
            if (words == ShieldPair)
            {
                foreach (var target in targets) game.Script(caster).QueueTargets([target]);
            }
            else if (targets.Length > 0) game.Script(caster).QueueTargets(targets);
            if (words == DividedDamage && announced) game.Script(caster).QueueDamageDivision(6, 4);
            Assert.True(await CastIt(game, caster, owner, spell, announced), spell.Name);
        }

        if (!omitLine)
        {
            if (countered)
            {
                await Cast(true);
                await ScenarioKit.Cast(game, original.Foe, "Counterspell", "UU", game.Services.Stack.Top!);
                await game.ResolveAsync();
                using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, caster);
                kicked = false;
            }
            await Cast(kicked);
            if (words == ShieldPair && kicked)
                Assert.DoesNotContain(original.Creature, game.Script(caster).TargetRequestsSeen[^1].LegalCandidates);
            if (restInPeace && words != ReturnPair) game.Place(original.Foe, ScenarioKit.GraveyardReplacement);
            if (copied is not null)
            {
                var stackSpell = game.Services.Stack.Top!;
                var copier = game.Place(you, ScenarioKit.SpellCopier, ZoneType.Hand);
                game.AddMana(you, "RR");
                game.Script(you).QueueTargets([stackSpell]);
                foreach (var target in Targets(copied, kicked)) game.Script(you).QueueTargets([target]);
                Assert.True(await game.CastAsync(you, copier));
            }
            if (restInPeace && words == ReturnPair) await game.EnterAsync(original.Foe, ScenarioKit.GraveyardReplacement);
            if (words == ScryThenLand && kicked)
                foreach (var board in copied is null ? [original] : new[] { copied, original })
                {
                    game.Script(board.Caster).QueueYesNo(true);
                    game.Script(board.Caster).QueueChoice(_ => [board.Second]);
                }
            await game.ResolveAsync();
        }

        Verify(scene, () =>
        {
            Check(original);
            if (copied is not null) Check(copied);
            foreach (var player in game.Players)
            {
                var forms = copied is null ? [original] : new[] { original, copied };
                var named = !omitLine && kicked ? forms.Count(board => board.Foe == player) : 0;
                if (words == DrawThenDiscard)
                {
                    var own = !omitLine ? forms.Count(board => board.Caster == player) : 0;
                    Assert.Equal(2 * (own + named), discard.Count(item => item.Player == player));
                }
                if (words == DividedDamage)
                    Assert.Equal(4 * named, damage.Where(item => item.TargetPlayer == player).Sum(item => item.Amount));
            }
        });
        return;

        AdditionalBoard BoardFor(Player seat)
        {
            var foe = game.Players.FirstOrDefault(player => player != caster && player != you)
                ?? game.Players.First(player => player != seat);
            var creature = words == ReturnPair ? game.Place(seat, Giant, ZoneType.Graveyard) : game.Place(foe, Giant);
            var second = words == ReturnPair ? game.Place(seat, Bears, ZoneType.Graveyard)
                : words == ShieldPair ? game.Place(foe, Bears) : game.Place(seat, "Mountain", ZoneType.Hand);
            return new(seat, foe, creature, second, seat.Zones.Hand.Count - (seat == caster && spell.Zone == ZoneType.Hand ? 1 : 0));
        }

        void Check(AdditionalBoard board)
        {
            var plays = !omitLine;
            var kick = plays && kicked;
            switch (words)
            {
                case DrawThenDiscard:
                    Assert.Equal(plays ? 3 : 0, draw.Count(item => item.Player == board.Caster));
                    break;
                case ScryThenLand:
                    Assert.Equal(plays ? 1 : 0, draw.Count(item => item.Player == board.Caster));
                    Assert.Equal(plays ? 2 : 0, scry.Where(item => item.Player == board.Caster
                        && item.Action == KeywordActionFamilies.Scry).Sum(item => item.Amount));
                    Assert.Equal(kick ? ZoneType.Battlefield : ZoneType.Hand, board.Second.Zone);
                    break;
                case DrawBeforeDamage:
                    Assert.Equal(kick ? 1 : 0, draw.Count(item => item.Player == board.Caster));
                    Assert.Equal(plays ? board.Hand + (kick ? 1 : 0) : 0,
                        damage.Where(item => ReferenceEquals(item.TargetCard, board.Creature)).Sum(item => item.Amount));
                    break;
                case ReturnPair:
                    var unreturned = plays && restInPeace ? ZoneType.Exile : ZoneType.Graveyard;
                    Assert.Equal(plays && !restInPeace ? ZoneType.Hand : unreturned, board.Creature.Zone);
                    Assert.Equal(kick && !restInPeace ? ZoneType.Hand : unreturned, board.Second.Zone);
                    break;
                case ShieldPair:
                    // CR 615.1a: only the damage these creatures deal, and only in combat.
                    Assert.Equal(plays ? 0 : 1, Hit(board.Creature, combat: true));
                    Assert.Equal(kick ? 0 : 1, Hit(board.Second, combat: true));
                    Assert.Equal(1, Hit(board.Creature, combat: false));
                    Assert.Equal(1, Hit(board.Second, combat: false));
                    break;
                case DividedDamage:
                    Assert.Equal(plays ? kick ? 6 : 5 : 0,
                        damage.Where(item => ReferenceEquals(item.TargetCard, board.Creature)).Sum(item => item.Amount));
                    break;
            }

            int Hit(Card dealer, bool combat)
            {
                using var scope = game.Game.EnterScope();
                return DamageFunnel.Deal(board.Caster, 1, dealer, combat);
            }
        }
    }

    private sealed record AdditionalBoard(Player Caster, Player Foe, Card Creature, Card Second, int Hand);
}
