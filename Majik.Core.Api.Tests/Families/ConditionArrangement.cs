using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Arranges the board, hand, graveyard and turn facts for printed conditions used by the proof games.</summary>
internal static class ConditionArrangement
{
    private sealed record Wanted(List<CardType> Types, List<CardSubtype> Subtypes, List<CardSupertype> Supertypes, List<string> Colors)
    {
        public bool OpposingController { get; set; }
        public ObjectFilter.WithCounters? Counters { get; set; }
        public int Power { get; set; } = 1;
        public int Toughness { get; set; } = 1;
        public string? Keyword { get; set; }
    }

    internal static ConditionDef? PrintedCondition(string line, Permanent source)
    {
        var start = line.IndexOf(". " + ActivationRestrictionText.Prefix, StringComparison.Ordinal);
        return start < 0 ? null : ActivationRestrictionText.Read(line[(start + 2 + ActivationRestrictionText.Prefix.Length)..^1],
            EmbeddedCardRepository.Shared.GetByName(source.Name))?.If;
    }

    internal static Action Deny(TestGame game, Player player, Permanent bearer, ObjectFilter filter)
    {
        switch (filter)
        {
            case ObjectFilter.Or { A: ObjectFilter.PlayerCount
                { Condition: { Who: ConditionDef.CountSubject.You, Measure: ConditionDef.CountMeasure.Hand,
                    Comparison: ConditionDef.CountComparison.None } },
                B: ObjectFilter.PlayerCount
                { Condition: { Who: ConditionDef.CountSubject.You, Measure: ConditionDef.CountMeasure.Hand,
                    Comparison: ConditionDef.CountComparison.Exactly, Count: var count } } }:
                return SetHand(game, player, count + 1);
            case ObjectFilter.PlayerCount { Condition: { Who: ConditionDef.CountSubject.You,
                Measure: ConditionDef.CountMeasure.Hand } } count:
                return SetHand(game, player, count.Condition.Comparison == ConditionDef.CountComparison.AtLeast
                    ? count.Condition.Count - 1 : count.Condition.Count + 1);
            case ObjectFilter.Not { A: ObjectFilter.YouControlOne one }:
                return Leaving(game, [Make(game, player, one.Matching)]);
            case ObjectFilter.Not(ObjectFilter.AnyOnTheBattlefield(
                ObjectFilter.And(ObjectFilter.ControlledByAnOpponent, var noun))):
                return Leaving(game, [Make(game, Opponent(game, player), noun)]);
            default:
                throw new NotSupportedException($"No arrangement to deny {filter} on {bearer.Name}.");
        }
    }

    internal static async Task RefusesActivation(TestGame game, Player player, Permanent source, ActivatedAbility ability, string line)
    {
        var payment = (player.ManaPool.Total, player.LifeTotal);
        var hand = player.Zones.Hand.GetCards().ToArray();
        var board = player.Zones.Battlefield.GetCards().OfType<Permanent>().Select(p => (p, p.IsTapped)).ToArray();
        var stack = game.Services.Stack.GetAll().ToArray();
        var state = (source.Zone, source.IsTapped);
        (await game.ActivateAsync(player, ability)).Should().BeFalse($"{line}: the printed condition is false (CR 602.5b)");
        (player.ManaPool.Total, player.LifeTotal).Should().Be(payment);
        player.Zones.Hand.GetCards().Should().Equal(hand);
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Select(p => (p, p.IsTapped)).Should().Equal(board);
        game.Services.Stack.GetAll().Should().Equal(stack);
        (source.Zone, source.IsTapped).Should().Be(state);
    }

