using System.Runtime.Versioning;
using Board.Audit;

namespace Board.Platform.Startup;

public enum CheckSeverity
{
    Ok,
    Warning,
}

public sealed record StartupCheckResult(string Id, CheckSeverity Severity, string Message);

public interface IStartupCheck
{
    public Task<StartupCheckResult> RunAsync(CancellationToken ct);
}

public enum BitLockerStatus
{
    Protected,
    Unprotected,
    Unknown,
}

public interface IBitLockerProbe
{
    public Task<BitLockerStatus> GetStatusAsync(string driveRoot, CancellationToken ct);
}

/// <summary>D6: BitLocker off or undeterminable is a UI warning plus an audit entry, never a hard failure.</summary>
public sealed class BitLockerCheck : IStartupCheck
{
    public const string CheckId = "bitlocker";

    private readonly IBitLockerProbe _probe;
    private readonly string _driveRoot;

    public BitLockerCheck(IBitLockerProbe probe, string dataDirectory)
    {
        _probe = probe;
        _driveRoot = Path.GetPathRoot(Path.GetFullPath(dataDirectory)) ?? dataDirectory;
    }

    public async Task<StartupCheckResult> RunAsync(CancellationToken ct)
    {
        var status = await _probe.GetStatusAsync(_driveRoot, ct).ConfigureAwait(false);
        return status switch
        {
            BitLockerStatus.Protected => new StartupCheckResult(CheckId, CheckSeverity.Ok, $"BitLocker protection is on for {_driveRoot}."),
            BitLockerStatus.Unprotected => new StartupCheckResult(CheckId, CheckSeverity.Warning, $"BitLocker protection is OFF for {_driveRoot}. Turn it on: the board's data is only as safe as the disk."),
            _ => new StartupCheckResult(CheckId, CheckSeverity.Warning, $"BitLocker status for {_driveRoot} could not be determined (run elevated once, or check Settings > Privacy & security > Device encryption)."),
        };
    }
}

/// <summary>Real probe: WMI <c>Win32_EncryptableVolume</c> (needs elevation; otherwise reports Unknown).</summary>
public sealed class WmiBitLockerProbe : IBitLockerProbe
{
    public Task<BitLockerStatus> GetStatusAsync(string driveRoot, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult(BitLockerStatus.Unknown);
        }

        return Task.Run(() => OperatingSystem.IsWindows() ? Query(driveRoot) : BitLockerStatus.Unknown, ct);
    }

    [SupportedOSPlatform("windows")]
    private static BitLockerStatus Query(string driveRoot)
    {
        try
        {
            var drive = driveRoot.TrimEnd('\\', '/');
            var scope = new System.Management.ManagementScope(@"\\.\root\CIMV2\Security\MicrosoftVolumeEncryption");
            scope.Connect();
            var query = new System.Management.ObjectQuery($"SELECT ProtectionStatus FROM Win32_EncryptableVolume WHERE DriveLetter = '{drive}'");
            using var searcher = new System.Management.ManagementObjectSearcher(scope, query);
            foreach (var obj in searcher.Get())
            {
                using (obj)
                {
                    return Convert.ToInt32(obj["ProtectionStatus"], System.Globalization.CultureInfo.InvariantCulture) switch
                    {
                        1 => BitLockerStatus.Protected,
                        0 => BitLockerStatus.Unprotected,
                        _ => BitLockerStatus.Unknown,
                    };
                }
            }

            return BitLockerStatus.Unknown;
        }
        catch (Exception ex) when (ex is System.Management.ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            return BitLockerStatus.Unknown;
        }
    }
}

/// <summary>Runs checks at startup, audits each result, and keeps them for the UI banner.</summary>
public sealed class StartupChecks
{
    private readonly IReadOnlyList<IStartupCheck> _checks;
    private readonly IAuditLog _audit;
    private IReadOnlyList<StartupCheckResult> _results = [];

    public StartupChecks(IEnumerable<IStartupCheck> checks, IAuditLog audit)
    {
        _checks = checks.ToList();
        _audit = audit;
    }

    public IReadOnlyList<StartupCheckResult> Results => Volatile.Read(ref _results);

    public async Task<IReadOnlyList<StartupCheckResult>> RunAsync(CancellationToken ct)
    {
        var results = new List<StartupCheckResult>();
        foreach (var check in _checks)
        {
            var result = await check.RunAsync(ct).ConfigureAwait(false);
            await _audit.AppendAsync(new AuditRecord("startup.check", result.Id, $"severity={result.Severity}"), ct).ConfigureAwait(false);
            results.Add(result);
        }

        Volatile.Write(ref _results, results);
        return results;
    }
}
