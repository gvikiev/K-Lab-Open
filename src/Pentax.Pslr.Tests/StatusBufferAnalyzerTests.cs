using Pentax.Pslr.Diagnostics;

namespace Pentax.Pslr.Tests;

public class StatusBufferAnalyzerTests
{
    [Fact]
    public void Diff_IdenticalBuffers_IsEmpty()
    {
        var a = new byte[] { 1, 2, 3 };
        var b = new byte[] { 1, 2, 3 };
        Assert.Empty(StatusBufferAnalyzer.Diff(a, b));
    }

    [Fact]
    public void Diff_ReportsOffsetAndBothValues()
    {
        var a = new byte[] { 1, 2, 3 };
        var b = new byte[] { 1, 9, 3 };
        var diff = StatusBufferAnalyzer.Diff(a, b);

        var entry = Assert.Single(diff);
        Assert.Equal((1, (byte)2, (byte)9), entry);
    }

    [Fact]
    public void Diff_DifferentLengths_ComparesOnlyTheOverlap()
    {
        var a = new byte[] { 1, 2, 3 };
        var b = new byte[] { 1, 2 };
        Assert.Empty(StatusBufferAnalyzer.Diff(a, b));
    }

    [Fact]
    public void StableOffsets_OnlyOffsetsIdenticalAcrossAllDumps()
    {
        var dumps = new[]
        {
            new byte[] { 1, 2, 3 },
            new byte[] { 1, 5, 3 },
            new byte[] { 1, 2, 3 }
        };

        var stable = StatusBufferAnalyzer.StableOffsets(dumps);

        Assert.Contains(0, stable);
        Assert.DoesNotContain(1, stable);
        Assert.Contains(2, stable);
    }

    [Fact]
    public void StableOffsets_NoDumps_IsEmpty()
    {
        Assert.Empty(StatusBufferAnalyzer.StableOffsets([]));
    }

    [Fact]
    public void Candidates_FindsOffsetThatDiffersAcrossScenariosButIsStableWithinEach()
    {
        // Offset 0 behaves like a real battery field: stable within each scenario, different between them.
        // Offset 1 is noise: changes even within a single scenario (a frame counter, say).
        // Offset 2 is an unrelated setting: differs between scenarios too, so a control scenario (holding the
        // "battery" byte fixed while this one changes) is what would rule it out in practice.
        var scenarios = new Dictionary<string, IReadOnlyList<byte[]>>
        {
            ["fresh"] = new byte[][] { [9, 1, 5], [9, 2, 5] },
            ["depleted"] = new byte[][] { [2, 3, 7], [2, 4, 7] }
        };

        var candidates = StatusBufferAnalyzer.Candidates(scenarios);

        Assert.Contains(0, candidates);
        Assert.DoesNotContain(1, candidates);
    }

    [Fact]
    public void Candidates_ControlScenarioRulesOutUnrelatedSettingsField()
    {
        // Offset 0 is the real battery field: stable within every scenario including the control, but
        // differs between the two real battery scenarios.
        // Offset 2 looks promising between "fresh"/"depleted" alone, but the control scenario (same battery,
        // different ISO/shutter/mode) shows it also varies for an unrelated reason, and it isn't even stable
        // within the control scenario - so it's correctly excluded.
        var scenarios = new Dictionary<string, IReadOnlyList<byte[]>>
        {
            ["fresh"] = new byte[][] { [9, 1, 5] },
            ["depleted"] = new byte[][] { [2, 1, 5] },
            ["control-iso-change"] = new byte[][] { [9, 1, 5], [9, 1, 6] }
        };

        var candidates = StatusBufferAnalyzer.Candidates(scenarios);

        Assert.Contains(0, candidates);
        Assert.DoesNotContain(2, candidates);
    }

    [Fact]
    public void Candidates_NoScenarios_IsEmpty()
    {
        Assert.Empty(StatusBufferAnalyzer.Candidates(new Dictionary<string, IReadOnlyList<byte[]>>()));
    }