    /// <summary>Makes the condition true for <paramref name="player"/> about <paramref name="bearer"/>,
    /// and returns an action that can make it false again.</summary>
    public static Action Satisfy(TestGame game, Player player, Permanent bearer, ObjectFilter filter)
    {
        if (StaticSourceConditionGame.Satisfy(game, bearer, filter) is { } restore) return restore;
        switch (filter)
        {
            case ObjectFilter.Or either:
                return Satisfy(game, player, bearer, either.A);
            case ObjectFilter.And both:
                var undoLeft = Satisfy(game, player, bearer, both.A);
                var undoRight = Satisfy(game, player, bearer, both.B);
                return () => { undoRight(); undoLeft(); };
            case ObjectFilter.GraveyardQuantity count:
                return GraveyardCountArrangement.Enable(game, player, count.Condition);
            case ObjectFilter.YouControlOne { Matching: ObjectFilter.And { A: ObjectFilter.IsCommander, B: ObjectFilter.OwnedByTheController } }:
                return Commander(game, player);
            case ObjectFilter.YouControlOne { Matching: ObjectFilter.And { A: ObjectFilter.IsCommander } }:
                return Commander(game, player);
            case ObjectFilter.NonlandEntriesForYou entries:
                // CR 400.7: real entries. An entry cannot be taken back, so only the next turn makes it false again.
                for (var i = 0; i < entries.AtLeast; i++) game.Enter(player, Build(player, new([], [], [], []), token: false));
                return () =>
                {
                    using var scope = game.Game.EnterScope();
                    game.Services.TurnState.Reset();
                };
            case ObjectFilter.TurnCountAtLeast count:
                return TurnFact(game, player, count);
            case ObjectFilter.AnyOpponentWith opponent:
                return Satisfy(game, Opponent(game, player), bearer, opponent.Condition);
            case ObjectFilter.AnyOnTheBattlefield(ObjectFilter.And(ObjectFilter.ControlledByAnOpponent, var noun)):
                return Leaving(game, [Make(game, Opponent(game, player), noun)]);
            case ObjectFilter.Not(ObjectFilter.AnyOnTheBattlefield(
                ObjectFilter.And(ObjectFilter.ControlledByAnOpponent, var noun))):
                return RemoveMatches(game, Opponent(game, player), bearer, noun);
            case ObjectFilter.YouControlTotalPowerAtLeast total:
                return Leaving(game, [Make(game, player, new ObjectFilter.PowerCompared(total.AtLeast, AtLeast: true))]);
            case ObjectFilter.YouControlSeveral { Matching: ObjectFilter.HasCardSupertype { Supertype: CardSupertype.Snow } } snow:
                return Leaving(game, Enumerable.Range(0, snow.Count).Select(_ => Make(game, player, snow.Matching)).ToArray());
            case ObjectFilter.Not { A: ObjectFilter.YouControlOne one }:
                return RemoveMatches(game, player, bearer, one.Matching);
            case ObjectFilter.PlayerCount { Condition: { Who: ConditionDef.CountSubject.You,
                Measure: ConditionDef.CountMeasure.Hand } } hand:
                return SetHand(game, player, hand.Condition.Count);
            case ObjectFilter.YouControlOne { Matching: ObjectFilter.IsTransformed }:
                var transformed = (Permanent)game.Place(player, "Delver of Secrets");
                using (game.Game.EnterScope()) transformed.MdfcState!.Transform();
                return Leaving(game, [transformed]);
            case ObjectFilter.YouControlOne one:
                return Leaving(game, [Make(game, player, one.Matching)]);
            case ObjectFilter.YouControlSeveral several:
                // CR 109.5, 611.3a: a source of the required type counts toward its controller's
                // threshold. Put exactly enough beside it so that removing one turns the bonus off.
                var includesSource = several.Matching is ObjectFilter.HasCardType type
                    && bearer.Controller == player && bearer.HasType(type.Type);
                var needed = several.Count - (includesSource ? 1 : 0);
                return Leaving(game, [.. Enumerable.Range(0, needed).Select(_ => Make(game, player, several.Matching))]);
            case ObjectFilter.IsModified:
                using (game.Game.EnterScope()) bearer.Counters.Add(CounterType.Charge, 1);
                return () =>
                {
                    using var scope = game.Game.EnterScope();
                    bearer.Counters.Remove(CounterType.Charge, 1);
                };
            case ObjectFilter.WithAttached worn:
                var attachments = Enumerable.Range(0, worn.AtLeast).Select(_ => Make(game, player, worn.Attachment)).ToArray();
                using (game.Game.EnterScope())
                    foreach (var attachment in attachments) attachment.AttachTo(bearer);
                return () =>
                {
                    foreach (var attachment in attachments) game.Leave(attachment, ZoneType.Exile);
                };
            case ObjectFilter.WithCounters { Kind: { } kind } counters:
                var added = counters.AtLeast - bearer.Counters.Count(kind);
                using (game.Game.EnterScope()) bearer.Counters.Add(kind, added);
                return () =>
                {
                    using var scope = game.Game.EnterScope();
                    bearer.Counters.Remove(kind, added);
                };
            default:
                throw new NotSupportedException($"No arrangement for {filter}.");
        }
    }

