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

/// <summary>Checks damage receipts against the printed membership and the board before the instruction. An
/// <paramref name="Amount"/> of 0 is the announced X, which the game puts in.</summary>
internal sealed partial record FixedGroupDamageWords(int Amount, string Group, DamagedPlayers Players, Affected.Each? Selection)
{
    [GeneratedRegex(@"\A.+ (?<verb>deals?) (?<amount>[1-9][0-9]*|X) damage to (?<group>each .+?)(?<players> and each (?:player|opponent))?\.?\z")]
    private static partial Regex Pattern();

    // "each opponent and each creature ... they control": the players come first, and the second number is the first.
    [GeneratedRegex(@"\A.+ (?<verb>deals?) (?<amount>[1-9][0-9]*) damage to each opponent and (?:\k<amount> damage to )?(?<group>each creature(?: and planeswalker)?) (?:they control|your opponents control)\.?\z")]
    private static partial Regex OpponentsFirst();

    /// <summary>Groups this file judges by their own words, without the engine's reader.</summary>
    private static readonly string[] ReadHere =
    [
        "each creature that player controls", "each creature defending player controls",
        "each creature without flying defending player controls", "each creature with flying your opponents control",
        "each non-Vampire creature", TargetedCombatants,
    ];

    private const string TargetedCombatants = "each attacking or blocking creature target player controls";

    /// <summary>"You may have it deal ...": the words are read after "you may have" is taken off.</summary>
    internal bool Optional { get; init; }

    /// <summary>The player "that player" or "defending player" names, from what the game saw happen.</summary>
    internal Player? Named { get; init; }

    internal bool NamesThatPlayer => Group.EndsWith("that player controls", StringComparison.Ordinal);
    internal bool NamesDefendingPlayer => Group.EndsWith("defending player controls", StringComparison.Ordinal);

    internal static FixedGroupDamageWords? Read(string words)
    {
        static int Number(Group amount) => amount.Value == "X" ? 0 : int.Parse(amount.ValueSpan, CultureInfo.InvariantCulture);
        if (OpponentsFirst().Match(words) is { Success: true } first)
            return new(Number(first.Groups["amount"]), first.Groups["group"].Value + " your opponents control",
                DamagedPlayers.Opponents, null) { Optional = first.Groups["verb"].Value == "deal" };
        if (Pattern().Match(words) is not { Success: true } read) return null;
        var (amount, optional) = (Number(read.Groups["amount"]), read.Groups["verb"].Value == "deal");
        var named = read.Groups["group"].Value + read.Groups["players"].Value;
        if (ReadHere.Contains(named)) return new(amount, named, DamagedPlayers.None, null) { Optional = optional };
        return GroupDamagePhrase.Read(named) is { } group
            ? new(amount, read.Groups["group"].Value, group.Players, group.Recipients) { Optional = optional }
            : null;
    }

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
            if (Group == "each non-Vampire creature")
                game.Place(seat, DefinitionBuild.Build(CardDefinition.Creature("Fixture Vampire", "{B}", 1, 30)
                    .WithSubtype(CardSubtype.Vampire).Build(), seat));
            if (NamedCreatureType is { } type)
                game.Place(seat, DefinitionBuild.Build(CardDefinition.Creature("Fixture Typed", "{R}", 1, 30)
                    .WithSubtype(type).Build(), seat));
        }

        if (Group is "each attacking creature without flying" or TargetedCombatants)
        {
            // The targeted player is the one these games choose, and their creatures attack.
            var foe = Group == TargetedCombatants ? InstructionGame.Opponent(game, you) : game.Players.First(seat => seat != you);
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
            "each creature and planeswalker your opponents control"
                => (creature || walker) && card.Controller is { } theirs && ContextOpponents.AreOpposed(you, theirs),
            "each creature with flying your opponents control"
                => creature && flying && card.Controller is { } flier && ContextOpponents.AreOpposed(you, flier),
            TargetedCombatants => creature && (card.IsAttacking() || card.IsBlocking()) && card.Controller == NamedSeat,
            "each creature that player controls" or "each creature defending player controls"
                => creature && card.Controller == NamedSeat,
            "each creature without flying defending player controls" => creature && !flying && card.Controller == NamedSeat,
            "each non-Vampire creature" => creature && !CurrentCharacteristics.HasSubtype(card, CardSubtype.Vampire),
            _ when NamedCreatureType is { } type => creature && CurrentCharacteristics.HasSubtype(card, type),
            _ when ExcludedColor is { } color => creature && !CurrentCharacteristics.Colors(card).Contains(color),
            _ => Selection!.Includes(card, you, source),
        };
    }

    private Player NamedSeat => Named ?? throw new InvalidOperationException($"'{Group}' names a player the game never saw.");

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
        var words = Group == TargetedCombatants ? this with { Named = InstructionGame.Opponent(game, you) } : this;
        var expected = words.Recipients(game, you, original, remembered);
        var receipts = game.Record<DamageDealtEvent>();
        return times => words.Check(receipts.Where(hit => hit.SourceCard == source && hit.DamageType == DamageType.Ability), times, expected);
    }
}