    private static byte[] DumpWithUInt32(int length, params (int Offset, uint Value)[] fields)
    {
        var dump = new byte[length];
        foreach (var (offset, value) in fields)
        {
            dump[offset] = (byte)(value >> 24);
            dump[offset + 1] = (byte)(value >> 16);
            dump[offset + 2] = (byte)(value >> 8);
            dump[offset + 3] = (byte)value;
        }

        return dump;
    }

    [Fact]
    public void VoltageCandidates_FindsJitteryVoltageThatByteExactCandidatesMisses()
    {
        // Offset 8 behaves like a measured voltage (x100): a few counts of jitter within each scenario, a clear
        // drop from fresh to depleted. Its low byte is never identical within a scenario.
        var scenarios = new Dictionary<string, IReadOnlyList<byte[]>>
        {
            ["fresh"] = new[] { DumpWithUInt32(16, (8, 610)), DumpWithUInt32(16, (8, 613)), DumpWithUInt32(16, (8, 608)) },
            ["depleted"] = new[] { DumpWithUInt32(16, (8, 470)), DumpWithUInt32(16, (8, 474)) }
        };

        Assert.DoesNotContain(11, StatusBufferAnalyzer.Candidates(scenarios));

        var candidate = Assert.Single(StatusBufferAnalyzer.VoltageCandidates(scenarios));
        Assert.Equal(8, candidate.Offset);
        Assert.Equal(new VoltageRange(608, 613, 610), candidate.ByScenario["fresh"]);
        Assert.Equal(474u, candidate.ByScenario["depleted"].Max);
    }

    [Fact]
    public void VoltageCandidates_ControlScenarioRulesOutSettingInTheWindow()
    {
        // Offset 0 is ISO (400 vs 800 between battery scenarios - both inside the window would make 400 pass);
        // the control scenario changes ISO with the same batteries, so it jumps within that scenario and is out.
        // Offset 4 is the voltage, steady in the control.
        var scenarios = new Dictionary<string, IReadOnlyList<byte[]>>
        {
            ["fresh"] = new[] { DumpWithUInt32(8, (0, 400), (4, 600)) },
            ["depleted"] = new[] { DumpWithUInt32(8, (0, 800), (4, 480)) },
            ["control-iso-change"] = new[] { DumpWithUInt32(8, (0, 400), (4, 601)), DumpWithUInt32(8, (0, 800), (4, 599)) }
        };

        var candidates = StatusBufferAnalyzer.VoltageCandidates(scenarios, minValue: 250, maxValue: 800);

        Assert.Equal([4], candidates.Select(c => c.Offset));
    }

    [Fact]
    public void VoltageCandidates_SameValueAcrossScenarios_IsNotACandidate()
    {
        var scenarios = new Dictionary<string, IReadOnlyList<byte[]>>
        {
            ["fresh"] = new[] { DumpWithUInt32(4, (0, 500)) },
            ["depleted"] = new[] { DumpWithUInt32(4, (0, 503)) }
        };

        Assert.Empty(StatusBufferAnalyzer.VoltageCandidates(scenarios));
    }

    [Fact]
    public void VoltageCandidates_FewerThanTwoScenariosOrEmptyScenario_IsEmpty()
    {
        Assert.Empty(StatusBufferAnalyzer.VoltageCandidates(new Dictionary<string, IReadOnlyList<byte[]>>
        {
            ["fresh"] = new[] { DumpWithUInt32(4, (0, 500)) }
        }));
        Assert.Empty(StatusBufferAnalyzer.VoltageCandidates(new Dictionary<string, IReadOnlyList<byte[]>>
        {
            ["fresh"] = new[] { DumpWithUInt32(4, (0, 500)) },
            ["depleted"] = Array.Empty<byte[]>()
        }));
    }

    [Fact]
    public void HexDump_FormatsOffsetAndBytesPerLine()
    {
        var dump = StatusBufferAnalyzer.HexDump([0x00, 0x1A, 0xFF], bytesPerLine: 2);

        Assert.Contains("0000: 00 1A", dump);
        Assert.Contains("0002: FF", dump);
    }
}
