namespace TarkovApp.Core;

internal enum RecordInterest
{
    None,
    Line,
    Json,
}

internal interface IRecordHandler
{
    /// <summary>What to do with a header line. <paramref name="jsonStart"/> is where JSON begins on that line, or -1.</summary>
    RecordInterest Classify(ReadOnlySpan<byte> header, out int jsonStart);

    void OnLine(ReadOnlySpan<byte> header);

    void OnJson(ReadOnlySpan<byte> header, ReadOnlyMemory<byte> json);
}

/// <summary>
/// Splits a log into records on bytes, so that the returned position is exact and a later read can
/// continue there. A record is a line that starts with a time stamp plus the lines after it.
/// </summary>
internal static class RecordReader
{
    private const int MaxJsonBytes = 8 * 1024 * 1024;

    private static ReadOnlySpan<byte> ByteOrderMark => [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// Reads from <paramref name="offset"/> and returns the position up to which everything has been
    /// handled. A line still being written, or a JSON body not yet complete, is left for the next read
    /// unless <paramref name="final"/> says the file will not grow any more.
    /// </summary>
    public static long Read(Stream stream, long offset, bool final, IRecordHandler handler, CancellationToken cancellationToken)
    {
        stream.Seek(offset, SeekOrigin.Begin);
        var state = new State(offset, handler);
        var buffer = new byte[64 * 1024];
        var count = 0;
        var bufferStart = offset;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count == buffer.Length)
            {
                Array.Resize(ref buffer, buffer.Length * 2);
            }

            var read = stream.Read(buffer, count, buffer.Length - count);
            if (read == 0)
            {
                break;
            }

            count += read;
            var start = 0;
            int length;
            while ((length = buffer.AsSpan(start, count - start).IndexOf((byte)'\n')) >= 0)
            {
                state.Handle(buffer.AsSpan(start, length), bufferStart + start, bufferStart + start + length + 1);
                start += length + 1;
            }

            buffer.AsSpan(start, count - start).CopyTo(buffer);
            bufferStart += start;
            count -= start;
        }

        if (final && count > 0)
        {
            state.Handle(buffer.AsSpan(0, count), bufferStart, bufferStart + count);
        }

        if (final)
        {
            state.Finish(bufferStart + count);
        }

        return state.Resume;
    }

    private static bool IsHeader(ReadOnlySpan<byte> line) =>
        line.Length >= 23
        && Digits(line, 0, 4) && line[4] == '-' && Digits(line, 5, 2) && line[7] == '-' && Digits(line, 8, 2)
        && line[10] == ' ' && Digits(line, 11, 2) && line[13] == ':' && Digits(line, 14, 2) && line[16] == ':'
        && Digits(line, 17, 2) && line[19] == '.' && Digits(line, 20, 3);

    private static bool Digits(ReadOnlySpan<byte> line, int start, int length) =>
        line.Slice(start, length).IndexOfAnyExceptInRange((byte)'0', (byte)'9') < 0;

    private sealed class State(long offset, IRecordHandler handler)
    {
        private PendingJson? _pending;
        private long _done = offset;

        public long Resume => _pending?.Start ?? _done;

        public void Handle(ReadOnlySpan<byte> line, long start, long end)
        {
            if (start == 0 && line.StartsWith(ByteOrderMark))
            {
                line = line[3..];
            }

            if (line.Length > 0 && line[^1] == '\r')
            {
                line = line[..^1];
            }

            if (IsHeader(line))
            {
                _pending = null; // an unfinished body before a new header never completes
                switch (handler.Classify(line, out var jsonStart))
                {
                    case RecordInterest.Line:
                        handler.OnLine(line);
                        break;
                    case RecordInterest.Json:
                        _pending = new PendingJson(line.ToArray(), start);
                        if (jsonStart >= 0)
                        {
                            Feed(line[jsonStart..]);
                        }

                        break;
                }
            }
            else if (_pending is not null)
            {
                Feed(line);
            }

            if (_pending is null)
            {
                _done = end;
            }
        }

        /// <summary>The file will not grow: an unfinished record is given up.</summary>
        public void Finish(long end)
        {
            _pending = null;
            _done = end;
        }

        private void Feed(ReadOnlySpan<byte> line)
        {
            var pending = _pending!;
            switch (pending.Add(line))
            {
                case Progress.Complete:
                    handler.OnJson(pending.Header, pending.Body);
                    _pending = null;
                    break;
                case Progress.NotJson:
                    _pending = null;
                    break;
            }
        }
    }

    private enum Progress
    {
        More,
        Complete,
        NotJson,
    }

    /// <summary>Collects a JSON body and says when its braces balance.</summary>
    private sealed class PendingJson(byte[] header, long start)
    {
        private readonly MemoryStream _body = new();
        private int _depth;
        private bool _inString;
        private bool _escaped;

        public byte[] Header { get; } = header;

        public long Start { get; } = start;

        public ReadOnlyMemory<byte> Body => _body.GetBuffer().AsMemory(0, (int)_body.Length);

        public Progress Add(ReadOnlySpan<byte> line)
        {
            if (_depth == 0)
            {
                var first = line.TrimStart((byte)' ');
                if (first.IsEmpty)
                {
                    return Progress.More;
                }

                if (first[0] != '{' && first[0] != '[')
                {
                    return Progress.NotJson;
                }
            }

            for (var i = 0; i < line.Length; i++)
            {
                var b = line[i];
                if (_inString)
                {
                    if (_escaped)
                    {
                        _escaped = false;
                    }
                    else if (b == '\\')
                    {
                        _escaped = true;
                    }
                    else if (b == '"')
                    {
                        _inString = false;
                    }
                }
                else if (b == '"')
                {
                    _inString = true;
                }
                else if (b is (byte)'{' or (byte)'[')
                {
                    _depth++;
                }
                else if (b is (byte)'}' or (byte)']' && --_depth == 0)
                {
                    _body.Write(line[..(i + 1)]);
                    return Progress.Complete;
                }
            }

            _body.Write(line);
            _body.WriteByte((byte)'\n');
            return _body.Length > MaxJsonBytes ? Progress.NotJson : Progress.More;
        }
    }
}
