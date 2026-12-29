using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatKeywordLinesInAGameTests
{
    private static async Task Evasion(CombatSubject subject, string keyword)
    {
        using (var game = NewGame(subject.Variant))
        {
            var attacker = subject.Put(game);
            var power = attacker.GetEffectivePower();
            var allowed = EvasionPartner(game, Foe(game), power, subject, except: null);
            var rejected = keyword == "skulk"
                ? EvasionPartner(game, Foe(game), power + 1, subject, except: null)
                : EvasionPartner(game, Foe(game), power, subject, except: keyword);
            var mayBlock = BlockLegality.CanBlock(allowed, attacker, game.Services.Effects);
            var evades = !BlockLegality.CanBlock(rejected, attacker, game.Services.Effects);
            var fought = await Fight(game, You(game), [attacker], mayBlock ? [(allowed, attacker)] : []);
            subject.Check(game, () =>
            {
                evades.Should().BeTrue();
                fought.Refused.Should().BeEmpty();
                fought.Blocked(allowed, attacker).Should().BeTrue();
                fought.Attacked(attacker).Should().BeTrue();
            });
        }

        if (keyword == "skulk" || !subject.CanBlock) return;
        using (var game = NewGame(subject.Variant))
        {
            var bearer = subject.Put(game);
            var plain = EvasionPartner(game, Foe(game), 1, subject, except: keyword, attacking: true);
            var other = EvasionPartner(game, Foe(game), 1, subject, except: null, attacking: true);
            var mayBlockPlain = BlockLegality.CanBlock(bearer, plain, game.Services.Effects);
            var mayBlockOther = BlockLegality.CanBlock(bearer, other, game.Services.Effects);
            var fought = await Fight(game, Foe(game), [plain, other], mayBlockOther ? [(bearer, other)] : []);
            subject.Check(game, () =>
            {
                mayBlockPlain.Should().Be(keyword == "horsemanship");
                fought.Refused.Should().BeEmpty();
                fought.Blocked(bearer, other).Should().BeTrue();
            });
        }
    }

    private static async Task Flanking(CombatSubject subject)
    {
        using var game = NewGame(subject.Variant);
        var attacker = subject.Put(game);
        var weak = EvasionPartner(game, Foe(game), 1, subject, except: null, toughness: 1);
        var immune = EvasionPartner(game, Foe(game), 1, subject, except: null, flanking: true, toughness: 1);
        var weakened = new List<Permanent>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Flanking", TriggeringObject.Card: Permanent blocker })
                weakened.Add(blocker);
        });

        var fought = await Fight(game, You(game), [attacker], (weak, attacker), (immune, attacker));

        subject.Check(game, () =>
        {
            fought.Refused.Should().BeEmpty();
            fought.Blocked(weak, attacker).Should().BeTrue();
            fought.Blocked(immune, attacker).Should().BeTrue();
            weakened.Should().Equal(weak);
            fought.DealtBy(weak, attacker).Should().Be(0);
        });
    }

    private static Permanent EvasionPartner(TestGame game, Player player, int power, CombatSubject subject,
        string? except, bool flanking = false, int toughness = 30, bool attacking = false)
    {
        var builder = CardDefinition.Creature("Combat partner", "{0}", power, toughness);
        foreach (var keyword in new[] { "Shadow", "Horsemanship" })
        {
            var lower = keyword.ToLowerInvariant();
            if (lower != except && subject.Prints(lower)) builder.WithKeyword(keyword);
        }
        if (flanking) builder.WithKeyword("Flanking");
        if (!attacking && subject.Prints("flying")) builder.WithKeyword("Reach");
        var partner = game.Place(player, (Permanent)DefinitionBuild.Build(builder, player));
        partner.ClearSummoningSickness();
        return partner;
    }
}
