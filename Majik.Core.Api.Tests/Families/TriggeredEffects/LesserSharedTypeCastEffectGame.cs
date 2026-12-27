using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LesserSharedTypeCastEffectGame : TriggeredEffectGame
{
    internal override string Id => "lesser-shared-type-cast";
    internal override (string Trigger, string Effect) Example =>
        (LesserSharedTypeCastInAGameTests.Head, LesserSharedTypeCastInAGameTests.Instruction);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect.StartsWith(LesserSharedTypeCastRow.Prefix, StringComparison.Ordinal)
        && new CreatureTokenEffectFamily().Read(new Phrase(effect[LesserSharedTypeCastRow.Prefix.Length..]),
            Grammar.Engine.Start()) is { } token
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, HandCastFallback = new(token) }
            : null;

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var moves = game.Record<CardMovedEvent>();
        var evidence = words.HandCastFallback!;
        evidence.Entrants = () => moves.Where(move => move.ToZone == ZoneType.Battlefield)
            .Select(move => move.Card).OfType<Permanent>().Where(card => card.IsToken && card.Name == evidence.Token.Named);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var evidence = words.HandCastFallback!;
        var token = evidence.Token;
        var entrants = evidence.Entrants().ToArray();
        Assert.Equal(firings * (words.Doubler == you ? 2 : 1), entrants.Length);
        Assert.All(entrants, card =>
        {
            Assert.Same(you, card.Owner);
            Assert.Equal(token.Legendary, card.HasEffectiveSupertype(CardSupertype.Legendary));
            Assert.Equal((token.Power, token.Toughness), card.PrintedPowerToughness);
            Assert.Equal(token.Colors.Order(), card.GetEffectiveColors().Order());
            Assert.Equal(token.Subtypes.Order(), card.GetEffectiveSubtypes().Order());
            Assert.Equal(token.ExtraTypes.Append(CardType.Creature).Order(), card.CardTypes.Order());
            Assert.Equal(token.Keywords.Order(), card.Abilities.OfType<KeywordAbility>().Select(ability => ability.Keyword).Order());
            if (card.Zone == ZoneType.Battlefield && token.HasteUntilEndOfTurn is not null)
                Assert.True(CombatAbilities.HasHaste(card));
        });
    }
}

internal sealed record HandCastFallbackEvidence(EffectDef.CreateCreatureTokens Token)
{
    internal Func<IEnumerable<Permanent>> Entrants { get; set; } = null!;
}

internal sealed partial record TriggeredWords
{
    internal HandCastFallbackEvidence? HandCastFallback { get; init; }
}
