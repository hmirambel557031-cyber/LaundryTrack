using System.Collections.Concurrent;

namespace LaundryTrack.Services;

public sealed class SessionAccessRegistry
{
    private readonly ConcurrentDictionary<long, ConcurrentDictionary<Guid, WeakReference<AppState>>> _sessions = new();

    public Guid Register(long userId, AppState state)
    {
        var registrationId = Guid.NewGuid();
        _sessions.GetOrAdd(userId, _ => new ConcurrentDictionary<Guid, WeakReference<AppState>>())
            [registrationId] = new WeakReference<AppState>(state);
        return registrationId;
    }

    public void Unregister(long userId, Guid? registrationId)
    {
        if (registrationId is null || !_sessions.TryGetValue(userId, out var sessions))
            return;

        sessions.TryRemove(registrationId.Value, out _);
        if (sessions.IsEmpty)
            _sessions.TryRemove(userId, out _);
    }

    public void Revoke(long userId)
    {
        if (!_sessions.TryRemove(userId, out var sessions))
            return;

        foreach (var session in sessions.Values)
        {
            if (session.TryGetTarget(out var state))
                state.InvalidateAccess();
        }
    }
}
