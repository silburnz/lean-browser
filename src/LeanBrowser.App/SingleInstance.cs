using System.IO.Pipes;
using System.Text;
using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>Per-edition, per-user single-instance Mutex + NamedPipeServerStream handoff.
/// Prevents Cef.Initialize() returning false when launching a second LeanBrowser.exe while already running.</summary>
sealed class SingleInstance : IDisposable
{
    readonly Mutex _mutex;
    readonly string _pipeName;
    CancellationTokenSource? _cts;
    Task? _serverTask;

    SingleInstance(Mutex mutex, string pipeName) { _mutex = mutex; _pipeName = pipeName; }

    static bool IsStandard =>
#if STANDARD
        true;
#else
        false;
#endif

    /// <summary>Returns true if this process is the primary instance (out handle != null).
    /// Returns false if another instance is already running and this process handed off its CLI args and should exit 0.</summary>
    public static bool AcquireOrForward(string[] args, out SingleInstance? handle)
    {
        handle = null;
        var user = Environment.UserName ?? "user";
        var mutexName = SingleInstanceProtocol.MutexName(IsStandard, user);
        var pipeName = SingleInstanceProtocol.PipeName(IsStandard, user);

        var m = new Mutex(initiallyOwned: true, name: mutexName, out bool createdNew);
        if (createdNew)
        {
            handle = new SingleInstance(m, pipeName);
            Diag.Log("startup", "single-instance lock acquired (" + (IsStandard ? "Standard" : "Total") + ")");
            return true;
        }

        m.Dispose();
        var payload = SingleInstanceProtocol.Encode(args);
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            client.Connect(2500);
            var bytes = Encoding.UTF8.GetBytes(payload + "\n");
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            Diag.Log("startup", "second instance handed off to running instance (" + payload + ")");
        }
        catch (Exception ex)
        {
            Diag.Log("startup", "second instance handoff pipe failed: " + ex.Message, DiagLevel.Warn);
        }
        return false;
    }

    public void StartServer(Action<bool, List<string>> onHandoff)
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _serverTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line != null)
                    {
                        var (isPriv, urls) = SingleInstanceProtocol.Decode(line);
                        Diag.Log("startup", "received handoff from second instance: " + (urls.Count == 0 ? (isPriv ? "new private window" : "new window") : urls.Count + " URL(s)"));
                        try { onHandoff(isPriv, urls); } catch (Exception ex) { Diag.Log("startup", "handoff UI open failed: " + ex.Message, DiagLevel.Warn); }
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Diag.Log("startup", "handoff pipe listener error: " + ex.Message, DiagLevel.Warn);
                    try { await Task.Delay(300, ct).ConfigureAwait(false); } catch { break; }
                }
            }
        }, ct);
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        try { _mutex.ReleaseMutex(); } catch { }
        try { _mutex.Dispose(); } catch { }
    }
}