    private static Player Opponent(TestGame game, Player player) =>
        game.Players.First(p => p.IsInGame && ContextOpponents.AreOpposed(player, p));

    private static Action RemoveMatches(TestGame game, Player player, Permanent bearer, ObjectFilter noun)
    {
        var parked = player.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(p => LiveDefinition.Picks(Selector.Permanents(noun),
                new LiveScope(bearer, player, game.Services.Effects), p)).ToArray();
        foreach (var permanent in parked) game.Leave(permanent, ZoneType.Exile);
        return () =>
        {
            using var scope = game.Game.EnterScope();
            foreach (var permanent in parked)
                game.Services.Zones.MoveCard(permanent, ZoneType.Exile, ZoneType.Battlefield, player);
        };
    }

    private static Action TurnFact(TestGame game, Player player, ObjectFilter.TurnCountAtLeast count)
    {
        using var scope = game.Game.EnterScope();
        var turn = game.Services.TurnState;
        for (var n = count.Count.For(player); n < count.Minimum; n++)
        {
            switch (count.Count.Fact)
            {
                case QuantityDef.TurnFact.CreatureDeaths:
                    var creature = Make(game, player, ObjectFilter.Is(CardType.Creature));
                    game.Leave(creature, ZoneType.Graveyard);
                    break;
                case QuantityDef.TurnFact.SpellsCast:
                case QuantityDef.TurnFact.NoncreatureSpellsCast:
                case QuantityDef.TurnFact.InstantOrSorcerySpellsCast:
                    // Use the same turn record as a completed cast (CR 601.2i). No separate spell is left on the stack.
                    turn.RecordSpellCast(player, new HashSet<Core.ValueObjects.ManaColor>(),
                        isNoncreatureSpell: count.Count.Fact != QuantityDef.TurnFact.SpellsCast,
                        isInstantOrSorcery: count.Count.Fact == QuantityDef.TurnFact.InstantOrSorcerySpellsCast);
                    break;
                case QuantityDef.TurnFact.OpponentLifeLost:
                    // CR 119.3: a real loss of life, by an opponent of the player the condition asks about.
                    game.Players.First(p => p.IsInGame && ContextOpponents.AreOpposed(player, p)).LoseLife(1);
                    break;
                default:
                    throw new NotSupportedException($"No turn arrangement for {count}.");
            }
        }
        return () =>
        {
            using var resetScope = game.Game.EnterScope();
            turn.Reset();
            if (count.Count.Fact == QuantityDef.TurnFact.OpponentLifeLost)
                foreach (var seated in game.Players) seated.ResetTurnTrackers();
        };
    }

