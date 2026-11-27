using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Customer.Authentication.BlazorServer
{
    /// <summary>
    /// Cookie ticket keys and immutable connection IDs are separate namespaces. Shared deployments must implement
    /// atomic cookie replacement and cross-process exclusive connection leases, including terminal removal.
    /// </summary>
    public interface ICustomerSessionStore : ITicketStore
    {
        ValueTask<IAsyncDisposable> AcquireAsync(string sessionId, CancellationToken cancellationToken = default);
        Task<AuthenticationTicket?> RetrieveConnectionAsync(string sessionId);
        Task<bool> RenewConnectionAsync(string sessionId, AuthenticationTicket ticket);
        Task RemoveConnectionAsync(string sessionId);
    }

    public sealed class MemoryCustomerSessionStore : ICustomerSessionStore, IDisposable
    {
        private readonly object Mutations = new object();
        private readonly Dictionary<string, string> CookieConnections = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, ConnectionEntry> Connections = new Dictionary<string, ConnectionEntry>(StringComparer.Ordinal);
        private readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 256).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
        private readonly Timer Cleanup;

        public MemoryCustomerSessionStore()
        {
            Cleanup = new Timer(_ => RemoveExpired(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        }

        public Task<string> StoreAsync(AuthenticationTicket ticket)
        {
            string SessionId = GetSessionId(ticket);
            string CookieKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            lock (Mutations)
            {
                if (Connections.ContainsKey(SessionId))
                {
                    throw new InvalidOperationException("A connection ID cannot be reused for a new sign-in.");
                }
                Connections.Add(SessionId, new ConnectionEntry(CookieKey, Clone(ticket)));
                CookieConnections.Add(CookieKey, SessionId);
            }
            return Task.FromResult(CookieKey);
        }

        public Task RenewAsync(string key, AuthenticationTicket ticket)
        {
            string SessionId = GetSessionId(ticket);
            lock (Mutations)
            {
                // CookieAuthenticationHandler reuses its opaque ticket key when a fresh sign-in replaces a valid cookie.
                // Replace only that cookie mapping; an old circuit's immutable connection ID must become terminal.
                if (CookieConnections.TryGetValue(key, out string? PreviousId))
                {
                    if (PreviousId == SessionId)
                    {
                        // Sliding cookie renewal is disabled. Connection-token changes use RenewConnectionAsync instead.
                        return Task.CompletedTask;
                    }
                    if (Connections.ContainsKey(SessionId))
                    {
                        throw new InvalidOperationException("A connection ID cannot be shared by different cookie tickets.");
                    }
                    RemoveConnection(PreviousId);
                    Connections.Add(SessionId, new ConnectionEntry(key, Clone(ticket)));
                    CookieConnections.Add(key, SessionId);
                }
            }
            return Task.CompletedTask;
        }

        public Task<AuthenticationTicket?> RetrieveAsync(string key)
        {
            lock (Mutations)
            {
                return Task.FromResult(CookieConnections.TryGetValue(key, out string? SessionId) ? ReadConnection(SessionId) : null);
            }
        }

        public Task RemoveAsync(string key)
        {
            lock (Mutations)
            {
                if (CookieConnections.TryGetValue(key, out string? SessionId))
                {
                    RemoveConnection(SessionId);
                }
            }
            return Task.CompletedTask;
        }

        public Task<AuthenticationTicket?> RetrieveConnectionAsync(string sessionId)
        {
            lock (Mutations)
            {
                return Task.FromResult(ReadConnection(sessionId));
            }
        }

        public Task<bool> RenewConnectionAsync(string sessionId, AuthenticationTicket ticket)
        {
            if (GetSessionId(ticket) != sessionId)
            {
                throw new InvalidOperationException("Connection renewal cannot change the session identity.");
            }
            lock (Mutations)
            {
                if (!Connections.TryGetValue(sessionId, out ConnectionEntry? Current)
                    || Current.Ticket.Properties.ExpiresUtc <= DateTimeOffset.UtcNow)
                {
                    RemoveConnection(sessionId);
                    return Task.FromResult(false);
                }
                if (ticket.Principal.FindFirst("sub")?.Value != Current.Ticket.Principal.FindFirst("sub")?.Value
                    || ticket.Properties.ExpiresUtc > Current.Ticket.Properties.ExpiresUtc)
                {
                    throw new InvalidOperationException("Connection renewal cannot change the subject or extend its expiry.");
                }
                Connections[sessionId] = new ConnectionEntry(Current.CookieKey, Clone(ticket));
                return Task.FromResult(true);
            }
        }

        public Task RemoveConnectionAsync(string sessionId)
        {
            lock (Mutations)
            {
                RemoveConnection(sessionId);
            }
            return Task.CompletedTask;
        }

        public async ValueTask<IAsyncDisposable> AcquireAsync(string sessionId, CancellationToken cancellationToken = default)
        {
            SemaphoreSlim Gate = Gates[(uint)StringComparer.Ordinal.GetHashCode(sessionId) % (uint)Gates.Length];
            await Gate.WaitAsync(cancellationToken);
            return new Lease(Gate);
        }

        public void Dispose()
        {
            Cleanup.Dispose();
            foreach (SemaphoreSlim Gate in Gates)
            {
                Gate.Dispose();
            }
        }

        private AuthenticationTicket? ReadConnection(string sessionId)
        {
            if (Connections.TryGetValue(sessionId, out ConnectionEntry? Entry))
            {
                if (Entry.Ticket.Properties.ExpiresUtc > DateTimeOffset.UtcNow)
                {
                    return Clone(Entry.Ticket);
                }
                RemoveConnection(sessionId);
            }
            return null;
        }

        private void RemoveConnection(string sessionId)
        {
            if (Connections.Remove(sessionId, out ConnectionEntry? Entry))
            {
                CookieConnections.Remove(Entry.CookieKey);
            }
        }

        private void RemoveExpired()
        {
            lock (Mutations)
            {
                foreach (string SessionId in Connections.Where(Entry => Entry.Value.Ticket.Properties.ExpiresUtc <= DateTimeOffset.UtcNow)
                    .Select(Entry => Entry.Key).ToArray())
                {
                    RemoveConnection(SessionId);
                }
            }
        }

        private static string GetSessionId(AuthenticationTicket ticket)
        {
            string[] SessionIds = ticket.Principal.FindAll(CustomerAuthenticationDefaults.SessionClaim).Select(Claim => Claim.Value).ToArray();
            if (SessionIds.Length != 1 || string.IsNullOrEmpty(SessionIds[0]) || ticket.Properties.ExpiresUtc is null)
            {
                throw new InvalidOperationException("A customer ticket requires one immutable connection ID and an expiry.");
            }
            return SessionIds[0];
        }

        private static AuthenticationTicket Clone(AuthenticationTicket ticket)
        {
            return TicketSerializer.Default.Deserialize(TicketSerializer.Default.Serialize(ticket))!;
        }

        private sealed record ConnectionEntry(string CookieKey, AuthenticationTicket Ticket);

        private sealed class Lease : IAsyncDisposable
        {
            private SemaphoreSlim? Gate;

            public Lease(SemaphoreSlim gate)
            {
                Gate = gate;
            }

            public ValueTask DisposeAsync()
            {
                Interlocked.Exchange(ref Gate, null)?.Release();
                return ValueTask.CompletedTask;
            }
        }
    }
}
