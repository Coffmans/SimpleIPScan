using System.IO;
using SimpleIPScan.Core.History;

namespace SimpleIPScan.Tests;

/// <summary>A history file that is deleted after the test, with a clock the test controls.</summary>
internal sealed class TemporaryHistory : TimeProvider, IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("SimpleIPScan");

    public TemporaryHistory() => History = new DeviceHistory(FilePath, this);

    public string FilePath => Path.Combine(_folder.FullName, "history.db");
    public DeviceHistory History { get; }
    public DateTimeOffset Now { get; set; } = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public void Dispose() => _folder.Delete(recursive: true);
}