    internal static Action SetHand(TestGame game, Player player, int count)
    {
        var parked = player.Zones.Hand.GetCards().OfType<Card>().Skip(count).ToArray();
        var made = new List<Card>();
        using (game.Game.EnterScope())
        {
            foreach (var card in parked)
                game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile);
            while (player.Zones.Hand.Count < count)
                made.Add(game.Place(player, "Island", ZoneType.Hand));
        }
        return () =>
        {
            using var scope = game.Game.EnterScope();
            foreach (var card in made)
                game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile);
            foreach (var card in parked)
                game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Hand);
        };
    }

    // CR 903.3: your commander, from the command zone or wherever an earlier undo left it. The game has to be a Commander one.
    private static Action Commander(TestGame game, Player player)
    {
        var commander = game.CommandersOf(player)[0];
        if (commander.Zone == ZoneType.Command) game.Place(player, commander);
        else
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(commander, commander.Zone, ZoneType.Battlefield, player);
        }

        return () =>
        {
            // CR 903.9a: it stays in exile.
            game.Script(player).QueueYesNo(false);
            game.Leave(commander, ZoneType.Exile);
        };
    }

    // Removing a battlefield enabler must not satisfy a second static condition in the graveyard (CR 611.3a).
    private static Action Leaving(TestGame game, Permanent[] made) => () => game.Leave(made[0], ZoneType.Exile);

    internal static Permanent Make(TestGame game, Player player, ObjectFilter filter)
    {
        var wanted = new Wanted([], [], [], []);
        var token = Collect(filter, wanted);
        var controller = wanted.OpposingController
            ? game.Players.First(p => p.IsInGame && ContextOpponents.AreOpposed(player, p))
            : player;
        var enabler = game.Place(controller, Build(controller, wanted, token));
        if (wanted.Counters is { } counters)
            using (game.Game.EnterScope())
                enabler.Counters.Add(counters.Kind ?? CounterType.Charge, counters.AtLeast);
        return enabler;
    }

    private static Permanent Build(Player player, Wanted wanted, bool token)
    {
        var name = $"Fixture Enabler {Guid.NewGuid():N}";
        var cost = wanted.Colors.Count == 0 ? "{1}" : string.Concat(wanted.Colors.Select(c => "{" + c + "}"));
        var builder = wanted.Types.Contains(CardType.Land) || wanted.Subtypes.Any(LandSubtypes.All.Contains) ? CardDefinition.Land(name)
            : wanted.Types.Contains(CardType.Planeswalker) || wanted.Subtypes.Any(SubtypeClasses.Planeswalkers.Contains)
                ? CardDefinition.Planeswalker(name, cost, 3)
            : wanted.Types.Contains(CardType.Creature) ? CardDefinition.Creature(name, cost, wanted.Power, wanted.Toughness)
            : wanted.Subtypes.Any(ArtifactSubtypes.All.Contains) ? CardDefinition.Artifact(name, cost)
            : wanted.Subtypes.Any(SubtypeClasses.Enchantments.Contains) || wanted.Types.Contains(CardType.Enchantment)
                ? CardDefinition.Enchantment(name, cost)
            : wanted.Types.Contains(CardType.Artifact) ? CardDefinition.Artifact(name, cost)
            : CardDefinition.Creature(name, cost, wanted.Power, wanted.Toughness);
        if (wanted.Types.Contains(CardType.Creature) && wanted.Types.Contains(CardType.Artifact))
            builder.WithType(CardType.Artifact);
        if (wanted.Keyword is { } keyword) builder.WithKeyword(keyword);
        foreach (var subtype in wanted.Subtypes) builder.WithSubtype(subtype);
        foreach (var supertype in wanted.Supertypes) builder.WithSupertype(supertype);
        // An Aura with no enchant ability may be attached to nothing (CR 704.5m).
        if (wanted.Subtypes.Contains(CardSubtype.Aura)) builder.WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
        var card = (Permanent)DefinitionBuild.Build(builder.Build(), player);
        if (token) card.IsToken = true;
        return card;
    }

    private static bool Collect(ObjectFilter filter, Wanted wanted)
    {
        switch (filter)
        {
            case ObjectFilter.And both:
                var first = Collect(both.A, wanted);
                return Collect(both.B, wanted) || first;
            case ObjectFilter.Or either:
                return Collect(either.A, wanted);
            case ObjectFilter.HasCardType type:
                wanted.Types.Add(type.Type);
                return false;
            case ObjectFilter.HasCardSubtype subtype:
                wanted.Subtypes.Add(subtype.Subtype);
                return false;
            case ObjectFilter.HasCardSupertype supertype:
                wanted.Supertypes.Add(supertype.Supertype);
                return false;
            case ObjectFilter.HasColor color:
                wanted.Colors.Add(color.Color switch
                {
                    Core.ValueObjects.ManaColor.White => "W",
                    Core.ValueObjects.ManaColor.Blue => "U",
                    Core.ValueObjects.ManaColor.Black => "B",
                    Core.ValueObjects.ManaColor.Red => "R",
                    _ => "G",
                });
                return false;
            case ObjectFilter.Not negated when negated == TargetPhraseFamily.Colorless:
            case ObjectFilter.Not(ObjectFilter.IsAToken or ObjectFilter.HasCardSupertype or ObjectFilter.IsTappedNow):
            case ObjectFilter.NotTheSource or ObjectFilter.AnyObject or ObjectFilter.ControlledByYou or ObjectFilter.IsAttackingNow:
                return false;
            case ObjectFilter.ColorsCounted { Several: true }:
                wanted.Colors.AddRange(["W", "U"]);
                return false;
            case ObjectFilter.ControlledByAnOpponent:
                wanted.OpposingController = true;
                return false;
            case ObjectFilter.IsAToken:
                return true;
            case ObjectFilter.PowerCompared power:
                wanted.Power = power.Value;
                return false;
            case ObjectFilter.ToughnessCompared toughness:
                wanted.Toughness = toughness.Value;
                return false;
            case ObjectFilter.WithKeyword keyword:
                wanted.Keyword = keyword.Keyword;
                return false;
            case ObjectFilter.WithCounters counters:
                wanted.Counters = counters;
                return false;
            default:
                throw new NotSupportedException($"No arrangement for {filter}.");
        }
    }
}
