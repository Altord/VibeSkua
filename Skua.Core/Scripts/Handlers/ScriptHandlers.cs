using Skua.Core.Interfaces;

namespace Skua.Core.Scripts;

public class ScriptHandlers : IScriptHandlers
{
    // Scripts register handlers on their own thread while the timer thread runs them: every access is locked and
    // CurrentHandlers returns an immutable snapshot, so a registration mid-run no longer breaks the loop.
    private readonly List<IHandler> _currentHandlers = new();
    private readonly object _lock = new();
    private IHandler[] _currentHandlerSnapshot = Array.Empty<IHandler>();
    public IEnumerable<IHandler> CurrentHandlers => Volatile.Read(ref _currentHandlerSnapshot);
    private volatile int _iHandler;

    private void RefreshSnapshot()
    {
        Volatile.Write(ref _currentHandlerSnapshot,
            _currentHandlers.Count == 0 ? Array.Empty<IHandler>() : _currentHandlers.ToArray());
    }

    public IHandler RegisterHandler(int ticks, Func<IScriptInterface, bool> function, string? name = null!)
    {
        string hName = name ?? _iHandler++.ToString();
        Handler handler = new(hName, ticks, function);
        lock (_lock)
        {
            _currentHandlers.Add(handler);
            RefreshSnapshot();
        }
        return handler;
    }

    public bool Remove(string name)
    {
        lock (_lock)
        {
            int removed = _currentHandlers.RemoveAll(h => h.Name == name);
            if (removed > 0) RefreshSnapshot();
            return removed > 0;
        }
    }

    public bool Remove(IHandler handler)
    {
        lock (_lock)
        {
            bool removed = _currentHandlers.Remove(handler);
            if (removed) RefreshSnapshot();
            return removed;
        }
    }

    public bool Remove(List<IHandler> handlers)
    {
        lock (_lock)
        {
            int removed = _currentHandlers.RemoveAll(h => handlers.Contains(h));
            if (removed > 0) RefreshSnapshot();
            return removed == handlers.Count;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            if (_currentHandlers.Count == 0) return;
            _currentHandlers.Clear();
            RefreshSnapshot();
        }
    }
}
