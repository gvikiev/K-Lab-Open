using System.Text;

namespace Pentax.Pslr.Diagnostics;

/// <summary>
/// Pure, hardware-independent helpers for the roadmap 4.1 battery-offset hunt: compare raw status dumps taken
/// under different battery states and narrow down which byte offset actually tracks charge level. Everything
/// here operates on plain <c>byte[]</c> dumps - no camera/transport dependency - so it's fully unit-testable
/// against synthetic data and reusable from the Diagnostics console tool.
/// </summary>
public static class StatusBufferAnalyzer
{
    /// <summary>Offsets where the two dumps differ, with both byte values.</summary>
    public static IReadOnlyList<(int Offset, byte A, byte B)> Diff(byte[] a, byte[] b)
    {
        var length = Math.Min(a.Length, b.Length);
        var result = new List<(int, byte, byte)>();
        for (var i = 0; i < length; i++)
        {
            if (a[i] != b[i])
            {
                result.Add((i, a[i], b[i]));
            }
        }

        return result;
    }

    /// <summary>Offsets whose byte value is identical across every dump in <paramref name="dumps"/> - i.e. not
    /// noise (frame counters, buffer masks, timers, ...) for this particular set.</summary>
    public static IReadOnlySet<int> StableOffsets(IReadOnlyList<byte[]> dumps)
    {
        var stable = new HashSet<int>();
        if (dumps.Count == 0)
        {
            return stable;
        }

        var length = dumps.Min(d => d.Length);
        for (var offset = 0; offset < length; offset++)
        {
            var value = dumps[0][offset];
            if (dumps.All(d => d[offset] == value))
            {
                stable.Add(offset);
            }
        }

        return stable;
    }

    /// <summary>
    /// Candidate battery-field offsets: stable *within* every scenario (so not just capture-to-capture noise),
    /// but not all reading the same value *across* scenarios (so it actually responds to whatever changed
    /// between them - e.g. fresh vs. depleted batteries). Feed it a control scenario where nothing about the
    /// battery changed (same batteries, different ISO/shutter/mode) to rule out settings fields that happen to
    /// vary - a real battery offset should be stable there too.
    /// </summary>
    public static IReadOnlyList<int> Candidates(IReadOnlyDictionary<string, IReadOnlyList<byte[]>> scenarios)
    {
        if (scenarios.Count == 0)
        {
            return [];
        }

        var stablePerScenario = scenarios.Values.Select(StableOffsets).ToList();
        var stableInEveryScenario = stablePerScenario
            .Skip(1)
            .Aggregate(new HashSet<int>(stablePerScenario[0]), (acc, s) => { acc.IntersectWith(s); return acc; });

        var candidates = new List<int>();
        foreach (var offset in stableInEveryScenario)
        {
            var distinctValuesAcrossScenarios = scenarios.Values.Select(dumps => dumps[0][offset]).Distinct().Count();
            if (distinctValuesAcrossScenarios > 1)
            {
                candidates.Add(offset);
            }
        }

        candidates.Sort();
        return candidates;
    }

    /// <summary>
    /// Second-pass search for a battery *voltage* field, which <see cref="Candidates"/> cannot find: a measured
    /// voltage jitters by a few counts from dump to dump, so its low byte is never byte-identical within a
    /// scenario and the exact-stability filter throws it away.
    /// <para>Evidence (PKTRIGGERCORD): upstream <c>ipslr_status_parse_k200d</c> reads no battery field, but
    /// <c>ipslr_status_parse_common</c> (K-x, K-r, K-5, ...; K-m/K-2000 with shift -4) reads four 32-bit values
    /// at 0x170/0x174/0x180/0x184 commented "probably voltage*100". On the K200D 0x17C-0x187 are zoom/focus, so
    /// that layout does not carry over - this scans every offset instead. That the K200D reports a voltage at
    /// all, and in this unit, is INFERENCE from those sibling models.</para>
    /// <para>An offset qualifies when, read as a big-endian uint32 (the K200D is big-endian): every dump in every
    /// scenario lies in [<paramref name="minValue"/>, <paramref name="maxValue"/>]; within each scenario the
    /// values differ by at most <paramref name="maxSpreadWithinScenario"/>; and the scenario medians differ
    /// from each other by more than that spread (so it responds to the battery change). Settings fields that
    /// happen to fall in the window (ISO 400 = 0x190, say) are ruled out by a control scenario whose dumps
    /// change ISO/shutter/mode while the batteries stay the same - the field then jumps within that scenario.</para>
    /// </summary>
    public static IReadOnlyList<VoltageCandidate> VoltageCandidates(
        IReadOnlyDictionary<string, IReadOnlyList<byte[]>> scenarios,
        uint minValue = 250,
        uint maxValue = 800,
        uint maxSpreadWithinScenario = 10)
    {
        if (scenarios.Count < 2 || scenarios.Values.Any(d => d.Count == 0))
        {
            return [];
        }

        var length = scenarios.Values.SelectMany(d => d).Min(d => d.Length);
        var result = new List<VoltageCandidate>();
        for (var offset = 0; offset + 4 <= length; offset++)
        {
            var byScenario = new Dictionary<string, VoltageRange>();
            var qualifies = true;
            foreach (var (name, dumps) in scenarios)
            {
                var values = dumps.Select(d => ReadUInt32BigEndian(d, offset)).OrderBy(v => v).ToArray();
                var min = values[0];
                var max = values[^1];
                if (min < minValue || max > maxValue || max - min > maxSpreadWithinScenario)
                {
                    qualifies = false;
                    break;
                }

                byScenario[name] = new VoltageRange(min, max, values[values.Length / 2]);
            }

            if (!qualifies)
            {
                continue;
            }

            var medians = byScenario.Values.Select(r => r.Median).ToArray();
            if (medians.Max() - medians.Min() > maxSpreadWithinScenario)
            {
                result.Add(new VoltageCandidate(offset, byScenario));
            }
        }

        return result;
    }

    private static uint ReadUInt32BigEndian(byte[] data, int offset) =>
        (uint)(data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3]);

    public static string HexDump(byte[] data, int bytesPerLine = 16)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < data.Length; i += bytesPerLine)
        {
            sb.Append($"{i:X4}: ");
            for (var j = 0; j < bytesPerLine && i + j < data.Length; j++)
            {
                sb.Append($"{data[i + j]:X2} ");
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }
}

/// <summary>Min/max/median of one scenario's big-endian uint32 readings at a <see cref="VoltageCandidate"/>
/// offset - raw counts, not volts (the unit is unconfirmed for the K200D).</summary>
public sealed record VoltageRange(uint Min, uint Max, uint Median);

/// <summary>One offset found by <see cref="StatusBufferAnalyzer.VoltageCandidates"/>, with its per-scenario
/// readings. ⚠ Hardware-unverified: a candidate only says the bytes behave like a voltage across the dumps given.</summary>
public sealed record VoltageCandidate(int Offset, IReadOnlyDictionary<string, VoltageRange> ByScenario);
