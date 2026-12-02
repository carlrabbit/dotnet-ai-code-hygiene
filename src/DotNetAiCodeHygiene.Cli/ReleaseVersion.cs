using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DotNetAiCodeHygiene.Cli;

/// <summary>A SemVer 2.0 release version whose precedence follows NuGet/SemVer rules; build metadata is ignored.</summary>
internal sealed partial class ReleaseVersion : IComparable<ReleaseVersion>, IEquatable<ReleaseVersion>
{
    private static readonly Regex Pattern = SemVerPattern();
    private readonly int major;
    private readonly int minor;
    private readonly int patch;
    private readonly string[] prerelease;

    private ReleaseVersion(
        int major,
        int minor,
        int patch,
        string[] prerelease
    )
    {
        this.major = major;
        this.minor = minor;
        this.patch = patch;
        this.prerelease = prerelease;
    }

    /// <summary>Gets a value indicating whether this version carries a prerelease identifier.</summary>
    public bool IsPrerelease => prerelease.Length > 0;

    /// <summary>Parses a SemVer 2.0 string such as <c>0.13.0</c> or <c>0.13.0-preview.20261129151900</c>.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out ReleaseVersion? version)
    {
        version = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        Match match = Pattern.Match(text.Trim());

        if (!match.Success)
        {
            return false;
        }

        string[] identifiers = match.Groups["pre"].Success ? match.Groups["pre"].Value.Split('.') : [];

        version = new ReleaseVersion(
            int.Parse(match.Groups["major"].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["minor"].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["patch"].Value, CultureInfo.InvariantCulture),
            identifiers
        );

        return true;
    }

    /// <inheritdoc />
    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        int core = major.CompareTo(other.major);

        if (core == 0)
        {
            core = minor.CompareTo(other.minor);
        }

        if (core == 0)
        {
            core = patch.CompareTo(other.patch);
        }

        if (core != 0)
        {
            return core;
        }

        if (!IsPrerelease && !other.IsPrerelease)
        {
            return 0;
        }

        if (!IsPrerelease)
        {
            return 1;
        }

        if (!other.IsPrerelease)
        {
            return -1;
        }

        return ComparePrerelease(prerelease, other.prerelease);
    }

    /// <inheritdoc />
    public bool Equals(ReleaseVersion? other) => other is not null && CompareTo(other) == 0;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ReleaseVersion other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(major, minor, patch, string.Join('.', prerelease));

    /// <inheritdoc />
    public override string ToString()
    {
        string core = $"{major}.{minor}.{patch}";

        return IsPrerelease ? core + "-" + string.Join('.', prerelease) : core;
    }

    private static int ComparePrerelease(string[] left, string[] right)
    {
        for (int index = 0; index < Math.Min(left.Length, right.Length); index++)
        {
            bool leftNumeric = left[index].All(char.IsAsciiDigit);
            bool rightNumeric = right[index].All(char.IsAsciiDigit);
            int comparison;

            comparison = leftNumeric && rightNumeric
                ? ParseNumber(left[index]).CompareTo(ParseNumber(right[index]))
                : leftNumeric != rightNumeric
                    ? leftNumeric
                        ? -1
                        : 1
                    : string.CompareOrdinal(left[index], right[index]);

            if (comparison != 0)
            {
                return Math.Sign(comparison);
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    private static System.Numerics.BigInteger ParseNumber(string digits) =>
        System.Numerics.BigInteger.Parse(digits, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(?<major>0|[1-9][0-9]*)\.(?<minor>0|[1-9][0-9]*)\.(?<patch>0|[1-9][0-9]*)(?:-(?<pre>(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex SemVerPattern();
}

/// <summary>The outcome of comparing the running tool with the newest stable package visible to discovery.</summary>
internal enum ReleaseUpdateDecision
{
    /// <summary>The installed release is the newest visible stable release.</summary>
    Current,

    /// <summary>A newer stable release is visible and may be installed by the explicit update path.</summary>
    StableUpdateAvailable,

    /// <summary>The installed stable release is newer than the newest visible stable package; no downgrade is attempted.</summary>
    NewerThanConfiguredStable,

    /// <summary>The running prerelease never replaces itself automatically; updates require an explicit operator command.</summary>
    PreviewInstallation,

    /// <summary>Discovery produced a prerelease candidate, which is never a stable update.</summary>
    PrereleaseCandidateIgnored,
}

/// <summary>Stable-channel policy for automatic release discovery.</summary>
internal static class ReleaseUpdatePolicy
{
    /// <summary>Decides whether discovery may proceed from the running version and the staged candidate.</summary>
    public static ReleaseUpdateDecision Decide(ReleaseVersion current, ReleaseVersion? candidate)
    {
        if (current.IsPrerelease)
        {
            return ReleaseUpdateDecision.PreviewInstallation;
        }

        if (candidate is null)
        {
            throw new ArgumentNullException(nameof(candidate));
        }

        if (candidate.IsPrerelease)
        {
            return ReleaseUpdateDecision.PrereleaseCandidateIgnored;
        }

        int comparison = candidate.CompareTo(current);

        return comparison > 0
            ? ReleaseUpdateDecision.StableUpdateAvailable
            : comparison < 0
                ? ReleaseUpdateDecision.NewerThanConfiguredStable
                : ReleaseUpdateDecision.Current;
    }
}
