namespace DotNetAiCodeHygiene.Core.Tests;

[Category("Unit")]
public sealed class M0005EvidenceTests
{
    [Test]
    public async Task EC01MissingAndFutureProfileStatesGiveSafeGuidanceWithoutMutation()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-m0005-state-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            bool missingRejected = false;

            try
            {
                new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).RequireCurrent();
            }
            catch (ProductException e)
            {
                missingRejected = e.Message.Contains("bootstrap", StringComparison.OrdinalIgnoreCase);
            }

            await Assert.That(missingRejected).IsTrue();
            _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();

            string marker = Path.Combine(repo, ".hygiene", "profile.json");
            string future = "{\n  \"schemaVersion\": 1,\n  \"profile\": \"dotnet-11\",\n  \"version\": 4\n}\n";

            await File.WriteAllTextAsync(marker, future);

            bool futureRejected = false;

            try
            {
                new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Update();
            }
            catch (ProductException e)
            {
                futureRejected = e.Message.Contains("Unsupported", StringComparison.OrdinalIgnoreCase);
            }

            await Assert.That(futureRejected).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(marker)).IsEqualTo(future);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task CurrentProfileOnlyRejectsHistoricalStateWithoutMutation()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            string marker = Path.Combine(repo, ".hygiene", "profile.json");
            string config = Path.Combine(repo, ".hygiene", "config.json");

            await File.WriteAllTextAsync(
                config,
                "{\n  \"schemaVersion\": 1,\n  \"disabledRules\": [\"docs.summary.quality.review\"],\n  \"userData\": \"preserve\"\n}\n"
            );
            await File.WriteAllTextAsync(
                marker,
                "{\n  \"schemaVersion\": 1,\n  \"profile\": \"dotnet-11\",\n  \"version\": 2\n}\n"
            );

            string historical = Snapshot(repo);

            string? updateMessage = null, bootstrapMessage = null;

            try
            {
                _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Update();
            }
            catch (ProductException e)
            {
                updateMessage = e.Message;
            }
            try
            {
                _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();
            }
            catch (ProductException e)
            {
                bootstrapMessage = e.Message;
            }

            await Assert.That(updateMessage).Contains("Unsupported hygiene profile");
            await Assert.That(bootstrapMessage).Contains("Unsupported hygiene profile");
            await Assert.That(Snapshot(repo)).IsEqualTo(historical);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task CurrentProfileRejectsRetiredRuleToggleWithoutMutationAndPreservesSemanticToggles()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            string config = Path.Combine(repo, ".hygiene", "config.json");

            await File.WriteAllTextAsync(
                config,
                "{\n  \"schemaVersion\": 1,\n  \"disabledRules\": [\"style.braces.required\"],\n  \"userData\": \"preserve\"\n}\n"
            );

            string beforeRetired = Snapshot(repo);

            string? message = null;

            try
            {
                _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Update();
            }
            catch (ProductException e)
            {
                message = e.Message;
            }

            await Assert.That(message).Contains("style.braces.required");
            await Assert.That(Snapshot(repo)).IsEqualTo(beforeRetired);

            await File.WriteAllTextAsync(
                config,
                "{\n  \"schemaVersion\": 1,\n  \"disabledRules\": [\"docs.summary.quality.review\"],\n  \"userData\": \"preserve\"\n}\n"
            );
            _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Update();

            string retained = await File.ReadAllTextAsync(config);

            await Assert.That(retained).Contains("docs.summary.quality.review");
            await Assert.That(retained).Contains("userData");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(repo, ".hygiene", "profile.json"))).Contains(
                "\"version\": 3"
            );
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    // Ignored build output (bin/obj) written by MSBuild evaluation is not profile, configuration, source or approval state.
    private static string Snapshot(string repo) =>
        string.Concat(
            Directory.EnumerateFiles(repo, "*", SearchOption.AllDirectories)
                .Where(
                    path => !path.Contains(
                        Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar,
                        StringComparison.Ordinal
                    )
                        &&
                        !path.Contains(
                            Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar,
                            StringComparison.Ordinal
                        )
                        &&
                        !path.Contains(
                            Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar,
                            StringComparison.Ordinal
                        )
                )
                .Order(
                    StringComparer.Ordinal
                ).Select(
                    path => Path.GetRelativePath(repo, path) + "\0" + File.ReadAllText(path) + "\0"
                )
        );

    [Test]
    public async Task M0024TargetTypedPreferenceUsesEffectiveNestedEditorConfigValue()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            ProfileManager manager = new(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo));

            _ = manager.Bootstrap();

            string nested = Path.Combine(repo, "src", ".editorconfig");

            await File.WriteAllTextAsync(
                nested,
                "[*.cs]\ncsharp_style_implicit_object_creation_when_type_is_apparent = false\ncsharp_preferred_modifier_order = static,public,private,protected,internal\n"
            );

            ProfileFinding[] conflicts = manager.Analyze().Where(
                finding => finding.Path == "src/Api.cs"
                    &&
                    finding.Message.Contains(
                        "csharp_style_implicit_object_creation_when_type_is_apparent",
                        StringComparison.Ordinal
                    )
            ).ToArray();

            await Assert.That(conflicts.Length).IsEqualTo(1);
            await Assert.That(conflicts[0].Message).Contains("must be true");
            await Assert.That(
                manager.Analyze().Any(
                    finding => finding.Path == "src/Api.cs"
                        &&
                        finding.Message.Contains("csharp_preferred_modifier_order", StringComparison.Ordinal)
                )
            ).IsTrue();
            await File.WriteAllTextAsync(
                nested,
                "[*.cs]\ncsharp_style_implicit_object_creation_when_type_is_apparent = true\n"
            );
            await Assert.That(
                manager.Analyze().Any(
                    finding => finding.Path == "src/Api.cs"
                        &&
                        finding.Message.Contains(
                            "csharp_style_implicit_object_creation_when_type_is_apparent",
                            StringComparison.Ordinal
                        )
                )
            ).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC05CanonicalEffectiveProfilePassesAfterBootstrap()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            IReadOnlyList<ProfileFinding> findings = new ProfileManager(
                repo,
                null,
                ControlledDependencies.Bootstrapped().EffectiveFor(repo)
            ).Analyze();

            await Assert.That(findings.Any(f => f.RuleId == "profile.dotnet.analysis.required")).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC07BootstrapPreservesPreexistingEditorConfigAndBuildProperties()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-m0005-preserve-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(repo, ".editorconfig"), "root = false\n[*.cs]\nindent_size = 2\n");
            await File.WriteAllTextAsync(
                Path.Combine(repo, "Directory.Build.props"),
                "<Project><PropertyGroup><UserSetting>keep</UserSetting></PropertyGroup></Project>\n"
            );
            _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();

            string editor = await File.ReadAllTextAsync(Path.Combine(repo, ".editorconfig"));
            string props = await File.ReadAllTextAsync(Path.Combine(repo, "Directory.Build.props"));

            await Assert.That(editor.Contains("indent_size = 2", StringComparison.Ordinal)).IsTrue();
            await Assert.That(editor.Contains("root = false", StringComparison.Ordinal)).IsTrue();
            await Assert.That(props.Contains("<UserSetting>keep</UserSetting>", StringComparison.Ordinal)).IsTrue();

            IReadOnlyList<ProfileFinding> findings = new ProfileManager(
                repo,
                null,
                ControlledDependencies.Bootstrapped().EffectiveFor(repo)
            ).Analyze();

            await Assert.That(
                findings.Any(f => f.RuleId == "profile.dotnet.analysis.required" && f.Path == ".editorconfig")
            ).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC05NestedEditorConfigOverridesAndRootCutoffsAreEffective()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            string nested = Path.Combine(repo, "src", "nested");

            Directory.CreateDirectory(nested);

            string source = Path.Combine(nested, "Api.cs");

            await File.WriteAllTextAsync(source, "public class Api { }\n");
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include=\"nested/Api.cs\" /></ItemGroup></Project>"
            );

            string config = Path.Combine(nested, ".editorconfig");

            await File.WriteAllTextAsync(config, "[*.cs]\ndotnet_diagnostic.IDE0011.severity = none\n");

            IReadOnlyList<ProfileFinding> inherited = new ProfileManager(
                repo,
                null,
                ControlledDependencies.Bootstrapped().EffectiveFor(repo)
            ).Analyze();

            await Assert.That(
                inherited.Any(
                    f => f.RuleId == "profile.dotnet.analysis.required" &&
                        f.Path == "src/nested/Api.cs" &&
                        f.Message.Contains("IDE0011", StringComparison.Ordinal)
                )
            ).IsTrue();
            await File.WriteAllTextAsync(config, "root = true\n[*.cs]\ndotnet_diagnostic.IDE0040.severity = none\n");

            IReadOnlyList<ProfileFinding> cutoff = new ProfileManager(
                repo,
                null,
                ControlledDependencies.Bootstrapped().EffectiveFor(repo)
            ).Analyze();

            await Assert.That(
                cutoff.Any(
                    f => f.RuleId == "profile.dotnet.analysis.required" &&
                        f.Path == "src/nested/Api.cs" &&
                        f.Message.Contains("IDE0040", StringComparison.Ordinal)
                )
            ).IsTrue();
            await Assert.That(
                cutoff.Any(
                    f => f.RuleId == "profile.dotnet.analysis.required" &&
                        f.Path == "src/nested/Api.cs" &&
                        f.Message.Contains("IDE0011", StringComparison.Ordinal)
                )
            ).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC05EffectiveEditorConfigAppliesOnlyToEvaluatedCompileSources()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            string nested = Path.Combine(repo, "src", "nested");

            Directory.CreateDirectory(nested);
            await File.WriteAllTextAsync(Path.Combine(nested, "Loose.cs"), "public class Loose { }\n");
            await File.WriteAllTextAsync(Path.Combine(nested, "Projected.cs"), "public class Projected { }\n");
            await File.WriteAllTextAsync(
                Path.Combine(nested, ".editorconfig"),
                "[*.cs]\ndotnet_diagnostic.IDE0011.severity = none\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include=\"nested/Projected.cs\" /></ItemGroup></Project>"
            );

            IReadOnlyList<ProfileFinding> findings = new ProfileManager(
                repo,
                null,
                ControlledDependencies.Bootstrapped().EffectiveFor(repo)
            ).Analyze();

            await Assert.That(findings.Any(f => f.Path == "src/nested/Loose.cs")).IsFalse();
            await Assert.That(
                findings.Any(
                    f => f.RuleId == "profile.dotnet.analysis.required" &&
                        f.Path == "src/nested/Projected.cs" &&
                        f.Message.Contains("IDE0011", StringComparison.Ordinal)
                )
            ).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC05NestedEditorConfigConflictBlocksBootstrapWithoutMutation()
    {
        string container = Path.Combine(
            Path.GetTempPath(),
            "hygiene-m0005-nested-editorconfig-" + Guid.NewGuid().ToString("N")
        );
        string repo = Path.Combine(container, "repo");

        Directory.CreateDirectory(repo);

        try
        {
            Directory.CreateDirectory(Path.Combine(repo, ".git"));
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Api.cs"), "public class Api { }\n");
            // A nested configuration inside the repository is closer to the sources than the managed root block, so its override is the effective conflict.
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", ".editorconfig"),
                "root = false\n[*.cs]\ndotnet_diagnostic.IDE0011.severity = none\n"
            );

            string before = Snapshot(repo);

            string? message = null;

            try
            {
                _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();
            }
            catch (ProductException e)
            {
                message = e.Message;
            }

            await Assert.That(message).Contains("IDE0011");
            await Assert.That(Snapshot(repo)).IsEqualTo(before);
        }
        finally
        {
            DeleteTree(container);
        }
    }

    [Test]
    public async Task EC09ResolvedNugetAssetsAndPathBasedAnalyzerInputsAreRecognized()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            string project = Path.Combine(repo, "src", "App.csproj");

            await File.WriteAllTextAsync(
                project,
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><Analyzer Include=\"..\\lib\\StyleCop.Custom.dll\" /></ItemGroup></Project>"
            );

            IReadOnlyList<ProfileFinding> findings = new ProfileManager(
                repo,
                null,
                ControlledDependencies.Bootstrapped().EffectiveFor(repo)
            ).Analyze().Where(
                f => f.RuleId == "profile.stylecop.prohibited"
            ).ToArray();

            await Assert.That(findings.Count(f => f.Path == "src/App.csproj")).IsEqualTo(1);
            await File.WriteAllTextAsync(
                project,
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            string assets = Path.Combine(repo, "src", "obj", "project.assets.json");

            Directory.CreateDirectory(Path.GetDirectoryName(assets)!);
            await File.WriteAllTextAsync(
                assets,
                "{\"targets\":{\"net11.0\":{\"StyleCop.Analyzers/1.2.0\":{\"analyzers\":{\"analyzers/dotnet/cs/StyleCop.Analyzers.dll\":{\"codeLanguage\":\"cs\"}}}}}}"
            );

            IReadOnlyList<ProfileFinding> resolved = new ProfileManager(
                repo,
                null,
                ControlledDependencies.Bootstrapped().EffectiveFor(repo)
            ).Analyze().Where(
                f => f.RuleId == "profile.stylecop.prohibited"
            ).ToArray();

            await Assert.That(resolved.Count(f => f.Path == "src/App.csproj")).IsEqualTo(1);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC18DelegateIndexerAndTypeParameterScopeAreCorrect()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            string code = """
                /// <summary>Callback type.</summary>
                /// <typeparam name="T">Callback state.</typeparam>
                /// <param name="state">The callback state.</param>
                public delegate void Callback<T>(T state);
                /// <summary>Generic container.</summary>
                /// <typeparam name="T">The container value type.</typeparam>
                public class Container<T>
                {
                    /// <summary>Gets an item.</summary>
                    /// <param name="index">The item index.</param>
                    /// <value>The selected item.</value>
                    public T this[int index] => default!;
                    /// <summary>Maps a value.</summary>
                    /// <typeparam name="U">The output type.</typeparam>
                    /// <param name="value">The source value.</param>
                    /// <returns>The mapped value.</returns>
                    public U Map<U>(int value) => default!;
                    /// <summary>Wrong type parameter ownership.</summary>
                    /// <typeparam name="T">This belongs to the containing type.</typeparam>
                    public void Wrong() { }
                }
                """;

            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Api.cs"), code);

            Finding[] structural = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            ).Findings.Where(
                f => f.RuleId == "docs.xml.consistent"
            ).ToArray();

            await Assert.That(structural.Length).IsEqualTo(1);
            await Assert.That(structural[0].Message.Contains("declaration type parameter", StringComparison.Ordinal)).IsTrue();

            string refs = """
                /// <summary>Generic container.</summary>
                /// <typeparam name="T">The container value type.</typeparam>
                public class Container<T>
                {
                    /// <summary>Maps <typeparamref name="T"/> to <typeparamref name="U"/>.</summary>
                    /// <typeparam name="U">The output type.</typeparam>
                    /// <param name="value">The source value.</param>
                    /// <returns>The mapped value.</returns>
                    public U Map<U>(int value) => default!;
                    /// <summary>Gets <paramref name="index"/> from the container.</summary>
                    /// <param name="index">The item index.</param>
                    /// <value>The selected item.</value>
                    public T this[int index] => default!;
                }
                """;

            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Api.cs"), refs);

            Finding[] validReferences = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            ).Findings.Where(
                f => f.RuleId == "docs.xml.consistent"
            ).ToArray();

            await Assert.That(validReferences.Length).IsEqualTo(0);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC16AndEC18OptionalDocumentationAndDeclarationElementsArePresenceBased()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Api.cs"),
                """
                /// <summary>Container summary.</summary>
                /// <typeparam name="T">The containing type argument.</typeparam>
                public class Container<T>
                {
                    /// <summary>Maps a value.</summary>
                    /// <typeparam name="U">The method type argument.</typeparam>
                    /// <typeparam name="U">Duplicate.</typeparam>
                    /// <typeparam name="T">Not declared on this method.</typeparam>
                    /// <param name="value">The value.</param>
                    /// <param name="orphan">Orphan.</param>
                    /// <param name="value">Duplicate.</param>
                    public U Map<U>(int value, int other) => default!;

                    /// <summary>Has empty documentation tags.</summary>
                    /// <typeparam name="V"></typeparam>
                    /// <param name="target"></param>
                    public T Empty<V>(int target) => default!;
                }
                """
            );

            CheckResult result = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            );

            await Assert.That(
                result.Findings.Any(
                    f => f.RuleId == "docs.summary.required" && f.Symbol!.Contains("other", StringComparison.Ordinal)
                )
            ).IsFalse();

            Finding[] structural = result.Findings.Where(f => f.RuleId == "docs.xml.consistent").ToArray();

            await Assert.That(structural.Length >= 4).IsTrue();
            await Assert.That(structural.Any(f => f.Message.Contains("Duplicate <param>", StringComparison.Ordinal))).IsTrue();
            await Assert.That(
                structural.Any(f => f.Message.Contains("Duplicate <typeparam>", StringComparison.Ordinal))
            ).IsTrue();
            await Assert.That(
                structural.Any(f => f.Message.Contains("declaration parameter", StringComparison.Ordinal))
            ).IsTrue();
            await Assert.That(
                structural.Any(f => f.Message.Contains("declaration type parameter", StringComparison.Ordinal))
            ).IsTrue();
            await Assert.That(structural.Any(f => f.Message == "<param name=\"target\"> must contain prose.")).IsTrue();
            await Assert.That(structural.Any(f => f.Message == "<typeparam name=\"V\"> must contain prose.")).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC18bInvalidInlineReferencesAreRejectedWhileEnclosingTypeParametersAreInScope()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Api.cs"),
                """
                /// <summary>Container summary.</summary>
                /// <typeparam name="T">The containing type argument.</typeparam>
                public class Container<T>
                {
                    /// <summary>Maps <typeparamref name="T"/> using <paramref name="missing"/>.</summary>
                    /// <typeparam name="U">The method type argument.</typeparam>
                    /// <param name="value">The value.</param>
                    /// <returns>The mapped value.</returns>
                    public U Map<U>(int value) => default!;
                    /// <summary>Missing <paramref/> name.</summary>
                    public void MissingName() { }
                    /// <summary>Missing <typeparamref name="Lost"/>.</summary>
                    public void Invalid() { }
                }
                """
            );

            Finding[] references = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            ).Findings.Where(
                f => f.RuleId == "docs.xml.consistent" && f.Message.Contains("must reference", StringComparison.Ordinal)
            ).ToArray();

            await Assert.That(references.Length).IsEqualTo(3);
            await Assert.That(references.Single(f => f.Observation == "missing name").Observation).IsEqualTo(
                "missing name"
            );
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC19PresentReturnsValuesAndExceptionsAreValidatedWithoutCompletenessRules()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Api.cs"),
                """
                /// <summary>A valid container.</summary>
                public class Api
                {
                    /// <summary>A void operation.</summary>
                    /// <returns>Invalid return documentation.</returns>
                    public void Run() { }
                    /// <summary>A non-empty result.</summary>
                    /// <returns></returns>
                    public int Get() => 1;
                    /// <summary>Gets a value.</summary>
                    /// <value>Invalid on a method.</value>
                    public int MethodValue() => 1;
                    /// <summary>A valid property.</summary>
                    /// <value>The value.</value>
                    public int Value => 1;
                    /// <summary>Throws a documented exception.</summary>
                    /// <exception cref="System.Exception">A failure.</exception>
                    public void Throws() { }
                    /// <summary>Invalid exception target.</summary>
                    /// <exception cref="System.String">Not an exception.</exception>
                    public void BadThrows() { }
                    /// <summary>No optional tags needed.</summary>
                    public int UndocumentedReturn() => 0;
                }
                """
            );

            Finding[] structural = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            ).Findings.Where(
                f => f.RuleId == "docs.xml.consistent"
            ).ToArray();

            await Assert.That(structural.Length).IsEqualTo(4);
            await Assert.That(
                structural.Any(f => f.Message.Contains("value-returning callable", StringComparison.Ordinal))
            ).IsTrue();
            await Assert.That(structural.Any(f => f.Message.Contains("must contain prose", StringComparison.Ordinal))).IsTrue();
            await Assert.That(structural.Any(f => f.Message.Contains("property or indexer", StringComparison.Ordinal))).IsTrue();
            await Assert.That(structural.Any(f => f.Message.Contains("exception type", StringComparison.Ordinal))).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC20InlineSentenceBoundariesAndPermissiveElementsAreEnforcedPrecisely()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Api.cs"),
                """
                /// <summary>Returns a <see cref="System.String"/>.</summary>
                public class Punctuated { }
                /// <summary>Returns a <see cref="System.String"/></summary>
                public class Unpunctuated { }
                /// <summary>A valid summary.</summary>
                /// <example>an example without a period</example>
                /// <custom>custom prose</custom>
                public class Permissive { }
                """
            );

            Finding[] sentences = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            ).Findings.Where(
                f => f.RuleId == "docs.text.sentence"
            ).ToArray();

            await Assert.That(sentences.Length).IsEqualTo(1);
            await Assert.That(sentences[0].Symbol!.Contains("Unpunctuated", StringComparison.Ordinal)).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC21SemanticSummaryPopulationUsesOnlyLocalSummaryCarriers()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Api.cs"),
                """
                /// <summary>Concrete container purpose.</summary>
                /// <typeparam name="T">The element type.</typeparam>
                /// <param name="Value">The stored domain value.</param>
                public record Container<T>(T Value);
                /// <inheritdoc/>
                public class Inherited { }
                /// <summary>A callable operation.</summary>
                /// <param name="optional">This is optional parameter prose.</param>
                public class Api { public void Run(int optional) { } }
                """
            );

            ReviewBatch batch = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            ).ReviewBatches.Single(
                b => b.RuleId == "docs.summary.quality.review"
            );
            string[] subjects = batch.PopulationItems!.Select(item => item.Symbol!).ToArray();

            await Assert.That(subjects.Any(name => name.Contains("Container", StringComparison.Ordinal))).IsTrue();
            await Assert.That(subjects.Any(name => name.Contains("Value", StringComparison.Ordinal))).IsTrue();
            await Assert.That(subjects.Any(name => name.Contains("Inherited", StringComparison.Ordinal))).IsFalse();
            await Assert.That(subjects.Any(name => name.Contains("optional", StringComparison.Ordinal))).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC17NestedInheritdocDoesNotExemptMissingDeclarationSummary()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Api.cs"),
                "/// <remarks><inheritdoc/></remarks>\npublic class NestedInheritdoc { }\n"
            );

            Finding[] findings = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            ).Findings.Where(
                f => f.RuleId == "docs.summary.required"
            ).ToArray();

            await Assert.That(findings.Length).IsEqualTo(1);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC04UpdateRepairsProfileOwnedDriftWithoutOverwritingUserContent()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            string props = Path.Combine(repo, ".hygiene", "profile", "Hygiene.props");

            await File.WriteAllTextAsync(props, "<Project />\n");

            string rootProps = Path.Combine(repo, "Directory.Build.props");

            await File.AppendAllTextAsync(rootProps, "<!-- user-owned -->\n");

            ProfileResult update = new ProfileManager(
                repo,
                null,
                ControlledDependencies.Bootstrapped().EffectiveFor(repo)
            ).Update();

            await Assert.That(update.ChangedPaths.Contains(".hygiene/profile/Hygiene.props")).IsTrue();
            await Assert.That(
                (await File.ReadAllTextAsync(props)).Contains(
                    "<AnalysisLevel>11</AnalysisLevel>",
                    StringComparison.Ordinal
                )
            ).IsTrue();
            await Assert.That((await File.ReadAllTextAsync(rootProps)).Contains("user-owned", StringComparison.Ordinal)).IsTrue();
            await Assert.That(
                new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Update().ChangedPaths.Count
            ).IsEqualTo(
                0
            );
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    private static async Task<string> NewProfileRepo(bool withProject = false)
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-m0005-evidence-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);
        Directory.CreateDirectory(Path.Combine(repo, ".git"));

        if (withProject)
        {
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Api.cs"), "public class Api { }\n");
        }

        _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();
        return repo;
    }

    private static void DeleteTree(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Test]
    public async Task EC05TopLevelSdkElementProjectParticipatesInProfileAnalysis()
    {
        string repo = await NewProfileRepo();

        try
        {
            string source = Path.Combine(repo, "src");

            Directory.CreateDirectory(source);
            await File.WriteAllTextAsync(
                Path.Combine(source, "App.csproj"),
                "<Project><Sdk Name=\"Microsoft.NET.Sdk\" /><PropertyGroup><TargetFramework>net11.0</TargetFramework><AnalysisLevel>10</AnalysisLevel><EnableNETAnalyzers>false</EnableNETAnalyzers><EnforceCodeStyleInBuild>false</EnforceCodeStyleInBuild><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include=\"Api.cs\" /><PackageReference Include=\"StyleCop.Analyzers\" /></ItemGroup></Project>"
            );
            await File.WriteAllTextAsync(Path.Combine(source, "Api.cs"), "public class Api { }\n");
            await File.WriteAllTextAsync(
                Path.Combine(source, ".editorconfig"),
                "[*.cs]\ndotnet_diagnostic.IDE0011.severity = none\n"
            );

            IReadOnlyList<ProfileFinding> findings = new ProfileManager(
                repo,
                null,
                SuppliedFacts(repo, new Dictionary<string, string>(), [Path.Combine(repo, "src", "Api.cs")])
            ).Analyze();

            foreach (string setting in new[] { "AnalysisLevel", "EnableNETAnalyzers", "EnforceCodeStyleInBuild" })
            {
                await Assert.That(
                    findings.Any(
                        f => f.RuleId == "profile.dotnet.analysis.required" &&
                            f.Path == "src/App.csproj" &&
                            f.Message.Contains(setting, StringComparison.Ordinal)
                    )
                ).IsTrue();
            }

            await Assert.That(
                findings.Any(
                    f => f.RuleId == "profile.dotnet.analysis.required" &&
                        f.Path == "src/Api.cs" &&
                        f.Message.Contains("IDE0011", StringComparison.Ordinal)
                )
            ).IsTrue();
            await Assert.That(
                findings.Any(f => f.RuleId == "profile.stylecop.prohibited" && f.Path == "src/App.csproj")
            ).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC05EffectiveImportedMsbuildPropertiesAndWarningPromotionAreReported()
    {
        string repo = await NewProfileRepo();

        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Directory.Build.targets"),
                "<Project><PropertyGroup><AnalysisLevel>10</AnalysisLevel><EnableNETAnalyzers>false</EnableNETAnalyzers><EnforceCodeStyleInBuild>false</EnforceCodeStyleInBuild><TreatWarningsAsErrors>true</TreatWarningsAsErrors><WarningsAsErrors>CS0168</WarningsAsErrors></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Api.cs"), "public class Api { }\n");

            IReadOnlyList<ProfileFinding> findings = new ProfileManager(
                repo,
                null,
                SuppliedFacts(
                    repo,
                    new Dictionary<string, string> { ["EnableNETAnalyzers"] = "false" },
                    [Path.Combine(repo, "src", "Api.cs")]
                )
            ).Analyze();

            await Assert.That(
                findings.Any(
                    f => f.RuleId == "profile.dotnet.analysis.required" &&
                        f.Path == "src/App.csproj" &&
                        f.Message.Contains("AnalysisLevel", StringComparison.Ordinal)
                )
            ).IsTrue();

            foreach (string setting in new[] { "TreatWarningsAsErrors", "WarningsAsErrors" })
            {
                await Assert.That(
                    findings.Any(
                        f => f.RuleId == "profile.dotnet.analysis.required" &&
                            f.Path == "src/Directory.Build.targets" &&
                            f.Message.Contains(setting, StringComparison.Ordinal)
                    )
                ).IsTrue();
            }

            await Assert.That(
                findings.Any(
                    f => f.Path == "src/App.csproj" &&
                        f.Message.Contains("EnableNETAnalyzers", StringComparison.Ordinal)
                )
            ).IsTrue();
            await Assert.That(
                findings.Any(
                    f => f.Path == "src/App.csproj" &&
                        f.Message.Contains("EnforceCodeStyleInBuild", StringComparison.Ordinal)
                )
            ).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    public async Task EC09PackageCentralAndPathAnalyzerInputsAreDetectedWithoutDuplicateSourceFindings()
    {
        string repo = await NewProfileRepo(withProject: true);

        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "lib"));
            await File.WriteAllTextAsync(
                Path.Combine(repo, "Directory.Packages.props"),
                "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup><PackageVersion Include=\"StyleCop.Analyzers\" Version=\"1.2.0\" /></ItemGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include=\"StyleCop.Analyzers\" /><Analyzer Include=\"../lib/StyleCop.Analyzers.Custom.dll\" /></ItemGroup></Project>"
            );

            IReadOnlyList<ProfileFinding> findings = new ProfileManager(repo, null, CentralFacts(repo)).Analyze().Where(
                f => f.RuleId == "profile.stylecop.prohibited"
            ).ToArray();

            await Assert.That(findings.Count(f => f.Path == "src/App.csproj")).IsEqualTo(1);
            await Assert.That(findings.Count(f => f.Path == "Directory.Packages.props")).IsEqualTo(1);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    /// <summary>
    /// Supplied effective facts: the test states each evaluated property and the items with their defining files. Real SDK
    /// evaluation of the same contract is verified once by SdkInteropTests through the production adapter.
    /// </summary>
    private static ProjectEvaluator SuppliedFacts(
        string root,
        IReadOnlyDictionary<string, string> properties,
        IReadOnlyList<string> compileFiles,
        IReadOnlyDictionary<string, IReadOnlyList<EvaluatedItem>>? extraItems = null
    ) =>
        (project, configuration) =>
        {
            string defining = Path.GetFullPath(project);
            Dictionary<string, IReadOnlyList<EvaluatedItem>> items = new(StringComparer.Ordinal)
            {
                ["Compile"] = compileFiles.Select(
                    file => new EvaluatedItem(Path.GetRelativePath(root, file), Path.GetFullPath(file), defining)
                ).ToArray(),
            };

            if (extraItems is not null)
            {
                foreach ((string name, IReadOnlyList<EvaluatedItem> value) in extraItems)
                {
                    items[name] = value;
                }
            }

            return new EffectiveEvaluation(properties, items);
        };

    /// <summary>Central package management with a StyleCop reference defined by the project and its version defined by the central props file.</summary>
    private static ProjectEvaluator CentralFacts(string root) =>
        SuppliedFacts(
            root,
            new Dictionary<string, string> { ["ManagePackageVersionsCentrally"] = "true" },
            [Path.Combine(root, "src", "Api.cs")],
            new Dictionary<string, IReadOnlyList<EvaluatedItem>>
            {
                ["PackageReference"] = [
                    new EvaluatedItem(
                        "StyleCop.Analyzers",
                        Path.GetFullPath(Path.Combine(root, "src", "App.csproj")),
                        Path.GetFullPath(Path.Combine(root, "src", "App.csproj"))
                    )
                ],
                ["PackageVersion"] = [
                    new EvaluatedItem(
                        "StyleCop.Analyzers",
                        Path.GetFullPath(Path.Combine(root, "Directory.Packages.props")),
                        Path.GetFullPath(Path.Combine(root, "Directory.Packages.props"))
                    )
                ],
            }
        );

    [Test]
    public async Task EC05NewRootPolicyCutsOffParentOverridesWithoutMutatingTheParent()
    {
        string container = Path.Combine(
            Path.GetTempPath(),
            "hygiene-m0005-parent-cutoff-" + Guid.NewGuid().ToString("N")
        );
        string repo = Path.Combine(container, "repo");

        Directory.CreateDirectory(repo);

        try
        {
            Directory.CreateDirectory(Path.Combine(repo, ".git"));

            const string parentConfig = "root = true\n[*.cs]\ndotnet_diagnostic.IDE0011.severity = none\n";

            await File.WriteAllTextAsync(Path.Combine(container, ".editorconfig"), parentConfig);
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Api.cs"), "public class Api { }\n");

            // A newly created managed root carries the cutoff, so the parent's override does not apply and bootstrap succeeds.
            _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();

            string created = await File.ReadAllTextAsync(Path.Combine(repo, ".editorconfig"));

            await Assert.That(created.TrimStart().StartsWith("root = true", StringComparison.Ordinal)).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(container, ".editorconfig"))).IsEqualTo(
                parentConfig
            );
        }
        finally
        {
            DeleteTree(container);
        }
    }
}
