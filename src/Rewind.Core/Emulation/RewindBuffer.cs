using System.Numerics;
using System.Runtime.InteropServices;

namespace Rewind.Core.Emulation;

/// <summary>
/// The last moments of a game, to go back through. Only the newest state is kept whole; every step before it is
/// what changed (the two states xor'ed, with the runs of zeroes left out). Most of a console's memory stays the
/// same from one moment to the next, so a step is small, and the same step leads both back and forward again.
/// </summary>
public sealed class RewindBuffer
{
    private readonly long _budget;
    private readonly List<byte[]> _steps = new();
    private byte[]? _current, _spare;
    private int _at; // how many steps lie behind the current state; those after it can be gone forward again
    private long _bytes;
    private byte[] _work = Array.Empty<byte>();

    public RewindBuffer(long budget) => _budget = budget;

    public int Behind => _at;
    public int Ahead => _steps.Count - _at;
    public long Bytes => _bytes;

    /// <summary>A buffer to take the next state into, when there is one to use again.</summary>
    public byte[]? Spare => _spare;

    /// <summary>Remembers a new moment. The buffer keeps the array.</summary>
    public void Push(byte[] state)
    {
        DropAhead();
        if (_current is null || _current.Length != state.Length)
        {
            Clear();
            _current = state;
            return;
        }
        var step = Encode(_current, state);
        _steps.Add(step);
        _bytes += step.Length;
        _at++;
        _spare = ReferenceEquals(_current, state) ? null : _current;
        _current = state;
        while (_bytes > _budget && _steps.Count > 1)
        {
            _bytes -= _steps[0].Length;
            _steps.RemoveAt(0);
            _at--;
        }
    }

    /// <summary>Moves back (negative) or forward by up to that many moments.</summary>
    /// <returns>The state now current, or null when there was nowhere to move. It stays the buffer's.</returns>
    public byte[]? Move(int steps)
    {
        if (_current is null) return null;
        var to = Math.Clamp(_at + steps, 0, _steps.Count);
        if (to == _at) return null;
        while (_at > to) Apply(_steps[--_at], _current);
        while (_at < to) Apply(_steps[_at++], _current);
        return _current;
    }

    /// <summary>Forgets what was gone back past: play goes on from here.</summary>
    public void DropAhead()
    {
        for (var i = _at; i < _steps.Count; i++) _bytes -= _steps[i].Length;
        _steps.RemoveRange(_at, _steps.Count - _at);
    }

    public void Clear()
    {
        _steps.Clear();
        _current = _spare = null;
        _at = 0;
        _bytes = 0;
    }

    // Records of: how many bytes are unchanged, how many follow, and those bytes xor'ed. Changed bytes a few
    // unchanged ones apart go in one record.
    private byte[] Encode(byte[] a, byte[] b)
    {
        var length = a.Length;
        if (_work.Length < length + length / 8 + 16) _work = new byte[length + length / 8 + 16];
        int i = 0, written = 0, done = 0;
        var width = Vector<byte>.Count;
        while (i < length)
        {
            while (i <= length - width && new Vector<byte>(a, i) == new Vector<byte>(b, i)) i += width;
            while (i < length && a[i] == b[i]) i++;
            if (i == length) break;

            var start = i;
            var same = 0;
            while (i < length && same < 12)
            {
                same = a[i] == b[i] ? same + 1 : 0;
                i++;
            }
            var end = i - same;
            written = Number(written, start - done);
            written = Number(written, end - start);
            for (var k = start; k < end; k++) _work[written++] = (byte)(a[k] ^ b[k]);
            done = end;
            i = end;
        }
        return _work.AsSpan(0, written).ToArray();
    }

    private int Number(int at, int value)
    {
        MemoryMarshal.Write(_work.AsSpan(at), in value);
        return at + 4;
    }

    private static void Apply(byte[] step, byte[] to)
    {
        int at = 0, i = 0;
        while (at < step.Length)
        {
            i += MemoryMarshal.Read<int>(step.AsSpan(at));
            var count = MemoryMarshal.Read<int>(step.AsSpan(at + 4));
            at += 8;
            for (var k = 0; k < count; k++) to[i++] ^= step[at++];
        }
    }
}
