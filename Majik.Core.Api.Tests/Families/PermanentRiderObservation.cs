using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Observes the fixed changes named by a printed line, independently of the effect and target readers.</summary>
internal sealed partial record PermanentRiderObservation(string Subject, bool? Tapped, int Power, int Toughness,
    string[] Keywords, CounterType? Counter, int Counters, bool ChoosesTap = false)
{
    internal bool Aims => Subject != "~";
    internal bool Opposing => Subject.Contains("opponent controls", StringComparison.Ordinal);
    internal bool OwnCreature => Subject == "target creature you control";
    internal bool TargetsCreature => OwnCreature || Subject == "target creature";

    [GeneratedRegex(@", then |\. (?:then )?| and (?=(?:it |that creature |put |tap |untap ))")]
    private static partial Regex Joins();

    [GeneratedRegex(@"^(?:(?<verb>un)?tap (?<who>.+)|put (?<number>a|an|two|three|four|five) (?<counter>[a-z +/0-9-]+) counters? on (?<who>.+)|(?<who>.+?)(?: gets (?<p>[+-]\d+)/(?<t>[+-]\d+))?(?: (?:and )?gains (?<keywords>[a-z ,]+))? until end of turn)$")]
    private static partial Regex Part();

    [GeneratedRegex(@"^(?:(?:another|up to one) )?target [a-z ,'-]+$")]
    private static partial Regex Target();

    internal static PermanentRiderObservation? Read(string text) => ReadChanges(text, requireReference: true);

    internal static PermanentRiderObservation? ReadChanges(string text, bool requireReference = false)
    {
        if (requireReference && !text.Contains(" it", StringComparison.OrdinalIgnoreCase)
            && !text.Contains(" that creature", StringComparison.OrdinalIgnoreCase)) return null;
        var pieces = Joins().Split(text.TrimEnd('.').ToLowerInvariant());
        if (requireReference && pieces.Length < 2) return null;
        var first = Part().Match(pieces[0]);
        var subject = first.Groups["who"].Value;
        if (!first.Success || !Target().IsMatch(subject) && subject is not ("~" or "this creature" or "this permanent"))
            return null;
        var (power, toughness, counters) = (0, 0, 0);
        bool? tapped = null;
        var keywords = new List<string>();
        CounterType? counter = null;
        var choosesTap = false;
        foreach (var (piece, index) in pieces.Select((piece, index) => (piece, index)))
        {
            if (index > 0 && piece == "you may tap or untap that creature")
            {
                if (tapped is not null) return null;
                tapped = true;
                choosesTap = true;
                continue;
            }
            var part = Part().Match(piece);
            if (!part.Success || index > 0 && part.Groups["who"].Value is not ("it" or "that creature")) return null;
            if (piece.StartsWith("tap ", StringComparison.Ordinal) || part.Groups["verb"].Success)
            {
                if (tapped is not null) return null;
                tapped = !part.Groups["verb"].Success;
            }
            if (part.Groups["p"].Success)
            {
                power += int.Parse(part.Groups["p"].Value, CultureInfo.InvariantCulture);
                toughness += int.Parse(part.Groups["t"].Value, CultureInfo.InvariantCulture);
            }
            if (part.Groups["keywords"].Success)
                keywords.AddRange(part.Groups["keywords"].Value.Split([", and ", ", ", " and "], StringSplitOptions.None));
            if (part.Groups["counter"].Success)
            {
                if (counter is not null) return null;
                var kind = part.Groups["counter"].Value;
                counter = new CounterType(char.ToUpperInvariant(kind[0]) + kind[1..]);
                counters = part.Groups["number"].Value switch
                {
                    "a" or "an" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5,
                    _ => throw new InvalidOperationException(),
                };
            }
        }
        return new(Target().IsMatch(subject) ? subject : "~", tapped, power, toughness, [.. keywords], counter, counters, choosesTap);
    }

    internal static int SizeChange(CounterType? counter, int count) =>
        counter == CounterType.PlusOnePlusOne ? count : counter == CounterType.MinusOneMinusOne ? -count : 0;

    internal void Prepare(Permanent permanent)
    {
        if (Tapped == false && !permanent.IsTapped) permanent.Tap();
    }

    internal Action Watch(Permanent permanent)
    {
        var (power, toughness) = (permanent.GetEffectivePower(), permanent.GetEffectiveToughness());
        var counters = Counter is null ? 0 : permanent.Counters.Count(Counter);
        return () =>
        {
            if (Tapped is { } tapped) Assert.Equal(tapped, permanent.IsTapped);
            if (Counter is not null) Assert.Equal(counters + Counters, permanent.Counters.Count(Counter));
            var size = SizeChange(Counter, Counters);
            Assert.Equal((power + Power + size, toughness + Toughness + size),
                (permanent.GetEffectivePower(), permanent.GetEffectiveToughness()));
            Assert.All(Keywords, keyword => Assert.True(permanent.HasEffectiveKeyword(keyword), keyword));
        };
    }

    /// <summary>Asserts after cleanup that only the counters are left (CR 514.2).</summary>
    internal Action WatchEnd(TestGame game, Permanent permanent)
    {
        var (power, toughness) = (permanent.GetEffectivePower(), permanent.GetEffectiveToughness());
        var had = Keywords.Select(permanent.HasEffectiveKeyword).ToArray();
        return () =>
        {
            game.Services.Effects.ExpireEndOfTurn();
            var size = SizeChange(Counter, Counters);
            Assert.Equal((power + size, toughness + size), (permanent.GetEffectivePower(), permanent.GetEffectiveToughness()));
            Assert.Equal(had, Keywords.Select(permanent.HasEffectiveKeyword));
        };
    }
}
