using System.Buffers.Binary;
using Pentax.Pslr.Transport;

namespace PentaxK200D.Camera.Tests;

/// <summary>
/// Capture-process redesign, stage D: a transport that answers the K200D's vendor SCSI protocol at the level
/// <c>PslrSession</c> speaks it - `F0 4F` arguments, `F0 24` command, `F0 26` status word, `F0 49` result - so
/// <see cref="Services.PentaxPslrCameraService"/> can be tested for which commands it sends and in what order. It models
/// only what these tests need: the connect handshake, the 408-byte status, the buffer mask, setting writes (recorded,
/// optionally refused) and a scripted transport failure. Downloads are not modelled (a select-buffer command is refused).
/// Nothing here is hardware evidence; the status values come from the field run's dumps (TRACE, 21 Nov 2026).
/// </summary>
internal sealed class K200dProtocolFake : IPentaxTransport
{
    private uint[] _arguments = [];
    private byte[] _pendingResult = [];
    private byte _pendingS1;
    private bool _shutterPressed;

    public byte[] Status { get; } = new byte[408];

    public uint BufferMask { get; set; }

    /// <summary>Bit set in the buffer mask once the shutter has been fully pressed (null = the shot never lands).</summary>
    public uint? FrameBitAfterPress { get; set; }

    /// <summary>Thrown (once) when this command is sent after a full press - e.g. a CHECK CONDITION on [02 00].</summary>
    public (byte Group, byte Number, string Message)? FailOnceAfterPress { get; set; }

    /// <summary>Runs once right after the full press - e.g. the dial turned by hand during the shot.</summary>
    public Action<K200dProtocolFake>? AfterPress { get; set; }

    /// <summary>Runs once right after the half-press - e.g. the dial turned by hand while the lens focuses.</summary>
    public Action<K200dProtocolFake>? AfterHalfPress { get; set; }

    /// <summary>Commands answered with S1 = 0x83 (refused).</summary>
    public HashSet<(byte Group, byte Number)> Refuse { get; } = [(0x02, 0x01)];

    public List<(byte Group, byte Number, uint[] Args)> Commands { get; } = [];

    /// <summary>When set, only the Bulb close ([10 0D] with 0) is refused.</summary>
    public bool RefuseBulbClose { get; set; }

    /// <summary>Downloadable data by (buffer, buffer type). Filling it also needs <c>Refuse.Clear()</c>; a select of a
    /// pair that is not here is refused.</summary>
    public Dictionary<(uint Buffer, uint Type), byte[]> Images { get; } = [];

    private byte[] _selected = [];
    private bool _segmentsDone;

    public int Connects { get; private set; }

    public bool IsConnected { get; private set; }

    public K200dProtocolFake()
    {
        // Lens f/1.4..f/22 as in the field run; auto-ISO range 100-1600; fixed ISO 200.
        Put(0x13C, 14); Put(0x140, 10); Put(0x144, 220); Put(0x148, 10);
        Put(0x60, 200); Put(0x64, 100); Put(0x68, 1600);
        Put(0x2C, 1); Put(0x30, 60);
        Put(0x40, 10);
    }

    public K200dProtocolFake WithDial(uint wire)
    {
        Put(0xAC, wire);
        return this;
    }

    public void Put(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(Status.AsSpan(offset, 4), value);

    public Task ConnectAsync(CancellationToken cancellationToken)
    {
        IsConnected = true;
        Connects++;
        return Task.CompletedTask;
    }

    public Task ScsiWriteAsync(ReadOnlyMemory<byte> cdb, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        var c = cdb.Span;
        if (c[1] == 0x4F)
        {
            var bytes = data.Span;
            _arguments = new uint[bytes.Length / 4];
            for (var i = 0; i < _arguments.Length; i++)
            {
                _arguments[i] = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(4 * i, 4));
            }

            return Task.CompletedTask;
        }

        if (c[1] == 0x24)
        {
            Execute(c[2], c[3]);
        }

        return Task.CompletedTask;
    }

    public Task<byte[]> ScsiReadAsync(ReadOnlyMemory<byte> cdb, int length, CancellationToken cancellationToken)
    {
        if (cdb.Span[1] == 0x26)
        {
            var word = new byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(word, (uint)_pendingResult.Length);
            word[6] = 0x01;           // ready
            word[7] = _pendingS1;     // 0x00 done/ok, or a refusal
            return Task.FromResult(word);
        }

        if (cdb.Span[1] == 0x24)
        {
            return Task.FromResult(_selected[..Math.Min(length, _selected.Length)]);   // [06 02]: one block holds a test file
        }

        return Task.FromResult(_pendingResult[..Math.Min(length, _pendingResult.Length)]);
    }

    private byte[] SegmentInfo()
    {
        var raw = new byte[16];
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(4, 4), _segmentsDone ? 2u : 3u);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(12, 4), _segmentsDone ? 0u : (uint)_selected.Length);
        return raw;
    }

    public ValueTask DisposeAsync()
    {
        IsConnected = false;
        return ValueTask.CompletedTask;
    }

    private void Execute(byte group, byte number)
    {
        var args = _arguments;
        _arguments = [];
        Commands.Add((group, number, args));

        if (_shutterPressed && FailOnceAfterPress is { } fail && fail.Group == group && fail.Number == number)
        {
            FailOnceAfterPress = null;
            throw new PentaxTransportException(fail.Message);
        }

        var refused = Refuse.Contains((group, number))
                      || (RefuseBulbClose && (group, number) == (0x10, 0x0D) && args is [0]);
        if ((group, number) == (0x02, 0x01) && Images.Count > 0)
        {
            _segmentsDone = false;
            refused |= !Images.TryGetValue((args[0], args[1]), out var image);
            _selected = image ?? [];
        }
        else if ((group, number) == (0x04, 0x01))
        {
            _segmentsDone = true;
        }
        else if ((group, number) == (0x02, 0x03) && !refused)
        {
            BufferMask &= ~(1u << (int)args[0]);
        }

        _pendingS1 = refused ? (byte)0x83 : (byte)0x00;
        _pendingResult = (group, number) switch
        {
            (0x04, 0x00) => SegmentInfo(),
            (0x00, 0x01) => new byte[16],
            (0x00, 0x04) => [0x00, 0x01, 0x2C, 0xFA, 0, 0, 0, 0],
            (0x00, 0x08) => (byte[])Status.Clone(),
            (0x01, 0x01) => [1, 1, 0, 5],
            (0x02, 0x00) => Mask(),
            _ => []
        };

        if ((group, number) == (0x10, 0x05) && args is [1])
        {
            AfterHalfPress?.Invoke(this);
            AfterHalfPress = null;
        }

        if ((group, number) == (0x10, 0x05) && args is [2])
        {
            _shutterPressed = true;
            if (FrameBitAfterPress is { } bit)
            {
                BufferMask |= bit;
            }

            AfterPress?.Invoke(this);
            AfterPress = null;
        }
    }

    private byte[] Mask()
    {
        var raw = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(raw, BufferMask);
        return raw;
    }
}
