using System.Text;

internal sealed class OutputTarget : IDisposable
{
    private readonly string? _temporaryPath;
    private readonly string? _finalPath;
    private readonly bool _overwrite;
    private bool _writerDisposed;
    private bool _committed;

    private OutputTarget(TextWriter writer, string? temporaryPath, string? finalPath, bool overwrite)
    {
        Writer = writer;
        _temporaryPath = temporaryPath;
        _finalPath = finalPath;
        _overwrite = overwrite;
    }

    public TextWriter Writer { get; }

    public static OutputTarget Create(Options options)
    {
        if (options.OutputPath is null)
        {
            return new OutputTarget(
                new NonClosingTextWriter(Console.Out),
                temporaryPath: null,
                finalPath: null,
                overwrite: false);
        }

        var fullPath = Path.GetFullPath(options.OutputPath);
        if (string.Equals(fullPath, options.TracePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new OptionException("The output path must not be the input trace path.");
        }

        var parent = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
        {
            throw new OptionException("The output directory does not exist.");
        }

        if (File.Exists(fullPath) && !options.Force)
        {
            throw new OptionException("The output file already exists. Use --force to replace it.");
        }

        var temporaryPath = Path.Combine(
            parent,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(
            temporaryPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.Read);
        var writer = new StreamWriter(
            stream,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return new OutputTarget(writer, temporaryPath, fullPath, options.Force);
    }

    public void Commit()
    {
        Writer.Flush();
        if (_finalPath is not null && _temporaryPath is not null)
        {
            Writer.Dispose();
            _writerDisposed = true;
            File.Move(_temporaryPath, _finalPath, _overwrite);
        }

        _committed = true;
    }

    public void Dispose()
    {
        if (!_writerDisposed)
        {
            Writer.Dispose();
            _writerDisposed = true;
        }

        if (!_committed && _temporaryPath is not null)
        {
            try
            {
                File.Delete(_temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Warning: failed to delete temporary output {_temporaryPath}: {ex}");
            }
        }
    }
}

internal sealed class NonClosingTextWriter(TextWriter inner) : TextWriter
{
    public override Encoding Encoding => inner.Encoding;
    public override void Write(char value) => inner.Write(value);
    public override void Write(string? value) => inner.Write(value);
    public override void WriteLine(string? value) => inner.WriteLine(value);
    public override void Flush() => inner.Flush();
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Flush();
        }
    }
}

internal sealed class BoundedTextWriter(TextWriter inner, long maximumBytes) : TextWriter
{
    // A zero limit disables bounding, so skip the UTF-8 byte-count scan entirely.
    private readonly bool _unbounded = maximumBytes == 0;
    private long _bytesWritten;

    public override Encoding Encoding => inner.Encoding;

    public override void Write(char value)
    {
        if (!_unbounded)
        {
            Span<char> single = stackalloc char[1];
            single[0] = value;
            EnsureCapacity(Encoding.UTF8.GetByteCount(single));
        }

        inner.Write(value);
    }

    public override void Write(string? value)
    {
        if (value is null)
        {
            return;
        }

        if (!_unbounded)
        {
            EnsureCapacity(Encoding.UTF8.GetByteCount(value));
        }

        inner.Write(value);
    }

    public override void WriteLine(string? value)
    {
        if (!_unbounded)
        {
            var text = value ?? string.Empty;
            EnsureCapacity(Encoding.UTF8.GetByteCount(text) + Encoding.UTF8.GetByteCount(NewLine));
        }

        inner.WriteLine(value);
    }

    public override void Flush() => inner.Flush();

    protected override void Dispose(bool disposing) { }

    private void EnsureCapacity(int nextBytes)
    {
        if (_bytesWritten > maximumBytes - nextBytes)
        {
            throw new OutputLimitException(maximumBytes);
        }

        _bytesWritten += nextBytes;
    }
}

internal sealed class OutputLimitException(long maximumBytes) :
    Exception($"Output exceeded the configured {maximumBytes}-byte UTF-8 limit.");
