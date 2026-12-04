namespace Pentax.Pslr.Download;

/// <summary>One downloadable chunk of a selected image buffer, as reported by `[04 00] Get Buffer Segment Info`.</summary>
internal readonly record struct BufferSegment(uint Address, uint Length);
