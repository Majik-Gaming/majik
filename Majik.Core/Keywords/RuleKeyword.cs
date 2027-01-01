namespace Majik.Core.Keywords;

[Flags]
internal enum RuleKeyword
{
    None = 0,
    Daybound = 1,
    Nightbound = 2,
    StartEngines = 4,
}

internal static class RuleKeywords
{
    internal static RuleKeyword Of(string? name)
    {
        if (string.Equals(name, DayboundNightbound.DayboundKeyword, StringComparison.OrdinalIgnoreCase))
            return RuleKeyword.Daybound;
        if (string.Equals(name, DayboundNightbound.NightboundKeyword, StringComparison.OrdinalIgnoreCase))
            return RuleKeyword.Nightbound;
        return string.Equals(name, SpeedRules.Start, StringComparison.OrdinalIgnoreCase)
            ? RuleKeyword.StartEngines : RuleKeyword.None;
    }
}
