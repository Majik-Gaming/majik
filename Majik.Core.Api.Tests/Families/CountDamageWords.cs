using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Independent expectations from the printed amount and recipient in the counted-damage card games.</summary>
internal sealed partial record CountDamageWords(string Recipient, CountedBoostWords Count, bool Gain, bool Optional, int Multiplier)
{
    [GeneratedRegex(@"\A(?<optional>you may have )?.+? deals? (?:(?:X damage to (?<to>[^,]+?)(?<gain> and you gain X life)?, where X is|damage to (?<to>.+?) equal to) (?:(?<offset>(?:one|two|three|[1-3]) plus the number of )|the number of )(?<noun>[^.]+)|damage equal to the number of (?<noun>[^.]+?) to (?<to>[^.]+)|damage equal to (?<noun>(?:the sacrificed creature|the exiled card|that creature)\x27s power) to (?<to>[^.]+)|damage to (?<to>.+?) equal to (?<noun>the sacrificed creature\x27s power|your devotion to (?:white|blue|black|red|green)|the greatest mana value among permanents you control)|(?<multiplier>[1-9][0-9]*) damage to (?<to>[^.]+?) for each (?<each>[^.]+))\.?\z")]
    private static partial Regex Printed();

    internal static CountDamageWords? Read(string words)
    {
        var printed = Printed().Match(words);
        if (!printed.Success) return null;
        var noun = printed.Groups["each"].Success ? printed.Groups["each"].Value
            : printed.Groups["offset"].Value + printed.Groups["noun"].Value;
        return new(printed.Groups["to"].Value, new CountedBoostWords("", noun),
            printed.Groups["gain"].Success, printed.Groups["optional"].Success,
            printed.Groups["multiplier"] is { Success: true } factor
                ? int.Parse(factor.ValueSpan, System.Globalization.CultureInfo.InvariantCulture) : 1);
    }

    internal int Amount(TestGame game, Player you, Permanent? source = null) => Multiplier * Count.Count(game, you, source);

    internal bool Aims => Recipient == "any target" || Recipient.Contains("target ", StringComparison.Ordinal);

    internal object Target(TestGame game, Player you, Player foe)
    {
        if (Recipient == "any target" || Recipient.Contains("player", StringComparison.Ordinal)
            || Recipient.Contains("opponent", StringComparison.Ordinal) && !Recipient.Contains("creature", StringComparison.Ordinal))
            return foe;
        var card = game.Place(foe, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Damage Recipient", "", 1, 100).WithAbility(
                new Layers.AbilityDef.Keyword("Flying")).Build(), foe));
        if (Recipient.Contains("attacking", StringComparison.Ordinal))
        {
            card.ClearSummoningSickness();
            game.SetTurn(foe, StateMachine.StepStateType.DeclareAttackers);
            using var scope = game.Game.EnterScope();
            LiveAttack.Declare(foe, you, [card]);
        }
        return card;
    }

    internal IEnumerable<object> Recipients(TestGame game, Player you, object? target, Permanent? source = null)
    {
        if (target is not null) return [target];
        if (Recipient == "you") return [you];
        if (Recipient == "each opponent") return game.Players.Where(p => game.Game.AreOpponents(you.Id, p.Id));
        var board = game.Players.SelectMany(p => p.Zones.Battlefield.CardsView).OfType<Permanent>();
        return Recipient switch
        {
            "each creature" => board.Where(p => p.IsEffectivelyCreature()),
            "each creature with flying" => board.Where(p => p.IsEffectivelyCreature() && p.HasEffectiveKeyword("Flying")),
            "each creature and each planeswalker" => board.Where(p => p.IsEffectivelyCreature() || p.HasType(CardType.Planeswalker)),
            "each non-Giant creature" => board.Where(p => p.IsEffectivelyCreature() && !p.HasSubtype(CardSubtype.Giant)),
            "each other creature without flying and each player" => [.. board.Where(p => p != source
                && p.IsEffectivelyCreature() && !p.HasEffectiveKeyword("Flying")), .. game.Players.Where(p => p.IsInGame)],
            "each creature and planeswalker you don't control" => board.Where(p => p.Controller != you
                && (p.IsEffectivelyCreature() || p.HasType(CardType.Planeswalker))),
            // CR 102.2, 109.5: the opponents, and their planeswalkers; no creature, and no planeswalker of yours.
            "each opponent and each planeswalker they control" =>
                [.. game.Players.Where(p => game.Game.AreOpponents(you.Id, p.Id)), .. board.Where(p =>
                    p.HasType(CardType.Planeswalker) && game.Game.AreOpponents(you.Id, p.Controller!.Id))],
            _ => throw new InvalidOperationException($"No damage game knows '{Recipient}'."),
        };
    }

    internal void ArrangeGroup(TestGame game, Player you)
    {
        if (Aims || Recipient is "each opponent" or "you" or "defending player") return;
        foreach (var seat in game.Players)
        {
            if (Recipient is "each creature" or "each creature with flying" or "each creature and each planeswalker")
            {
                ArrangeSurvivors(game, seat);
                continue;
            }

            game.Place(seat, "Grizzly Bears");
            game.Place(seat, "Mountain");
            if (Recipient.Contains("planeswalker", StringComparison.Ordinal)) game.Place(seat, "Chandra Nalaar");
            else if (Recipient.Contains("without flying", StringComparison.Ordinal)) game.Place(seat, "Ornithopter");
            else game.Place(seat, (Permanent)DefinitionBuild.Build(
                CardDefinition.Creature("Fixture Giant", "", 4, 4).WithSubtype(CardSubtype.Giant).Build(), seat));
        }
    }

    // A copy resolves first (CR 608.2n), and the original still finds everything it hurt.
    private void ArrangeSurvivors(TestGame game, Player seat)
    {
        foreach (var builder in new[]
        {
            CardDefinition.Creature("Fixture Walking Witness", "", 1, 100),
            CardDefinition.Creature("Fixture Flying Witness", "", 1, 100).WithKeyword("Flying"),
        })
            game.Place(seat, DefinitionBuild.Build(builder.Build(), seat));
        if (!Recipient.Contains("planeswalker", StringComparison.Ordinal)) return;
        var walker = (Permanent)game.Place(seat,
            DefinitionBuild.Build(CardDefinition.Planeswalker("Fixture Walker Witness", "", 100).Build(), seat));
        if (walker.Counters.Count(Counters.CounterType.Loyalty) == 0) walker.Counters.Add(Counters.CounterType.Loyalty, 100);
    }

    internal static string Receipt(object recipient, int amount) => $"{recipient switch
    {
        Player seat => seat.Name,
        ICard card => $"{card.Name} ({card.InstanceId})",
        _ => throw new InvalidOperationException(),
    }}:{amount}";

    internal static string FromPacket(DamageDealtEvent hit) => Receipt((object?)hit.TargetPlayer ?? hit.TargetCard!, hit.Amount);
}
