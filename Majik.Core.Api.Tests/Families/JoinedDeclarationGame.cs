using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static partial class JoinedDeclarationGame
{
    [GeneratedRegex(@"^Target creature gets \+(?<size>\d+)/\+(?<toughness>\d+) until end of turn\. All creatures able to block it this turn do so\.$")]
    private static partial Regex Pump();

    [GeneratedRegex(@"^(?:Put a \+1/\+1 counter on target creature you control|Target creature gets \+(?<size>\d+)/\+(?<toughness>\d+) until end of turn)\. (?:Another target creature|(?<optional>Up to one other target creature)) blocks it this turn if able\.$")]
    private static partial Regex Pair();

    internal static bool Reads(string printed) => Pump().IsMatch(printed) || Pair().IsMatch(printed);

    internal static async Task Play(string name, string printed, int seats)
    {
        var pair = Pair().Match(printed);
        await Play(name, pair, printed, seats, protectAttacker: false, blinkAttacker: false, protectBlocker: false);
        if (!pair.Success) return;
        await Play(name, pair, printed, seats, protectAttacker: true, blinkAttacker: false, protectBlocker: false);
        await Play(name, pair, printed, seats, protectAttacker: false, blinkAttacker: true, protectBlocker: false);
        await Play(name, pair, printed, seats, protectAttacker: false, blinkAttacker: false, protectBlocker: true);
        if (pair.Groups["optional"].Success)
            await Play(name, pair, printed, seats, protectAttacker: false, blinkAttacker: false, protectBlocker: false, chooseBlocker: false);
    }

    private static async Task Play(string name, Match pair, string printed, int seats,
        bool protectAttacker, bool blinkAttacker, bool protectBlocker, bool chooseBlocker = true)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var foe = game.Players[^1];
        var attacker = DeclarationWitness.Place(game, game.Alice);
        var blocker = (Permanent)game.Place(foe, "Silvercoat Lion");
        var bystander = (Permanent)game.Place(foe, "Silvercoat Lion");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        game.Script(game.Alice).QueueTargets([attacker]);
        if (pair.Success) game.Script(game.Alice).QueueTargets(chooseBlocker ? [blocker] : []);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [])));
        if (pair.Success)
        {
            var second = game.Script(game.Alice).TargetRequestsSeen[1];
            Assert.DoesNotContain(attacker, second.LegalCandidates);
            Assert.Contains(blocker, second.LegalCandidates);
        }
        if (protectAttacker) game.Services.Effects.Register(AbilityEffects.Gains(attacker, GrantedAbility.Protection("green")));
        if (protectBlocker) game.Services.Effects.Register(AbilityEffects.Gains(blocker, GrantedAbility.Protection("green")));
        if (blinkAttacker)
        {
            game.Leave(attacker, ZoneType.Exile);
            game.MoveOntoBattlefield(game.Alice, attacker);
        }
        await game.ResolveAsync();

        var appliesToAttacker = !protectAttacker && !blinkAttacker;
        var sizeMatch = pair.Success ? pair : Pump().Match(printed);
        var size = sizeMatch.Groups["size"];
        if (size.Success)
        {
            var power = int.Parse(size.ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
            var toughness = int.Parse(sizeMatch.Groups["toughness"].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal((2 + (appliesToAttacker ? power : 0), 2 + (appliesToAttacker ? toughness : 0)),
                (attacker.GetEffectivePower(), attacker.GetEffectiveToughness()));
        }
        else Assert.Equal(appliesToAttacker ? 1 : 0, attacker.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(!blinkAttacker && !protectBlocker && chooseBlocker ? 1 : 0, DeclarationWitness.Blocks(game, blocker, attacker));
        Assert.Equal(pair.Success ? 0 : 1, DeclarationWitness.Blocks(game, bystander, attacker));
    }
}
