using System.ComponentModel;
using System.Diagnostics;
using ErrorHandling.Patterns.Errors;

namespace ErrorHandling.Patterns.Boundaries;

public sealed record Completed(string Stdout);

public sealed record ExitedWithError(string FileName, int ExitCode, string Stderr) : IError
{
    public string Code => "process_failed";
    public string Message => $"{FileName} exited with {ExitCode}: {Stderr.Trim()}";
}

public sealed record CouldNotStart(string FileName, string Reason) : IError
{
    public string Code => "process_not_started";
    public string Message => $"{FileName} could not start: {Reason}";
}

public sealed record ProcessTimedOut(string FileName, TimeSpan After) : ITransient
{
    public string Code => "process_timed_out";
    public string Message => $"{FileName} ran longer than {After}";
    public TimeSpan? RetryAfter => null;
}

public union RunResult(Completed, ExitedWithError, CouldNotStart, ProcessTimedOut);

public static class ProcessRunner
{
    /// <summary>
    /// Runs a process to completion. A process already reports failure as data; only a failure to
    /// start arrives as an exception, and caller cancellation still throws.
    /// </summary>
    public static async Task<RunResult> Run(string fileName, IEnumerable<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        Process process;
        try
        {
            process = Process.Start(startInfo)!;
        }
        catch (Win32Exception e)
        {
            return new CouldNotStart(fileName, e.Message);
        }

        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(deadline.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                if (ct.IsCancellationRequested)
                {
                    throw;
                }

                return new ProcessTimedOut(fileName, timeout);
            }

            return process.ExitCode == 0
                ? new Completed(await stdout)
                : new ExitedWithError(fileName, process.ExitCode, await stderr);
        }
    }
}
