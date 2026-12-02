namespace DotNetAiCodeHygiene.Cli.Tests;

[Category("Unit")]
public sealed class ReleaseVersionTests
{
    [Test]
    public async Task ParsesStableAndPrereleaseVersionsAndRejectsNonSemVerText()
    {
        await Assert.That(ReleaseVersion.TryParse("0.13.0", out ReleaseVersion? stable)).IsTrue();
        await Assert.That(stable!.IsPrerelease).IsFalse();
        await Assert.That(ReleaseVersion.TryParse("0.13.0-preview.20261129151900+build.7", out ReleaseVersion? preview)).IsTrue();
        await Assert.That(preview!.IsPrerelease).IsTrue();
        await Assert.That(preview.ToString()).IsEqualTo("0.13.0-preview.20261129151900");
        await Assert.That(ReleaseVersion.TryParse("0.13", out _)).IsFalse();
        await Assert.That(ReleaseVersion.TryParse("0.13.0-preview.01", out _)).IsFalse();
        await Assert.That(ReleaseVersion.TryParse("0.13.0-", out _)).IsFalse();
        await Assert.That(ReleaseVersion.TryParse("", out _)).IsFalse();
    }

    [Test]
    public async Task OrdersPrereleasesBelowTheirStableReleaseUsingSemVerPrecedence()
    {
        await Assert.That(Compare("0.13.0-preview.2", "0.13.0-preview.10")).IsLessThan(0);
        await Assert.That(Compare("0.13.0-preview.9", "0.13.0-preview.10")).IsLessThan(0);
        await Assert.That(Compare("0.13.0-preview.0", "0.13.0")).IsLessThan(0);
        await Assert.That(Compare("0.13.0-preview.0", "0.12.0")).IsGreaterThan(0);
        await Assert.That(Compare("0.13.0", "0.13.0")).IsEqualTo(0);
        await Assert.That(Compare("0.13.0-alpha", "0.13.0-alpha.1")).IsLessThan(0);
        await Assert.That(Compare("0.13.0-alpha.1", "0.13.0-beta")).IsLessThan(0);
    }

    [Test]
    public async Task PreviewInstallationNeverProposesAutomaticReplacement()
    {
        ReleaseVersion current = Parse("0.13.0-preview.0");

        await Assert.That(ReleaseUpdatePolicy.Decide(current, Parse("0.13.0"))).IsEqualTo(
            ReleaseUpdateDecision.PreviewInstallation
        );

        await Assert.That(ReleaseUpdatePolicy.Decide(current, Parse("0.14.0"))).IsEqualTo(
            ReleaseUpdateDecision.PreviewInstallation
        );
    }

    [Test]
    public async Task StableInstallationOnlyUpdatesToNewerStableAndNeverDowngrades()
    {
        ReleaseVersion current = Parse("0.12.0");

        await Assert.That(ReleaseUpdatePolicy.Decide(current, Parse("0.13.0"))).IsEqualTo(
            ReleaseUpdateDecision.StableUpdateAvailable
        );

        await Assert.That(ReleaseUpdatePolicy.Decide(current, Parse("0.12.0"))).IsEqualTo(ReleaseUpdateDecision.Current);

        await Assert.That(ReleaseUpdatePolicy.Decide(Parse("0.13.0"), Parse("0.12.0"))).IsEqualTo(
            ReleaseUpdateDecision.NewerThanConfiguredStable
        );

        await Assert.That(ReleaseUpdatePolicy.Decide(Parse("0.13.0"), Parse("0.13.0"))).IsEqualTo(
            ReleaseUpdateDecision.Current
        );
    }

    [Test]
    public async Task PrereleaseDiscoveryResultIsNeverAStableUpdate()
=> await Assert.That(ReleaseUpdatePolicy.Decide(Parse("0.12.0"), Parse("0.13.0-preview.20261129151900"))).IsEqualTo(
    ReleaseUpdateDecision.PrereleaseCandidateIgnored
);

    private static ReleaseVersion Parse(string text)
    {
        if (!ReleaseVersion.TryParse(text, out ReleaseVersion? version))
        {
            throw new InvalidOperationException($"Test fixture '{text}' is not a SemVer release version.");
        }

        return version;
    }

    private static int Compare(string left, string right) => Parse(left).CompareTo(Parse(right));
}
