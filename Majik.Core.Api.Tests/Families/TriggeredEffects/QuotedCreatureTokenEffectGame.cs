using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class QuotedCreatureTokenEffectGame : TriggeredEffectGame
{
    internal override string Id => "quoted-creature-token";

    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "create a 1/1 black Rat creature token with \"This token can't block.\"");

    // A remaining legacy factory does not run the definition read from its quote.
    internal static bool PlaysLine(CardEntity card, PrintedLine line) =>
        QuotedAbility.OpeningOf(line.Text) < 0 || !EmbeddedCardRepository.HasFactory(card.Name)
        || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        || new TriggeredLineFamily().Read(card, line) is not { } reading
        || TriggeredLineFamily.FrameOn(card, reading)?.Effect is not EffectDef.CreateCreatureTokens { Abilities: [QuotedAbilityDef] };

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        const string may = "you may ";
        var optional = effect.StartsWith(may, StringComparison.Ordinal);
        var evidence = QuotedTokenEvidence.Read(optional ? effect[may.Length..] : effect);
        return evidence is null ? null
            : new(trigger, "", 0, 0, [], null, 0, []) { Optional = optional, Own = this, QuotedToken = evidence };
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        words.QuotedToken!.Before = Tokens(game).ToHashSet();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var evidence = words.QuotedToken!;
        var made = Tokens(game).Where(token => !evidence.Before.Contains(token)).ToArray();
        evidence.Check(you, made, firings * evidence.Token.Count * (words.Doubler == you ? 2 : 1));
    }

    private static IEnumerable<Permanent> Tokens(TestGame game) =>
        game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>()).Where(card => card.IsToken);
}

internal sealed record QuotedTokenEvidence(TriggeredCreatureToken Token, string Quote, int Toxic)
{
    internal HashSet<Permanent> Before { get; set; } = [];

    internal static QuotedTokenEvidence? Read(string words)
    {
        if (!QuotedAbility.TrySplit(words, out var head, out _, out var quote)) return null;
        head = head.Replace(" tapped and attacking ", " ", StringComparison.Ordinal);
        var named = head.IndexOf(" named ", StringComparison.Ordinal);
        var name = named < 0 ? null : head[(named + " named ".Length)..];
        if (named >= 0) head = head[..named];
        var toxic = head.IndexOf(" with toxic ", StringComparison.Ordinal);
        var poison = 0;
        if (toxic >= 0)
        {
            if (!int.TryParse(head.AsSpan(toxic + " with toxic ".Length), out poison)) return null;
            head = head[..toxic];
        }
        return TriggeredCreatureToken.Read(head) is { } token ? new(token with { PrintedName = name }, quote, poison) : null;
    }

    internal void Check(Player you, Permanent[] made, int count)
    {
        Token.Compare(you, made, count);
        foreach (var card in made)
        {
            Assert.Equal(Toxic, CombatAbilities.GetToxic(card));
            if (Quote.StartsWith("Sacrifice ", StringComparison.Ordinal))
            {
                var mana = Assert.Single(card.Abilities.OfType<ManaAbility>());
                Assert.False(mana.TapsAsCost);
                Assert.True(mana.CostSacrificesOnlyItsSource);
                Assert.EndsWith($"Add {mana.ManaGenerated.ToBraceString()}.", Quote);
            }
            else if (Quote == "This token can't block.")
            {
                Assert.True(card.HasEffectiveKeyword(CombatAbilities.CantBlock));
            }
            else if (Quote == "This token can't be blocked.")
            {
                Assert.True(card.HasEffectiveKeyword(CombatAbilities.Unblockable));
            }
            else if (Quote == "This token can block only creatures with flying.")
            {
                Assert.True(card.HasEffectiveKeyword(CombatAbilities.CanBlockOnlyFlying));
            }
            else if (Quote.StartsWith("When", StringComparison.Ordinal))
            {
                Assert.Contains(card.Abilities.OfType<TriggeredAbility>(), ability => ability.Source == card);
            }
            else
            {
                Assert.Contains(card.Abilities.OfType<ActivatedAbility>(), ability => ability.Source == card);
            }
        }
    }
}

internal sealed partial record TriggeredWords
{
    internal QuotedTokenEvidence? QuotedToken { get; init; }
}
