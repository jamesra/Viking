using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services.KeyManagement;
using Duende.IdentityServer.Stores;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Viking.Identity.Server;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>
    /// Startup deletes signing keys it cannot unwrap, except when it can unwrap none of them: that means a wrong
    /// key ring, and deleting would sign everyone out of the Identity server still using them (review q001094).
    /// </summary>
    public class SigningKeyRecoveryTests
    {
        sealed class FakeStore : ISigningKeyStore
        {
            public List<SerializedKey> Keys { get; } = new();
            public List<string> Deleted { get; } = new();
            public Task<IEnumerable<SerializedKey>> LoadKeysAsync() => Task.FromResult<IEnumerable<SerializedKey>>(Keys.ToList());
            public Task StoreKeyAsync(SerializedKey key) { Keys.Add(key); return Task.CompletedTask; }
            public Task DeleteKeyAsync(string id) { Deleted.Add(id); Keys.RemoveAll(k => k.Id == id); return Task.CompletedTask; }
        }

        /// <summary>Unwraps keys whose Data is "ok"; any other key throws as a missing data-protection key does.</summary>
        sealed class FakeProtector : ISigningKeyProtector
        {
            public SerializedKey Protect(KeyContainer key) => throw new NotSupportedException();
            public KeyContainer Unprotect(SerializedKey key) =>
                key.Data == "ok" ? null! : throw new CryptographicException("The key was not found in the key ring.");
        }

        sealed class FakeKeyManager : IKeyManager
        {
            public int CurrentKeyCalls { get; private set; }
            public Task<IEnumerable<KeyContainer>> GetCurrentKeysAsync() { CurrentKeyCalls++; return Task.FromResult(Enumerable.Empty<KeyContainer>()); }
            public Task<IEnumerable<KeyContainer>> GetAllKeysAsync() => Task.FromResult(Enumerable.Empty<KeyContainer>());
        }

        sealed class ListSink : ILogEventSink
        {
            public List<LogEvent> Events { get; } = new();
            public void Emit(LogEvent logEvent) => Events.Add(logEvent);
        }

        sealed record Run(int Removed, FakeStore Store, FakeKeyManager Manager, ListSink Log);

        static async Task<Run> RecoverAsync(params (string Id, bool Readable)[] keys)
        {
            var store = new FakeStore();
            store.Keys.AddRange(keys.Select(k => new SerializedKey { Id = k.Id, Data = k.Readable ? "ok" : "foreign" }));
            var manager = new FakeKeyManager();
            using var provider = new ServiceCollection()
                .AddSingleton<ISigningKeyStore>(store)
                .AddSingleton<ISigningKeyProtector>(new FakeProtector())
                .AddSingleton<IKeyManager>(manager)
                .BuildServiceProvider();
            var sink = new ListSink();
            using var log = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
            var removed = await SigningKeyRecovery.RemoveUnreadableSigningKeysAsync(provider, log);
            return new Run(removed, store, manager, sink);
        }

        [Fact]
        public async Task AllUnreadable_DeletesNothingAndLogsAnError()
        {
            var run = await RecoverAsync(("a", false), ("b", false));

            Assert.Equal(0, run.Removed);
            Assert.Empty(run.Store.Deleted);
            Assert.Equal(new[] { "a", "b" }, run.Store.Keys.Select(k => k.Id));
            Assert.Equal(0, run.Manager.CurrentKeyCalls);
            var error = Assert.Single(run.Log.Events, e => e.Level == LogEventLevel.Error);
            Assert.Contains("by hand", error.RenderMessage());
        }

        [Fact]
        public async Task SomeUnreadable_DeletesOnlyThose()
        {
            var run = await RecoverAsync(("old", false), ("current", true), ("older", false));

            Assert.Equal(2, run.Removed);
            Assert.Equal(new[] { "old", "older" }, run.Store.Deleted);
            Assert.Equal(new[] { "current" }, run.Store.Keys.Select(k => k.Id));
            Assert.Equal(1, run.Manager.CurrentKeyCalls);
            Assert.DoesNotContain(run.Log.Events, e => e.Level >= LogEventLevel.Error);
        }

        [Fact]
        public async Task NoneUnreadable_DeletesNothing()
        {
            var run = await RecoverAsync(("a", true), ("b", true));

            Assert.Equal(0, run.Removed);
            Assert.Empty(run.Store.Deleted);
            Assert.Equal(0, run.Manager.CurrentKeyCalls);
            Assert.DoesNotContain(run.Log.Events, e => e.Level >= LogEventLevel.Warning);
        }
    }
}
