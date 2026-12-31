using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Checks damage receipts against the printed membership and the board before the instruction.</summary>
internal sealed partial record FixedGroupDamageWords(int Amount, string Group, DamagedPlayers Players, Affected.Each Selection)
{
    [GeneratedRegex(@"\A.+ deals (?<amount>[1-9][0-9]*) damage to (?<group>each .+?)(?<players> and each (?:player|opponent))?\.?\z")]
    private static partial Regex Pattern();

    internal static FixedGroupDamageWords? Read(string words) =>
        Pattern().Match(words) is { Success: true } read
            && GroupDamagePhrase.Read(read.Groups["group"].Value + read.Groups["players"].Value) is { } group
            ? new(int.Parse(read.Groups["amount"].ValueSpan, CultureInfo.InvariantCulture),
                read.Groups["group"].Value, group.Players, group.Recipients)
            : null;

    private CardSubtype? NamedCreatureType => Group.Split(' ') is ["each", var word, "creature"]
        && Enum.TryParse<CardSubtype>(word, out var type) ? type : null;

    private ManaColor? ExcludedColor => Group.Split(' ') is ["each", var word, "creature"]
        && word.StartsWith("non", StringComparison.Ordinal)
        && Enum.TryParse<ManaColor>(word[3..], ignoreCase: true, out var color) ? color : null;

    internal void Arrange(TestGame game, Player you, bool onlyFlyers = false)
    {
        foreach (var seat in game.Players)
        {
            var card = CardDefinition.Creature("Fixture Flyer", "{W}{U}", 1, 30).WithKeyword("Flying");
            game.Place(seat, DefinitionBuild.Build(card.Build(), seat));
            game.Place(seat, DefinitionBuild.Build(CardDefinition.Creature("Fixture Ground", "{R}", 1, 30).Build(), seat));
            if (onlyFlyers) continue;
            var tapped = (Permanent)game.Place(seat,
                DefinitionBuild.Build(CardDefinition.Creature("Fixture Tapped", "{W}", 1, 30).Build(), seat));
            tapped.Tap();
            if (Group.Contains("planeswalker", StringComparison.Ordinal))
            {
                var walker = (Permanent)game.Place(seat,
                    DefinitionBuild.Build(CardDefinition.Planeswalker("Fixture Walker", "", 20).Build(), seat));
                if (walker.Counters.Count(CounterType.Loyalty) == 0)
                    walker.Counters.Add(CounterType.Loyalty, 20);
            }
            if (Group == "each nonlegendary creature")
                game.Place(seat, DefinitionBuild.Build(CardDefinition.Creature("Fixture Legend", "", 1, 30)
                    .WithSupertype(CardSupertype.Legendary).Build(), seat));
            if (NamedCreatureType is { } type)
                game.Place(seat, DefinitionBuild.Build(CardDefinition.Creature("Fixture Typed", "{R}", 1, 30)
                    .WithSubtype(type).Build(), seat));
        }

        if (Group == "each attacking creature without flying")
        {
            var foe = game.Players.First(seat => seat != you);
            var attackers = foe.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => card.Name is "Fixture Ground" or "Fixture Flyer").ToArray();
            game.SetTurn(foe, StateMachine.StepStateType.DeclareBlockers);
            LiveAttack.Declare(foe, you, attackers);
        }
    }

    internal object[] Recipients(TestGame game, Player you, Permanent? source, DamageSourceInfo? remembered = null)
    {
        var result = new List<object>();
        foreach (var seat in game.Players)
        {
            if ((Players == DamagedPlayers.Each || Players == DamagedPlayers.Opponents && ContextOpponents.AreOpposed(you, seat))
                && !seat.HasLost && !Protection.IsProtectedFrom(seat, remembered ?? (object?)source))
                result.Add(seat);
            foreach (var permanent in seat.Zones.Battlefield.CardsView.OfType<Permanent>())
                if (permanent.IsPresentOnBattlefield && Includes(permanent, you, source)
                    && !Protection.IsProtectedFrom(permanent, remembered ?? (object?)source))
                    result.Add(permanent);
        }
        return [.. result];
    }

    private bool Includes(Permanent card, Player you, Permanent? source)
    {
        var creature = card.IsEffectivelyCreature();
        var flying = card.HasEffectiveKeyword("Flying");
        var walker = CurrentCharacteristics.HasType(card, CardType.Planeswalker);
        return Group switch
        {
            "each creature" => creature,
            "each other creature" => creature && card != source,
            "each creature with flying" => creature && flying,
            "each creature without flying" => creature && !flying,
            "each other creature without flying" => creature && !flying && card != source,
            "each other creature you control" => creature && card != source && card.Controller == you,
            "each creature your opponents control" => creature && card.Controller is { } controller && ContextOpponents.AreOpposed(you, controller),
            "each tapped creature" => creature && card.IsTapped,
            "each untapped creature" => creature && !card.IsTapped,
            "each creature and each planeswalker" => creature || walker,
            "each planeswalker" => walker,
            "each nonlegendary creature" => creature && !CurrentCharacteristics.HasSupertype(card, CardSupertype.Legendary),
            "each attacking creature without flying" => creature && !flying && card.IsAttacking(),
            "each white and/or blue creature" => creature && CurrentCharacteristics.Colors(card).Overlaps([ManaColor.White, ManaColor.Blue]),
            "each creature except for creatures you control with flying" => creature && (!flying || card.Controller != you),
            _ when NamedCreatureType is { } type => creature && CurrentCharacteristics.HasSubtype(card, type),
            _ when ExcludedColor is { } color => creature && !CurrentCharacteristics.Colors(card).Contains(color),
            _ => Selection.Includes(card, you, source),
        };
    }

    internal void Check(IEnumerable<DamageDealtEvent> hits, int times, object[] recipients)
    {
        var dealt = hits.ToArray();
        Assert.Equal(times * recipients.Length, dealt.Length);
        Assert.All(dealt, hit => Assert.Equal(Amount, hit.Amount));
        foreach (var recipient in recipients)
            Assert.Equal(times, dealt.Count(hit => ReferenceEquals((object?)hit.TargetPlayer ?? hit.TargetCard, recipient)));
    }

    internal Action<int> Watch(TestGame game, Player you, Permanent source, DamageSourceInfo? remembered = null)
    {
        var original = remembered?.Object is { } exact && source.Ref != exact ? null : source;
        var expected = Recipients(game, you, original, remembered);
        var receipts = game.Record<DamageDealtEvent>();
        return times => Check(receipts.Where(hit => hit.SourceCard == source && hit.DamageType == DamageType.Ability), times, expected);
    }
}
