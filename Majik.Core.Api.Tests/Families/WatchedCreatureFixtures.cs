using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Layers;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Neighbours for the printed characteristics that an event checks (CR 603.2).
/// Expected matches are specified here, independently of the installed definition.</summary>
internal static partial class WatchedCreatureFixtures
{
    internal sealed record Creature(int Power = 2, int Toughness = 3, string Mana = "",
        CardSubtype? Type = null, string? Keyword = null, CounterType? Counter = null,
        Attachment? Attachment = null, bool Token = false, bool Commander = false, bool Legendary = false,
        bool Artifact = false)
    {
        internal Permanent Place(TestGame game, Player owner, TriggeredAbilityDef? frame = null)
        {
            var name = Legendary || Commander ? $"Fixture Witness {owner.Zones.Battlefield.CardsView.Count}" : "Fixture Witness";
            var body = CardDefinition.Creature(name, Mana, Power, Toughness);
            if (Artifact) body.WithType(CardType.Artifact);
            if (Type is { } type) body.WithSubtype(type);
            if (Legendary || Commander) body.WithSupertype(CardSupertype.Legendary);
            if (Keyword is { } keyword)
            {
                if (keyword == "Toxic") body.WithAbility(new AbilityDef.Keyword(keyword) { Value = 1 });
                else body.WithKeyword(keyword);
            }
            if (frame is not null) body.WithAbility(frame);
            var result = (Permanent)DefinitionBuild.Build(body.Build(), owner);
            // A fixture token is already on the starting board, before any replacement of token creation.
            if (Token) result.MarkAsToken();
            game.Place(owner, result);
            if (Commander) game.Game.Commanders.Designate(result, owner, null);
            if (Counter is { } counter) result.Counters.Add(counter, 1);
            if (Attachment == Majik.Core.Definitions.Attachment.Equipped)
            {
                var equipment = CardDefinition.Artifact("Fixture Equipment", "").WithSubtype(CardSubtype.Equipment);
                game.Place(owner, (Permanent)DefinitionBuild.Build(equipment.Build(), owner)).AttachTo(result);
            }
            else if (Attachment == Majik.Core.Definitions.Attachment.Enchanted)
            {
                var aura = CardDefinition.Enchantment("Fixture Aura", "").WithSubtype(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
                game.Place(owner, (Permanent)DefinitionBuild.Build(aura.Build(), owner)).AttachAura(result);
            }
            return result;
        }
    }

    private sealed record Neighbours(string Words, Creature Fits, Creature Misses);

    private static IReadOnlyList<Neighbours> Examples =>
    [
        new("commander", new(Commander: true), new(Legendary: true)),
        new("white creature", new(Mana: "{W}"), new(Mana: "{U}")),
        new("with a +1/+1 counter on it", new(Counter: CounterType.PlusOnePlusOne), new(Counter: CounterType.Charge)),
        new("with a counter on it", new(Counter: CounterType.Charge), new()),
        new("with power equal to its toughness", new(Toughness: 2), new(Toughness: 3)),
        new("with flying", new(Keyword: "Flying"), new()),
        new("without flying", new(), new(Keyword: "Flying")),
        new("with deathtouch", new(Keyword: "Deathtouch"), new()),
        new("with haste", new(Keyword: "Haste"), new()),
        new("with menace", new(Keyword: "Menace"), new()),
        new("with toxic", new(Keyword: "Toxic"), new()),
        new("with skulk", new(Keyword: "Skulk"), new()),
        new("with reach", new(Keyword: "Reach"), new()),
        new("with trample", new(Keyword: "Trample"), new()),
        new("nontoken creature", new(), new(Token: true)),
        new("nontoken artifact creature", new(), new(Token: true)),
        new("non-Human creature", new(), new(Type: CardSubtype.Human)),
        new("artifact creature", new(Artifact: true), new()),
        new("modified creature", new(Counter: CounterType.Charge), new()),
        new("equipped creature", new(Attachment: Majik.Core.Definitions.Attachment.Equipped), new()),
        new("enchanted creature", new(Attachment: Majik.Core.Definitions.Attachment.Enchanted), new()),
        new("that's enchanted or equipped", new(Attachment: Majik.Core.Definitions.Attachment.Equipped), new()),
    ];

    [GeneratedRegex(@"\bwith power (\d+) or (less|greater)\b", RegexOptions.CultureInvariant)]
    private static partial Regex PowerBound();

    [GeneratedRegex(@"\b(?:a|an|another) ([A-Z][a-z]+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex CreatureKind();

    internal static IReadOnlyList<(Creature Body, bool Fits)> For(string words)
    {
        var examples = Examples.Where(row => words.Contains(row.Words, StringComparison.Ordinal)).ToArray();
        var core = new Creature();
        foreach (var example in examples) core = Combine(core, example.Fits);

        var bound = PowerBound().Match(words);
        var outside = 0;
        if (bound.Success)
        {
            var edge = int.Parse(bound.Groups[1].Value, CultureInfo.InvariantCulture);
            outside = edge + (bound.Groups[2].Value == "less" ? 1 : -1);
            core = core with { Power = edge };
        }

        var kind = CreatureKind().Match(words);
        if (kind.Success && Enum.TryParse<CardSubtype>(kind.Groups[1].Value, out var subtype))
            core = core with { Type = subtype, Token = words.Contains(" token", StringComparison.Ordinal) };

        if (PrintedBaseSize.Of(words) is { } size) return [.. size.Witnesses(core)];
        var witnesses = new List<(Creature, bool)> { (core, true) };
        if (bound.Success) witnesses.Add((core with { Power = outside }, false));
        foreach (var example in examples)
            witnesses.Add((Replace(core, example), false));
        if (core.Type is not null) witnesses.Add((core with { Type = CardSubtype.Bear }, false));
        if (core.Token) witnesses.Add((core with { Token = false }, false));
        if (words.Contains("that's enchanted or equipped", StringComparison.Ordinal))
            witnesses.Add((core with { Attachment = Majik.Core.Definitions.Attachment.Enchanted }, true));
        if (words.Contains("Mount or Vehicle", StringComparison.Ordinal))
            witnesses.Add((core with { Type = CardSubtype.Vehicle }, true));
        if (words.Contains("Insect, Leech, Slug, or Worm", StringComparison.Ordinal))
            foreach (var type in new[] { CardSubtype.Leech, CardSubtype.Slug, CardSubtype.Worm })
                witnesses.Add((core with { Type = type }, true));
        return witnesses;
    }

    private static Creature Combine(Creature body, Creature fit) => body with
    {
        Mana = fit.Mana.Length == 0 ? body.Mana : fit.Mana,
        Keyword = fit.Keyword ?? body.Keyword,
        Counter = fit.Counter ?? body.Counter,
        Attachment = fit.Attachment ?? body.Attachment,
        Toughness = fit.Toughness == 3 ? body.Toughness : fit.Toughness,
        Commander = fit.Commander || body.Commander,
        Artifact = fit.Artifact || body.Artifact,
    };

    private static Creature Replace(Creature body, Neighbours row) => body with
    {
        Mana = row.Fits.Mana == row.Misses.Mana ? body.Mana : row.Misses.Mana,
        Keyword = row.Fits.Keyword == row.Misses.Keyword ? body.Keyword : row.Misses.Keyword,
        Counter = row.Fits.Counter == row.Misses.Counter ? body.Counter : row.Misses.Counter,
        Attachment = row.Fits.Attachment == row.Misses.Attachment ? body.Attachment : row.Misses.Attachment,
        Toughness = row.Fits.Toughness == row.Misses.Toughness ? body.Toughness : row.Misses.Toughness,
        Commander = row.Fits.Commander == row.Misses.Commander ? body.Commander : row.Misses.Commander,
        Legendary = row.Misses.Legendary,
        Type = row.Fits.Type == row.Misses.Type ? body.Type : row.Misses.Type,
        Token = row.Fits.Token == row.Misses.Token ? body.Token : row.Misses.Token,
        Artifact = row.Fits.Artifact == row.Misses.Artifact ? body.Artifact : row.Misses.Artifact,
    };
}
