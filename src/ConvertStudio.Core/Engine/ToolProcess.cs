using System.Diagnostics;
using System.Text;
using ConvertStudio.Core.Platform;

namespace ConvertStudio.Core.Engine;

public sealed record ToolResult(int ExitCode, string StdOut, IReadOnlyList<string> StdErrTail, bool TimedOut, bool Cancelled);

/// <summary>
/// Runs a bundled tool (ffmpeg/ffprobe) safely:
/// <list type="bullet">
/// <item>arguments go through <see cref="ProcessStartInfo.ArgumentList"/>, never a shell or a concatenated string;</item>
/// <item>no window, no shell execution, no inherited console input;</item>
/// <item>the process joins a kill-on-close job object and runs at below-normal priority so the PC stays responsive;</item>
/// <item>a stall watchdog kills the process if it stops producing output (paused time does not count).</item>
/// </list>
/// </summary>
public sealed class ToolProcess : IDisposable
{
    private const int StdErrTailLines = 60;

    private readonly Process _process;
    private readonly Queue<string> _stderrTail = new();
    private readonly StringBuilder _stdout = new();
    private readonly bool _captureStdout;
    private long _lastActivityTicks = Environment.TickCount64;
    private volatile bool _paused;
    private int _killed;

    public event Action<string>? StdOutLine;

    private ToolProcess(string executable, IEnumerable<string> arguments, string workingDirectory, bool captureStdout, ProcessPriorityClass priority)
    {
        _captureStdout = captureStdout;
        var psi = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory,
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);

        _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            Touch();
            if (_captureStdout) lock (_stdout) _stdout.AppendLine(e.Data);
            StdOutLine?.Invoke(e.Data);
        };
        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            Touch();
            lock (_stderrTail)
            {
                _stderrTail.Enqueue(e.Data);
                while (_stderrTail.Count > StdErrTailLines) _stderrTail.Dequeue();
            }
        };

        _process.Start();
        ProcessJob.Shared.TryAssign(_process);
        try { _process.PriorityClass = priority; } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        _process.StandardInput.Close();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    public static ToolProcess Start(string executable, IEnumerable<string> arguments, string workingDirectory,
        bool captureStdout = false, ProcessPriorityClass priority = ProcessPriorityClass.BelowNormal)
    {
        if (!File.Exists(executable)) throw new FileNotFoundException("Media engine executable not found.", executable);
        return new ToolProcess(executable, arguments, workingDirectory, captureStdout, priority);
    }

    public bool IsPaused => _paused;

    public bool Pause()
    {
        if (_paused || _process.HasExited) return false;
        _paused = ProcessSuspension.Suspend(_process);
        return _paused;
    }

    public bool Resume()
    {
        if (!_paused) return false;
        var ok = ProcessSuspension.Resume(_process);
        if (ok) { _paused = false; Touch(); }
        return ok;
    }

    private void Touch() => Interlocked.Exchange(ref _lastActivityTicks, Environment.TickCount64);

    /// <param name="stallTimeout">Kill if no output for this long while not paused.</param>
    /// <param name="hardTimeout">Kill after this total time regardless (null = none).</param>
    public async Task<ToolResult> WaitAsync(TimeSpan stallTimeout, TimeSpan? hardTimeout, CancellationToken ct)
    {
        var started = Environment.TickCount64;
        var timedOut = false;
        var cancelled = false;
        var exitTask = _process.WaitForExitAsync(CancellationToken.None);

        while (!exitTask.IsCompleted)
        {
            var delay = Task.Delay(250, CancellationToken.None);
            await Task.WhenAny(exitTask, delay).ConfigureAwait(false);
            if (exitTask.IsCompleted) break;

            if (ct.IsCancellationRequested) { cancelled = true; Kill(); break; }
            if (_paused) { Touch(); continue; }

            var idle = Environment.TickCount64 - Interlocked.Read(ref _lastActivityTicks);
            var total = Environment.TickCount64 - started;
            if (idle > stallTimeout.TotalMilliseconds || hardTimeout is TimeSpan h && total > h.TotalMilliseconds)
            {
                timedOut = true;
                Kill();
                break;
            }
        }

        try { await exitTask.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); } catch (TimeoutException) { }
        // Ensure async readers have flushed.
        try { _process.WaitForExit(2000); } catch (InvalidOperationException) { }

        string[] tail;
        lock (_stderrTail) tail = _stderrTail.ToArray();
        string stdout;
        lock (_stdout) stdout = _stdout.ToString();
        var code = _process.HasExited ? _process.ExitCode : -1;
        return new ToolResult(code, stdout, tail, timedOut, cancelled);
    }

    public void Kill()
    {
        if (Interlocked.Exchange(ref _killed, 1) == 1) return;
        try
        {
            if (_paused) ProcessSuspension.Resume(_process);
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    public void Dispose()
    {
        Kill();
        _process.Dispose();
    }
}
