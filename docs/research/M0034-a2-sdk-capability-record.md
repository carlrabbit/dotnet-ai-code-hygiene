# M0034 A2 SDK capability record

Durable record of the bounded SDK capability comparison required by A2 (CORR-02). It preserves the representative input, the effective options compared, and the actual SDK output. It supports the normalize-only fallback scope and the CORR-06 real-SDK fixture. It is not a repository benchmark.

## Environment

- SDK `11.0.100-rc.3.26522.148`, Windows 11.
- Command for both runs: `dotnet format Fixture.csproj whitespace --no-restore --include Fixture.cs`, exit 0.
- Project `net11.0` with `Nullable` enabled.

## Effective options compared

Run A used the previous fixed policy (19 keys). Run B used the current policy, which adds:

```text
csharp_preserve_single_line_statements = false
csharp_preserve_single_line_blocks = false
csharp_new_line_before_members_in_anonymous_types = true
```

## Representative input (identical for both runs)

```csharp
using System;
using System.Collections.Generic;

public sealed class Serializer
{
    private readonly int _value;
    public int Value { get { return _value; } }
    public Serializer(int first, int second, int third) { _value = first + second + third; }

    public string Serialize(int value)
    {
        int a = 1; int b = 2;
        try { if (value > a) { value++; } else { value--; } } catch (Exception) { return "x"; }
        var payload = new { Name = "n", Value = value };
        Func<int, bool> predicate = item => item > 0 && item < 10 ? true : false;
        return Helper(
            value,
            a + b,
            value + 2
        ).ToString() + payload.Name;
    }

    private static string Helper(int first, int second, int third) => "";
}
```

## Result A (previous settings)

No change. Every compact construct is preserved.

## Result B (current settings, SDK whitespace only)

```csharp
using System;
using System.Collections.Generic;

public sealed class Serializer
{
    private readonly int _value;
    public int Value
    {
        get
        {
            return _value;
        }
    }
    public Serializer(int first, int second, int third)
    {
        _value = first + second + third;
    }

    public string Serialize(int value)
    {
        int a = 1;
        int b = 2;
        try
        {
            if (value > a)
            {
                value++;
            }
            else
            {
                value--;
            }
        }
        catch (Exception) { return "x"; }
        var payload = new
        {
            Name = "n",
            Value = value
        };
        Func<int, bool> predicate = item => item > 0 && item < 10 ? true : false;
        return Helper(
            value,
            a + b,
            value + 2
        ).ToString() + payload.Name;
    }

    private static string Helper(int first, int second, int third) => "";
}
```

## Findings

- With the current settings the SDK expands: same-line statement siblings; `try`, `if`/`else` blocks; single-line property accessors; single-line type and method bodies; and anonymous-object members, whose `new` moves onto its own line with its braces.
- The SDK leaves compact: `catch (...) { ... }` and `finally { ... }` clause blocks, and block-lambda bodies `() => { ... }`. These are the demonstrated SDK deficiencies and define the complete normalize-only fallback scope (A2).
- Expression-bodied lambdas (`item => ...`) are not blocks and are left unchanged by the SDK and by custom layout.
- `format` performs no custom transformation. `normalize` applies the fallback only for the deficiencies above, and it does not expand anonymous objects itself because the SDK does so.

## Reuse

The CORR-06 real-SDK fixture (`SdkFixtureFormatAndNormalizeShareACleanInputAndNormalizeReachesAFixedPoint`, in `tests/DotNetAiWorkbench.Autoformat.Tests/CorrectionContractTests.cs`) reproduces these behaviours through the complete pipeline against a committed input.
