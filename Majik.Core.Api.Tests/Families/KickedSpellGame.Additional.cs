using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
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

    private const string UnstableDamage = "damage can't be prevented this turn. If this spell was kicked, it deals 5 damage to target player or planeswalker";
    private const string UnpreventableInstead = "~ deals 3 damage to any target. If this spell was kicked, instead it deals 10 damage to that permanent or player and the damage can't be prevented";

    // CR 615.7, 702.33e: the kicked number of damage takes the place of the first one.
    private const string ShieldInstead = "prevent the next 2 damage that would be dealt to any target this turn. If this spell was kicked, prevent the next 4 damage that would be dealt to that permanent or player this turn instead";
    private const string SharedShieldInstead = "prevent the next 3 damage that would be dealt this turn to any number of targets, divided as you choose. If this spell was kicked, prevent the next 6 damage this way instead";

    private static bool HasAdditionalBoard(string words) =>
        words is DrawThenDiscard or ScryThenLand or DrawBeforeDamage or DividedDamage or ReturnPair or ShieldPair or UnstableDamage or UnpreventableInstead
            or ShieldInstead or SharedShieldInstead;

    private static async Task CastAdditional(TestGame game, Table table, Card spell, string words, bool kicked,
        bool restInPeace, bool countered, Scene? scene, bool omitLine, bool withoutPrevention)
    {
        var (you, owner) = (table.You, table.Owner);
        var copying = table.Variant == Variant.Copy;
        var caster = copying ? owner : you;
        if (words is DrawThenDiscard or DrawBeforeDamage) DiscardInstructionGame.FillHands(game);
        var original = BoardFor(caster);
        var copied = copying ? BoardFor(you) : null;
        var prevention = words is UnstableDamage or UnpreventableInstead
            ? game.Players.ToDictionary(player => player, player => (player.LifeTotal, Shield: new FiniteDamageShield(player, 10)))
            : null;
        if (prevention is not null)
            foreach (var (_, shield) in prevention.Values)
                if (!withoutPrevention) game.Services.Replacements.Register(shield);
        var damage = game.Record<DamageDealtEvent>();
        var discard = game.Record<DiscardedEvent>();
        var draw = game.Record<CardDrawnEvent>();
        var scry = game.Record<KeywordActionEvent>();

        object[] Targets(AdditionalBoard board, bool announced) => words switch
        {
            DrawThenDiscard or UnstableDamage when announced => [board.Foe],
            UnpreventableInstead => [board.Foe],
            DividedDamage when announced => [board.Creature, board.Foe],
            SharedShieldInstead => [board.Creature, board.Foe],
            ShieldInstead => [board.Creature],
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
            if (words == SharedShieldInstead) game.Script(caster).QueueDamageDivision(announced ? 4 : 2, announced ? 2 : 1);
            Assert.True(await CastIt(game, caster, owner, spell, announced), spell.Name);
        }

        if (!omitLine)
        {
            if (countered)
            {
                await Cast(true);
                await ScenarioKit.Cast(game, original.Foe, "Counterspell", "UU", game.Services.Stack.Top!);
                if (words == UnpreventableInstead)
                {
                    await game.Services.Resolver.ResolveTopAsync(game.Services.Stack,
                        AgentRegistry.Get, game.Context(caster));
                    Assert.Same(spell, Assert.IsAssignableFrom<ISpell>(game.Services.Stack.GetAll().Single()).Card);
                    kicked = true;
                }
                else
                {
                    await game.ResolveAsync();
                    using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, caster);
                    kicked = false;
                }
            }
            if (!countered || words != UnpreventableInstead) await Cast(kicked);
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
                if (words == SharedShieldInstead)
                    Assert.Equal(omitLine ? 0 : forms.Count(board => board.Foe == player) * (kicked ? 2 : 1), Prevented(player));
                if (prevention is not null)
                {
                    var (life, shield) = prevention[player];
                    var aimed = forms.Count(board => board.Foe == player);
                    var expected = words == UnstableDamage ? (kicked ? 5 : 0) : (kicked ? 10 : withoutPrevention ? 3 : 0);
                    Assert.Equal(life - expected * aimed, player.LifeTotal);
                    Assert.Equal(words == UnpreventableInstead && !kicked && !withoutPrevention ? 10 - 3 * aimed : 10,
                        shield.RemainingPool);
                }
            }
            if (words == UnstableDamage)
            {
                // The turn restriction also applies to a later hit from an unrelated source, even when unkicked (CR 615.12).
                using var scope = game.Game.EnterScope();
                Assert.Equal(1, DamageFunnel.Deal(original.Foe, 1, original.Creature));
            }
        });
        return;

        int Prevented(object recipient)
        {
            using var scope = game.Game.EnterScope();
            return DamageShieldWords.Prevented(game, recipient, combat: false);
        }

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
                    Assert.Equal(0, Hit(board.Creature, combat: true));
                    Assert.Equal(kicked ? 0 : 1, Hit(board.Second, combat: true));
                    Assert.Equal(1, Hit(board.Creature, combat: false));
                    Assert.Equal(1, Hit(board.Second, combat: false));
                    break;
                case ShieldInstead or SharedShieldInstead:
                    Assert.Equal(plays ? kick ? 4 : 2 : 0, Prevented(board.Creature));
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
