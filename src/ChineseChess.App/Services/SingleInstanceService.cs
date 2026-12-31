using System.Threading;

namespace ChineseChess.App.Services;

public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = @"Local\ChineseChess.Personal.SingleInstance.Mutex";
    private const string EventName = @"Local\ChineseChess.Personal.SingleInstance.ActivateEvent";

    private Mutex? _mutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _listenCts;
    private bool _ownsMutex;

    public bool TryAcquire()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        _ownsMutex = createdNew;
        return createdNew;
    }

    public void SignalExistingInstance()
    {
        try
        {
            using var existing = EventWaitHandle.OpenExisting(EventName);
            existing.Set();
        }
        catch
        {
            // Existing instance may still be starting up
        }
    }

    public void StartListeningForActivation(Action onActivate)
    {
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        _listenCts = new CancellationTokenSource();
        CancellationToken token = _listenCts.Token;

        Task.Run(() =>
        {
            WaitHandle[] handles = [_activateEvent, token.WaitHandle];
            while (!token.IsCancellationRequested)
            {
                int index = WaitHandle.WaitAny(handles);
                if (index == 0)
                {
                    try { onActivate(); } catch { }
                }
                else
                {
                    break;
                }
            }
        }, token);
    }

    public void Dispose()
    {
        try { _listenCts?.Cancel(); } catch { }
        _listenCts?.Dispose();
        _activateEvent?.Dispose();

        if (_ownsMutex && _mutex is not null)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex?.Dispose();
    }
}
